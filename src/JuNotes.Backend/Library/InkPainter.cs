using System.Globalization;
using System.Text;

namespace JuNotes.Backend.Library
{
    // One stroke as SVG, as PencilKit draws it. The stored points are the control points of its path, a uniform cubic B-spline that starts at the first and ends
    // at the last point, and each carries the size of the nib there. What PencilKit makes of a size differs by ink and was measured (DECISIONS 49):
    // the pen and monoline draw a round nib of 2 x size - 4, the fountain pen an ellipse that long at the azimuth and a quarter as broad, the marker an ellipse
    // too. A round nib of one width is the curve with a line width. Every other stroke is the filled outline: the curve moved to both sides by the nib, closed
    // with its ends; where the turn is too sharp for that, small convex pieces overlap. All pieces go the same way round in one path, so a see-through colour
    // does not get darker where they overlap.
    internal static class InkPainter
    {
        private const double MaxCoordinate = 20_000;
        private const double MaxSize = 60;
        private const double MinRadius = 0.2;
        // a round nib that changes less than this is drawn as a line of one width
        private const double EvenWidth = 0.3;
        // how many small pieces all sharp turns of one stroke may take, and when a piece is small enough to be one
        private const int MaxSplits = 4000;
        private const double SmallPiece = 1.2;
        // below this half width a fold of the inner side is too small to see, and a cap needs only one curve up to the second
        private const double FineNib = 0.8;
        private const double SmallNib = 4;
        // a quarter circle as one Bezier curve
        private const double Kappa = 0.5523;

