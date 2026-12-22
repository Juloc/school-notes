using System.Globalization;
using System.Text;

namespace JuNotes.Backend.Library
{
    // One stroke as SVG. The stored points are the control points of PencilKit's path, a uniform cubic B-spline, and each carries the width of the nib there.
    // A stroke of one width is that curve with a line width (exact, as Bezier pieces). A stroke whose width changes is the outline around the curve, filled:
    // samples along the curve are moved half their width to each side and closed with round ends; where the turn is too sharp for that the outline is cut into
    // several, overlapping at round ends. All go the same way round in one path, so a see-through colour does not get darker where they overlap.
    internal static class InkPainter
    {
        private const double MaxCoordinate = 20_000;
        private const double MinWidth = 0.3;
        private const double MaxWidth = 60;
        // a stroke thinner or thicker than this somewhere is drawn as an outline
        private const double EvenWidth = 0.25;
        // the distance of the samples along the curve, and how many of them one stroke may have (very long strokes are sampled coarser)
        private const double SampleSpacing = 1.0;
        private const int MaxSamples = 30_000;
        // how far a simplified outline may be from the sampled one
        private const double Tolerance = 0.08;
        private const double Kappa = 0.5523;

        private readonly record struct Sample(double X, double Y, double Radius);

        public static void Draw(StringBuilder svg, StrokeInfo stroke)
        {
            var controls = Controls(stroke);
            if (controls.Count == 0)
            {
                return;
            }

            var ink = stroke.Ink ?? stroke.Tool;
            var opacity = Opacity(ink, stroke);
            var color = PageRenderer.SafeColor(stroke.Color);
            var see = opacity < 0.995 ? Invariant($" stroke-opacity=\"{Num(opacity)}\"") : string.Empty;

            var thinnest = controls.Min(point => point.Radius) * 2;
            var thickest = controls.Max(point => point.Radius) * 2;
            if (thickest - thinnest <= EvenWidth || controls.Count == 1)
            {
                var width = controls.Sum(point => point.Radius) * 2 / controls.Count;
                svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{Centre(controls)}\" stroke=\"{color}\" stroke-width=\"{Num(width)}\"{see}/>");
                return;
            }

