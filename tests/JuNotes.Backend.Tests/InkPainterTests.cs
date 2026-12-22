using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using JuNotes.Backend.Library;

namespace JuNotes.Backend.Tests
{
    // How a stroke is drawn: the curve PencilKit's control points describe, with the width of each point, and nothing strange from strange numbers.
    public partial class InkPainterTests
    {
        [GeneratedRegex(@"[Mlcsz]|-?[0-9]*\.?[0-9]+")]
        private static partial Regex Token();

        // Every point a path reaches (the ends of its commands), in page units.
        internal static List<(double X, double Y)> Places(string data)
        {
            var places = new List<(double, double)>();
            var numbers = new List<double>();
            var command = ' ';
            double x = 0, y = 0, startX = 0, startY = 0;
            foreach (var token in Token().Matches(data).Select(match => match.Value))
            {
                if (token is "M" or "l" or "c" or "s" or "z")
                {
                    command = token[0];
                    if (command == 'z')
                    {
                        (x, y) = (startX, startY);
                    }

                    continue;
                }

                numbers.Add(double.Parse(token, CultureInfo.InvariantCulture));
                if (numbers.Count < (command == 'c' ? 6 : command == 's' ? 4 : 2))
                {
                    continue;
                }

                if (command == 'M')
                {
                    (x, y) = (numbers[0], numbers[1]);
                    (startX, startY) = (x, y);
                }
                else
                {
                    (x, y) = (x + numbers[^2], y + numbers[^1]);
                }

                places.Add((Math.Round(x, 1), Math.Round(y, 1)));
                numbers.Clear();
            }

            return places;
        }

        internal static (double X, double Y) End(string data) => Places(data)[^1];

        private static List<XElement> Paths(params StrokeInfo[] strokes)
            => XDocument.Parse(SvgAllowList.Clean(PageRenderer.Svg("pages", "blank", strokes))).Descendants().Where(node => node.Name.LocalName == "path").ToList();

        private static StrokeInfo Ink(string? ink, IEnumerable<Nib> points, string tool = "pen", double width = 2, double alpha = 1)
            => new(Guid.NewGuid(), tool, "#112233", width, points.ToList(), ink, alpha);

        private static IEnumerable<Nib> Line(int count, Func<int, double?> width)
            => Enumerable.Range(0, count).Select(n => new Nib(10 + (n * 10), 100, width(n)));

        [Fact]
        public void A_nib_that_changes_makes_a_filled_outline_thick_where_the_nib_is_thick()
        {
            var path = Assert.Single(Paths(Ink("pen", Line(11, n => n < 5 ? 3 : 7))));

            Assert.Equal("#112233", path.Attribute("fill")!.Value);
            Assert.Equal("none", path.Attribute("stroke")!.Value);
            var places = Places(path.Attribute("d")!.Value);
            // sizes 3 and 7 show 2 and 10 wide
            Assert.InRange(places.Where(place => place.X <= 11).Max(place => Math.Abs(place.Y - 100)), 0.9, 1.1);
            Assert.InRange(places.Where(place => place.X > 80).Max(place => Math.Abs(place.Y - 100)), 4.9, 5.1);
            // round ends reach half a width beyond the first and the last point
            Assert.InRange(places.Min(place => place.X), 8.9, 9.1);
            Assert.InRange(places.Max(place => place.X), 114.9, 115.1);
        }

        [Fact]
        public void The_fountain_pen_is_thick_across_its_nib_and_thin_along_it()
        {
            double HighestAbove(double azimuth)
            {
                var points = Enumerable.Range(0, 5).Select(n => new Nib(10 + (n * 10), 100, 8, 1, 1, 8, azimuth));
                return Places(Assert.Single(Paths(Ink("fountainPen", points))).Attribute("d")!.Value).Max(place => Math.Abs(place.Y - 100));
            }

            // a nib of size 8 is 12 long and 3 broad; the line runs to the right
            Assert.InRange(HighestAbove(0), 1.4, 1.6);
            Assert.InRange(HighestAbove(Math.PI / 2), 5.9, 6.1);
        }