        private readonly record struct V(double X, double Y)
        {
            public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y);
            public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y);
            public static V operator -(V a) => new(-a.X, -a.Y);
            public static V operator *(V a, double f) => new(a.X * f, a.Y * f);
            public double Length => Math.Sqrt((X * X) + (Y * Y));
        }

        // The nib: half its length along the axis, half its breadth across, and the direction of the axis (kept as a vector, so it can be averaged).
        private readonly record struct Pen(double Along, double Across, V Axis)
        {
            public static Pen Mix(Pen a, Pen b, Pen c, Pen d, double wa, double wb, double wc, double wd) => new(
                Math.Max(MinRadius, (wa * a.Along) + (wb * b.Along) + (wc * c.Along) + (wd * d.Along)),
                Math.Max(MinRadius, (wa * a.Across) + (wb * b.Across) + (wc * c.Across) + (wd * d.Across)),
                (a.Axis * wa) + (b.Axis * wb) + (c.Axis * wc) + (d.Axis * wd));

            private V Unit => Axis.Length > 1e-9 ? Axis * (1 / Axis.Length) : new V(1, 0);

            // a point of the unit circle as a point of the nib (around 0)
            public V Of(V circle)
            {
                var u = Unit;
                return new V((u.X * Along * circle.X) - (u.Y * Across * circle.Y), (u.Y * Along * circle.X) + (u.X * Across * circle.Y));
            }

            // the point of the unit circle whose nib point lies farthest in this direction
            public V Toward(V direction)
            {
                var u = Unit;
                var circle = new V(Along * ((direction.X * u.X) + (direction.Y * u.Y)), Across * ((direction.Y * u.X) - (direction.X * u.Y)));
                return circle.Length > 1e-12 ? circle * (1 / circle.Length) : new V(1, 0);
            }
        }

        private readonly record struct Control(V At, Pen Pen);

        // one Bezier piece of the curve with the nib at both ends
        private readonly record struct Piece(V P0, V C1, V C2, V P3, Pen Start, Pen End);

        public static void Draw(StringBuilder svg, StrokeInfo stroke)
        {
            var ink = stroke.Ink ?? stroke.Tool;
            var controls = Controls(stroke, ink);
            if (controls.Count == 0)
            {
                return;
            }

            var opacity = Opacity(ink, stroke);
            var color = PageRenderer.SafeColor(stroke.Color);
            var pieces = Pieces(controls);
            var round = ink is not ("fountainPen" or "marker");
            var thinnest = controls.Min(point => point.Pen.Along) * 2;
            var thickest = controls.Max(point => point.Pen.Along) * 2;
            if (pieces.Count == 0 ? round : round && thickest - thinnest <= EvenWidth)
            {
                var width = controls.Average(point => point.Pen.Along) * 2;
                var see = opacity < 0.995 ? Invariant($" stroke-opacity=\"{Num(opacity)}\"") : string.Empty;
                svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{Centre(controls[0].At, pieces)}\" stroke=\"{color}\" stroke-width=\"{Num(width)}\"{see}/>");
                return;
            }

            var fill = opacity < 0.995 ? Invariant($" fill-opacity=\"{Num(opacity)}\"") : string.Empty;
            svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{Outline(controls[0], pieces)}\" fill=\"{color}\"{fill} stroke=\"none\"/>");
        }

        // How solid an ink looks. PencilKit's marker lets the paper through, the grain of pencil and crayon too; watercolour and crayon follow the opacity of the
        // points, the pens do not.
        private static double Opacity(string ink, StrokeInfo stroke)
        {
            var points = stroke.Points.Count == 0 ? 1 : stroke.Points.Average(point => Finite(point.Opacity, 0, 1, 1));
            var own = Finite(stroke.Alpha, 0, 1, 1);
            var kind = ink switch
            {
                "marker" => 0.75,
                "pencil" => 0.95,
                "watercolor" => Math.Min(1, 0.5 + (0.9 * points)),
                "crayon" => 0.85 * Math.Min(1, 0.4 + (0.6 * points)),
                _ => 1.0,
            };
            return Math.Round(Math.Max(0.05, own * kind), 2);
        }

        private static double Finite(double value, double low, double high, double fallback) => double.IsFinite(value) ? Math.Clamp(value, low, high) : fallback;

        // The points with their nibs, hostile numbers taken out. A stroke without sizes gets them as the app does (Stroke.nibs in JuNotesCore).
        private static List<Control> Controls(StrokeInfo stroke, string ink)
        {
            var width = Finite(stroke.Width, 0.5, MaxSize, 2);
            var pressures = stroke.Points.Where(point => double.IsFinite(point.Pressure)).Select(point => Math.Clamp(point.Pressure, 0, 100)).ToList();
            var mean = pressures.Count == 0 ? 0 : pressures.Average();
            var pressed = stroke.Ink is null && stroke.Tool is "pen" or "pencil" && mean > 0;

            var controls = new List<Control>(stroke.Points.Count);
            foreach (var point in stroke.Points)
            {
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                {
                    continue;
                }

                var size = width;
                var height = width;
                if (point.Width is { } own && double.IsFinite(own))
                {
                    size = Math.Clamp(own, 0, MaxSize);
                    height = Finite(point.Height ?? own, 0, MaxSize, size);
                }
                else if (pressed && double.IsFinite(point.Pressure))
                {
                    var factor = Math.Clamp(1 + (0.35 * ((Math.Clamp(point.Pressure, 0, 100) / mean) - 1)), 0.65, 1.35);
                    // the pen shows 2 x size - 4, so the change is made on what is seen
                    size = stroke.Tool == "pencil" ? width * factor : width > 2 ? (((width * 2) - 4) * factor / 2) + 2 : width;
                    height = size;
                }

                var azimuth = Finite(point.Azimuth, -100, 100, 0);
                var (along, across) = ink switch
                {
                    "fountainPen" => (Math.Min(size, height) - 2, (Math.Min(size, height) - 2) / 4),
                    "marker" => (height * 0.64, size * 0.24),
                    "pencil" => ((size * 0.9) - 0.25, (size * 0.9) - 0.25),
                    "watercolor" => Both(size * 0.8 * Finite(point.Secondary, 0, 1, 1)),
                    "crayon" => Both(size * 0.68),
                    _ => Both(size - 2),
                };
                var pen = new Pen(Math.Max(MinRadius, along), Math.Max(MinRadius, across), new V(Math.Cos(azimuth), Math.Sin(azimuth)));
                controls.Add(new Control(new V(Math.Clamp(point.X, -MaxCoordinate, MaxCoordinate), Math.Clamp(point.Y, -MaxCoordinate, MaxCoordinate)), pen));
            }

            return controls;

            static (double, double) Both(double radius) => (radius, radius);
        }

        // The Bezier pieces of the B-spline. Before the first and after the last point stands its mirror image, so the curve starts and ends exactly there.
        private static List<Piece> Pieces(List<Control> points)
        {
            var pieces = new List<Piece>(points.Count);
            for (var index = 0; index < points.Count - 1; index++)
            {
                var b = points[index];
                var c = points[index + 1];
                var a = index > 0 ? points[index - 1] : new Control((b.At * 2) - c.At, b.Pen);
                var d = index + 2 < points.Count ? points[index + 2] : new Control((c.At * 2) - b.At, c.Pen);
                var start = (a.At + (b.At * 4) + c.At) * (1.0 / 6);
                var end = (b.At + (c.At * 4) + d.At) * (1.0 / 6);
                var piece = new Piece(start, ((b.At * 2) + c.At) * (1.0 / 3), (b.At + (c.At * 2)) * (1.0 / 3), end,
                    Pen.Mix(a.Pen, b.Pen, c.Pen, d.Pen, 1.0 / 6, 4.0 / 6, 1.0 / 6, 0), Pen.Mix(a.Pen, b.Pen, c.Pen, d.Pen, 0, 1.0 / 6, 4.0 / 6, 1.0 / 6));
                // a point said again and again (a corner) gives pieces without length
                if ((piece.C1 - start).Length + (piece.C2 - start).Length + (end - start).Length > 0.05)
                {
                    pieces.Add(piece);
                }
            }

            return pieces;
        }

        private static string Centre(V first, List<Piece> pieces)
        {
            var path = new PathWriter();
            if (pieces.Count == 0)
            {
                // A tap leaves a dot: a zero-length line with round caps.
                path.Move(first);
                path.Line(first);
                return path.ToString();
            }

            path.Move(pieces[0].P0);
            foreach (var piece in pieces)
            {
                path.Curve(piece.C1, piece.C2, piece.P3);
            }

            return path.ToString();
        }

        // The filled outline: stretches the nib can be moved along as they are, and convex pieces where it turns too sharply.
        private static string Outline(Control first, List<Piece> pieces)
        {
            var path = new PathWriter();
            if (pieces.Count == 0)
            {
                path.Move(first.At + first.Pen.Of(first.Pen.Toward(new V(0, 1))));
                Cap(path, first.At, first.Pen, new V(0, 1));
                Cap(path, first.At, first.Pen, new V(0, -1));
                path.Close();
                return path.ToString();
            }

            var run = new List<Piece>();
            var splits = MaxSplits;
            var open = new Stack<Piece>();
            foreach (var whole in pieces)
            {
                open.Push(whole);
                while (open.Count > 0)
                {
                    var piece = open.Pop();
                    var (from, to) = (Tangent(piece, start: true), Tangent(piece, start: false));
                    var turn = Math.Abs(Math.Atan2((from.X * to.Y) - (from.Y * to.X), (from.X * to.X) + (from.Y * to.Y)));
                    var chord = (piece.P3 - piece.P0).Length;
                    var radius = Math.Max(piece.Start.Along, piece.End.Along);
                    // the inner side would fold back over itself when the curve turns tighter than the nib is wide
                    var bend = radius > FineNib
                        && (turn * radius > 0.9 * chord || turn > 0.7 || Dot(piece.C1 - piece.P0, piece.P3 - piece.P0) < 0 || Dot(piece.P3 - piece.C2, piece.P3 - piece.P0) < 0);
                    if (!bend)
                    {
                        run.Add(piece);
                        continue;
                    }

                    if (splits > 0 && (chord > SmallPiece || (piece.C1 - piece.P0).Length > SmallPiece))
                    {
                        splits--;
                        var (left, right) = Halves(piece);
                        open.Push(right);
                        open.Push(left);
                        continue;
                    }

                    // small and sharp: the nib drawn straight from one end to the other, which cannot fold
                    Flush(path, run);
                    var line = piece.P3 - piece.P0;
                    Flush(path, [new Piece(piece.P0, piece.P0 + (line * (1.0 / 3)), piece.P0 + (line * (2.0 / 3)), piece.P3, piece.Start, piece.End)]);
                }
            }

            Flush(path, run);
            return path.ToString();
        }

        private static double Dot(V a, V b) => (a.X * b.X) + (a.Y * b.Y);

        private static V Tangent(Piece piece, bool start)
        {
            var (near, far) = start ? (piece.C1 - piece.P0, piece.C2 - piece.P0) : (piece.P3 - piece.C2, piece.P3 - piece.C1);
            var tangent = near.Length > 0.01 ? near : far.Length > 0.01 ? far : piece.P3 - piece.P0;
            return tangent.Length > 1e-9 ? tangent * (1 / tangent.Length) : new V(1, 0);
        }

        private static (Piece, Piece) Halves(Piece piece)
        {
            var a = (piece.P0 + piece.C1) * 0.5;
            var b = (piece.C1 + piece.C2) * 0.5;
            var c = (piece.C2 + piece.P3) * 0.5;
            var d = (a + b) * 0.5;
            var e = (b + c) * 0.5;
            var middle = (d + e) * 0.5;
            var pen = Pen.Mix(piece.Start, piece.End, piece.Start, piece.End, 0.5, 0.5, 0, 0);
            return (new Piece(piece.P0, a, d, middle, piece.Start, pen), new Piece(middle, e, c, piece.P3, pen, piece.End));
        }

        // One stretch, closed: along its left side, round the end, back along the right side, round the start.
        private static void Flush(PathWriter path, List<Piece> run)
        {
            if (run.Count == 0)
            {
                return;
            }

            var sides = run.Select(piece =>
            {
                var from = Tangent(piece, start: true);
                var to = Tangent(piece, start: false);
                var start = piece.Start.Of(piece.Start.Toward(new V(-from.Y, from.X)));
                var end = piece.End.Of(piece.End.Toward(new V(-to.Y, to.X)));
                return (Piece: piece, Start: start, End: end, From: from, To: to);
            }).ToList();

            var head = sides[0];
            path.Move(head.Piece.P0 + head.Start);
            foreach (var side in sides)
            {
                var piece = side.Piece;
                path.Join(piece.P0 + side.Start);
                // the handles take a third and two thirds of the change, so a nib that grows evenly gives a straight edge
                var (one, two) = Thirds(side.Start, side.End);
                path.Curve(piece.C1 + one, piece.C2 + two, piece.P3 + side.End);
            }

            var tail = sides[^1];
            Cap(path, tail.Piece.P3, tail.Piece.End, new V(-tail.To.Y, tail.To.X));
            for (var index = sides.Count - 1; index >= 0; index--)
            {
                var side = sides[index];
                var piece = side.Piece;
                path.Join(piece.P3 - side.End);
                var (one, two) = Thirds(side.Start, side.End);
                path.Curve(piece.C2 - two, piece.C1 - one, piece.P0 - side.Start);
            }

            Cap(path, head.Piece.P0, head.Piece.Start, new V(head.From.Y, -head.From.X));
            path.Close();
            run.Clear();
        }

        private static (V, V) Thirds(V from, V to) => (from + ((to - from) * (1.0 / 3)), from + ((to - from) * (2.0 / 3)));

        // Half the nib as two Bezier curves, from the side that lies in the direction `side` forward to the opposite one.
        private static void Cap(PathWriter path, V at, Pen pen, V side)
        {
            var from = pen.Toward(side);
            if (pen.Along <= SmallNib)
            {
                // one curve for the half: its handles reach four thirds of the radius forward
                var forward = new V(from.Y, -from.X) * (4.0 / 3);
                path.Curve(at + pen.Of(from + forward), at + pen.Of(forward - from), at + pen.Of(-from));
                return;
            }

            for (var quarter = 0; quarter < 2; quarter++)
            {
                var to = new V(from.Y, -from.X);
                path.Curve(at + pen.Of(from + (to * Kappa)), at + pen.Of(to + (from * Kappa)), at + pen.Of(to));
                from = to;
            }
        }

        // Path data kept short: relative commands with one decimal, no needless spaces or zeros, "s" where the first handle mirrors the last. Every step is taken
        // from the rounded place before it, so nothing drifts.
        private sealed class PathWriter
        {
            private readonly StringBuilder data = new();
            private (long X, long Y) at;
            private (long X, long Y) start;
            private (long X, long Y) handle;
            private char command;

            public void Move(V to)
            {
                at = Tenths(to);
                start = at;
                data.Append('M');
                Value(at.X, first: true);
                Value(at.Y, first: false);
                command = 'M';
            }

            public void Line(V to)
            {
                var next = Tenths(to);
                var first = Command('l');
                Value(next.X - at.X, first);
                Value(next.Y - at.Y, first: false);
                at = next;
            }

            // a line only when the next curve does not start where the path stands
            public void Join(V to)
            {
                var next = Tenths(to);
                if (Math.Abs(next.X - at.X) > 1 || Math.Abs(next.Y - at.Y) > 1)
                {
                    Line(to);
                }
            }

            public void Curve(V a, V b, V to)
            {
                var (one, two, next) = (Tenths(a), Tenths(b), Tenths(to));
                var mirrored = command is 'c' or 's' && Math.Abs((2 * at.X) - handle.X - one.X) <= 2 && Math.Abs((2 * at.Y) - handle.Y - one.Y) <= 2;
                var first = Command(mirrored ? 's' : 'c');
                if (!mirrored)
                {
                    Value(one.X - at.X, first);
                    Value(one.Y - at.Y, first: false);
                    first = false;
                }

                Value(two.X - at.X, first);
                Value(two.Y - at.Y, first: false);
                Value(next.X - at.X, first: false);
                Value(next.Y - at.Y, first: false);
                (at, handle) = (next, two);
            }

            public void Close()
            {
                data.Append('z');
                at = start;
                command = 'z';
            }

            public override string ToString() => data.ToString();

            private bool Command(char next)
            {
                if (command == next)
                {
                    return false;
                }

                data.Append(next);
                command = next;
                return true;
            }

            private void Value(long tenths, bool first)
            {
                if (!first && tenths >= 0)
                {
                    data.Append(' ');
                }

                // "0.5" is written ".5" and "-0.5" "-.5"
                var text = (tenths / 10.0).ToString("0.#", CultureInfo.InvariantCulture);
                data.Append(text.StartsWith("0.", StringComparison.Ordinal) ? text[1..] : text.StartsWith("-0.", StringComparison.Ordinal) ? "-" + text[2..] : text);
            }

            private static (long X, long Y) Tenths(V value) => ((long)Math.Round(value.X * 10), (long)Math.Round(value.Y * 10));
        }

        private static string Num(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

        private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    }
}