            var fill = opacity < 0.995 ? Invariant($" fill-opacity=\"{Num(opacity)}\"") : string.Empty;
            svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{Outline(Samples(controls))}\" fill=\"{color}\"{fill} stroke=\"none\"/>");
        }

        // How solid an ink is: PencilKit's marker and watercolour let the paper through; the other inks show the opacity of their points.
        private static double Opacity(string ink, StrokeInfo stroke)
        {
            var points = stroke.Points.Count == 0 ? 1 : stroke.Points.Average(point => double.IsFinite(point.Opacity) ? Math.Clamp(point.Opacity, 0, 1) : 1);
            var own = double.IsFinite(stroke.Alpha) ? Math.Clamp(stroke.Alpha, 0, 1) : 1;
            var kind = ink switch { "marker" => 0.45, "watercolor" => 0.5, _ => 1.0 };
            return Math.Round(Math.Max(0.05, points * own * kind), 2);
        }

        // The points with half their width, hostile numbers taken out. A stroke without sizes gets them as the app does (Stroke.nibs in JuNotesCore).
        private static List<Sample> Controls(StrokeInfo stroke)
        {
            var width = double.IsFinite(stroke.Width) ? Math.Clamp(stroke.Width, 0.5, MaxWidth) : 2;
            var pressures = stroke.Points.Where(point => double.IsFinite(point.Pressure)).Select(point => Math.Clamp(point.Pressure, 0, 100)).ToList();
            var mean = pressures.Count == 0 ? 0 : pressures.Average();
            var pressed = stroke.Ink is null && stroke.Tool is "pen" or "pencil" && mean > 0;

            var controls = new List<Sample>(stroke.Points.Count);
            foreach (var point in stroke.Points)
            {
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                {
                    continue;
                }

                var size = width;
                if (point.Width is { } own && double.IsFinite(own))
                {
                    size = Math.Clamp(own, MinWidth, MaxWidth);
                }
                else if (pressed && double.IsFinite(point.Pressure))
                {
                    size = width * Math.Clamp(1 + (0.35 * ((Math.Clamp(point.Pressure, 0, 100) / mean) - 1)), 0.65, 1.35);
                }

                controls.Add(new Sample(Math.Clamp(point.X, -MaxCoordinate, MaxCoordinate), Math.Clamp(point.Y, -MaxCoordinate, MaxCoordinate), size / 2));
            }

            return controls;
        }

        // The control points of one segment of the curve: at the ends the last point is repeated, so the curve starts and ends exactly there.
        private static (Sample A, Sample B, Sample C, Sample D) Segment(List<Sample> points, int index)
            => (points[Math.Max(index - 1, 0)], points[index], points[index + 1], points[Math.Min(index + 2, points.Count - 1)]);

        private static string Centre(List<Sample> points)
        {
            var path = new PathWriter();
            path.Move(points[0].X, points[0].Y);
            if (points.Count == 1)
            {
                // A tap leaves a dot: a zero-length line with round caps.
                path.Line(points[0].X, points[0].Y);
            }

            for (var index = 0; index < points.Count - 1; index++)
            {
                var (a, b, c, d) = Segment(points, index);
                if (index == 0)
                {
                    // from the first point to where the B-spline of the doubled start begins
                    path.Line((a.X + (4 * b.X) + c.X) / 6, (a.Y + (4 * b.Y) + c.Y) / 6);
                }

                path.Curve((2 * b.X + c.X) / 3, (2 * b.Y + c.Y) / 3, (b.X + 2 * c.X) / 3, (b.Y + 2 * c.Y) / 3, (b.X + (4 * c.X) + d.X) / 6, (b.Y + (4 * c.Y) + d.Y) / 6);
                if (index == points.Count - 2)
                {
                    path.Line(c.X, c.Y);
                }
            }

            return path.ToString();
        }

        private static List<Sample> Samples(List<Sample> points)
        {
            var length = 0.0;
            for (var index = 1; index < points.Count; index++)
            {
                length += Distance(points[index - 1], points[index]);
            }

            var spacing = Math.Max(SampleSpacing, length / MaxSamples);
            var samples = new List<Sample> { points[0] };
            for (var index = 0; index < points.Count - 1; index++)
            {
                var (a, b, c, d) = Segment(points, index);
                var steps = (int)Math.Clamp(Math.Ceiling(Distance(b, c) / spacing), 1, 48);
                if (index == 0)
                {
                    Add(samples, At(a, b, c, d, 0));
                }

                for (var step = 1; step <= steps; step++)
                {
                    Add(samples, At(a, b, c, d, (double)step / steps));
                }
            }

            Add(samples, points[^1]);
            return samples;
        }

        private static void Add(List<Sample> samples, Sample next)
        {
            if (Distance(samples[^1], next) > 0.05)
            {
                samples.Add(next);
            }
        }

        private static Sample At(Sample a, Sample b, Sample c, Sample d, double t)
        {
            var u = 1 - t;
            var wa = u * u * u / 6;
            var wb = ((3 * t * t * t) - (6 * t * t) + 4) / 6;
            var wc = ((-3 * t * t * t) + (3 * t * t) + (3 * t) + 1) / 6;
            var wd = t * t * t / 6;
            return new Sample(
                (wa * a.X) + (wb * b.X) + (wc * c.X) + (wd * d.X),
                (wa * a.Y) + (wb * b.Y) + (wc * c.Y) + (wd * d.Y),
                (wa * a.Radius) + (wb * b.Radius) + (wc * c.Radius) + (wd * d.Radius));
        }

        private static double Distance(Sample from, Sample to) => Math.Sqrt(((to.X - from.X) * (to.X - from.X)) + ((to.Y - from.Y) * (to.Y - from.Y)));

        // The filled outline, cut into runs where the inner side would fold back over itself.
        private static string Outline(List<Sample> samples)
        {
            var path = new PathWriter();
            if (samples.Count == 1)
            {
                var dot = samples[0];
                path.Move(dot.X, dot.Y + dot.Radius);
                Cap(path, dot, -1, 0);
                Cap(path, dot, 1, 0);
                path.Close();
                return path.ToString();
            }

            var start = 0;
            for (var index = 1; index < samples.Count; index++)
            {
                if (index == samples.Count - 1 || Folds(samples[index - 1], samples[index], samples[index + 1]))
                {
                    Run(path, samples, start, index);
                    start = index;
                }
            }

            return path.ToString();
        }

        private static bool Folds(Sample before, Sample here, Sample after)
        {
            var into = Math.Atan2(here.Y - before.Y, here.X - before.X);
            var away = Math.Atan2(after.Y - here.Y, after.X - here.X);
            var turn = Math.Abs(Math.IEEERemainder(away - into, 2 * Math.PI));
            return turn > 1.0 || turn * here.Radius > 0.9 * Math.Min(Distance(before, here), Distance(here, after));
        }

        private static void Run(PathWriter path, List<Sample> samples, int first, int last)
        {
            var count = last - first + 1;
            var left = new (double X, double Y)[count];
            var right = new (double X, double Y)[count];
            (double X, double Y) begin = default, end = default;
            for (var i = 0; i < count; i++)
            {
                var here = samples[first + i];
                var from = samples[first + Math.Max(i - 1, 0)];
                var to = samples[first + Math.Min(i + 1, count - 1)];
                var (dx, dy) = (to.X - from.X, to.Y - from.Y);
                var norm = Math.Sqrt((dx * dx) + (dy * dy));
                var (tx, ty) = norm > 0 ? (dx / norm, dy / norm) : (1.0, 0.0);
                left[i] = (here.X - (ty * here.Radius), here.Y + (tx * here.Radius));
                right[i] = (here.X + (ty * here.Radius), here.Y - (tx * here.Radius));
                if (i == 0)
                {
                    begin = (tx, ty);
                }

                if (i == count - 1)
                {
                    end = (tx, ty);
                }
            }

            // along the left side, round the end, back along the right side, round the start: every run turns the same way, so overlaps stay filled
            path.Move(left[0].X, left[0].Y);
            foreach (var (x, y) in Simplified(left))
            {
                path.Line(x, y);
            }

            Cap(path, samples[last], end.X, end.Y);
            Array.Reverse(right);
            foreach (var (x, y) in Simplified(right))
            {
                path.Line(x, y);
            }

            Cap(path, samples[first], -begin.X, -begin.Y);
            path.Close();
        }

        // Half a circle as two Bezier quarters, from the side (-ty, tx) over the direction (tx, ty) to the side (ty, -tx).
        private static void Cap(PathWriter path, Sample at, double tx, double ty)
        {
            var (ax, ay) = (tx * at.Radius, ty * at.Radius);
            var (nx, ny) = (-ay, ax);
            path.Curve(at.X + nx + (Kappa * ax), at.Y + ny + (Kappa * ay), at.X + ax + (Kappa * nx), at.Y + ay + (Kappa * ny), at.X + ax, at.Y + ay);
            path.Curve(at.X + ax - (Kappa * nx), at.Y + ay - (Kappa * ny), at.X - nx + (Kappa * ax), at.Y - ny + (Kappa * ay), at.X - nx, at.Y - ny);
        }

        // The points after the first that are needed to stay within the tolerance (Ramer, Douglas, Peucker), without recursion.
        private static IEnumerable<(double X, double Y)> Simplified((double X, double Y)[] line)
        {
            var keep = new bool[line.Length];
            keep[0] = keep[^1] = true;
            var spans = new Stack<(int From, int To)>();
            spans.Push((0, line.Length - 1));
            while (spans.Count > 0)
            {
                var (from, to) = spans.Pop();
                var (dx, dy) = (line[to].X - line[from].X, line[to].Y - line[from].Y);
                var squared = (dx * dx) + (dy * dy);
                var far = 0.0;
                var at = -1;
                for (var i = from + 1; i < to; i++)
                {
                    var t = squared > 0 ? Math.Clamp((((line[i].X - line[from].X) * dx) + ((line[i].Y - line[from].Y) * dy)) / squared, 0, 1) : 0;
                    var (ox, oy) = (line[i].X - line[from].X - (t * dx), line[i].Y - line[from].Y - (t * dy));
                    var away = (ox * ox) + (oy * oy);
                    if (away > far)
                    {
                        (far, at) = (away, i);
                    }
                }

                if (far > Tolerance * Tolerance)
                {
                    keep[at] = true;
                    spans.Push((from, at));
                    spans.Push((at, to));
                }
            }

            return line.Where((_, index) => keep[index]).Skip(1);
        }

        // Path data kept short: relative commands with one decimal, no needless spaces or zeros. Every step is taken from the rounded place before it, so nothing drifts.
        private sealed class PathWriter
        {
            private readonly StringBuilder data = new();
            private long x;
            private long y;
            private long startX;
            private long startY;
            private char command;

            public void Move(double toX, double toY)
            {
                (x, y) = (Tenths(toX), Tenths(toY));
                (startX, startY) = (x, y);
                data.Append('M');
                Value(x, first: true);
                Value(y, first: false);
                command = 'M';
            }

            public void Line(double toX, double toY)
            {
                var (nx, ny) = (Tenths(toX), Tenths(toY));
                if (nx == x && ny == y && command != 'M')
                {
                    return;
                }

                var first = Command('l');
                Value(nx - x, first);
                Value(ny - y, first: false);
                (x, y) = (nx, ny);
            }

            public void Curve(double ax, double ay, double bx, double by, double toX, double toY)
            {
                var (nx, ny) = (Tenths(toX), Tenths(toY));
                var first = Command('c');
                Value(Tenths(ax) - x, first);
                Value(Tenths(ay) - y, first: false);
                Value(Tenths(bx) - x, first: false);
                Value(Tenths(by) - y, first: false);
                Value(nx - x, first: false);
                Value(ny - y, first: false);
                (x, y) = (nx, ny);
            }

            public void Close()
            {
                data.Append('z');
                (x, y) = (startX, startY);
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

            private static long Tenths(double value) => (long)Math.Round(value * 10);
        }

        private static string Num(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

        private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    }
}