        [Fact]
        public void One_width_is_a_line_with_that_width_and_round_ends()
        {
            var path = Assert.Single(Paths(Ink("monoline", Line(4, _ => 3))));

            Assert.Equal("2", path.Attribute("stroke-width")!.Value);
            Assert.Null(path.Attribute("fill"));
            Assert.Equal((40.0, 100.0), End(path.Attribute("d")!.Value));
        }

        [Fact]
        public void See_through_inks_are_one_shape_the_marker_lies_behind_and_a_colour_can_be_half_solid()
        {
            var paths = Paths(Ink("pen", Line(3, _ => 3), alpha: 0.5), Ink("marker", Line(3, _ => 14), "marker"), Ink("pencil", Line(5, _ => 4)));

            Assert.Equal("0.75", paths[0].Attribute("fill-opacity")!.Value);
            Assert.Equal("0.5", paths[1].Attribute("stroke-opacity")!.Value);
            Assert.Equal("0.95", paths[2].Attribute("stroke-opacity")!.Value);
        }

        [Fact]
        public void An_old_pen_stroke_without_sizes_is_not_flat_where_the_pressure_changed()
        {
            var points = Enumerable.Range(0, 8).Select(n => new Nib(10 + (n * 10), 50, null, n < 4 ? 0.3 : 1.7));

            Assert.Equal("#112233", Assert.Single(Paths(Ink(null, points, width: 4))).Attribute("fill")?.Value);
            Assert.NotNull(Assert.Single(Paths(Ink(null, points, "monoline", 4))).Attribute("stroke-width"));
        }

        [Fact]
        public void A_tap_is_a_dot()
        {
            var path = Assert.Single(Paths(Ink("fountainPen", [new Nib(7, 8, 4)])));
            var dot = Assert.Single(Paths(Ink("pen", [new Nib(7, 8, 4)])));

            Assert.Equal("M7 8l0 0", dot.Attribute("d")!.Value);
            Assert.Equal("4", dot.Attribute("stroke-width")!.Value);
            Assert.Null(path.Attribute("stroke-width"));
            Assert.Equal("#112233", path.Attribute("fill")!.Value);
        }

        [Fact]
        public void A_sharp_zigzag_has_no_spikes()
        {
            var points = Enumerable.Range(0, 12).SelectMany(n => new[] { new Nib(10 + (n * 2), 10, 3), new Nib(11 + (n * 2), 60, 5) });
            var places = Places(Assert.Single(Paths(Ink("fountainPen", points))).Attribute("d")!.Value);

            Assert.All(places, place => Assert.True(place.X is > 5 and < 39 && place.Y is > 5 and < 65, $"{place.X} {place.Y}"));
        }

        [Fact]
        public void Hostile_numbers_and_very_many_points_give_bounded_markup_without_NaN()
        {
            Nib[] hostile =
            [
                new(double.NaN, 1, 2), new(double.PositiveInfinity, 1, 2), new(1e300, -1e300, double.NaN, double.NaN, double.NaN), new(5, 5, -3, -1, -1),
                new(5, 5, 0), new(5, 5, 1e300, 1e300, 1e300), new(6, 5),
            ];
            var many = Enumerable.Range(0, 100_000).Select(n => new Nib(n % 500, (n / 500) % 800, 1 + (n % 3)));
            var svg = SvgAllowList.Clean(PageRenderer.Svg("pages", "blank",
                [Ink(null, hostile, width: double.NaN, alpha: double.NaN), Ink("pen", [new Nib(1, 1, 0), new Nib(1, 1, 0)], width: 0), Ink("fountainPen", many), Ink("pen", []), Ink("pen", [new Nib(double.NaN, 0)])]));

            Assert.DoesNotContain("NaN", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("Infinity", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("∞", svg, StringComparison.Ordinal);
            Assert.InRange(svg.Length, 1000, 6_000_000);
            Assert.Equal(3, XDocument.Parse(svg).Descendants().Count(node => node.Name.LocalName == "path"));
        }
    }
}
