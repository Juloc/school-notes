using System.Xml.Linq;
using JuNotes.Backend.Library;

namespace JuNotes.Backend.Tests
{
    public class CoverArtTests
    {
        private static CoverInfo Template(string id, string color = "#bdb2ff", string? title = null)
            => new("template", color, color, null, null, id, title);

        public static TheoryData<string> Ids()
        {
            var data = new TheoryData<string>();
            foreach (var id in CoverArt.Templates)
            {
                data.Add(id);
            }

            return data;
        }

        [Theory]
        [MemberData(nameof(Ids))]
        public void Every_template_is_well_formed_self_contained_and_shows_its_title(string id)
        {
            foreach (var mode in new[] { null, "label", "big", "small", "none" })
            {
                var svg = CoverArt.Svg(Template(id, title: mode), "#8e8e93", "Deutsch");
                var doc = XDocument.Parse(svg);
                Assert.Equal("svg", doc.Root!.Name.LocalName);
                Assert.Equal("0 0 300 400", (string?)doc.Root.Attribute("viewBox"));
                Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("href=\"http", svg, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("url(http", svg, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(mode != "none", svg.Contains("Deutsch", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void A_title_with_markup_comes_out_escaped_and_a_forbidden_character_does_not_break_the_picture()
        {
            foreach (var id in CoverArt.Templates)
            {
                var svg = CoverArt.Svg(Template(id), "#8e8e93", "<script>alert(1)</script>\u0001");
                XDocument.Parse(svg);
                Assert.DoesNotContain("<script", svg, StringComparison.Ordinal);
                Assert.Contains("&lt;script&gt;", svg, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void A_bad_colour_falls_back_to_the_fallback_colour()
        {
            var svg = CoverArt.Svg(new CoverInfo("color", "red;}</style>", "x", null, null), "#112233", "Heft");
            XDocument.Parse(svg);
            Assert.Contains("#112233", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("red;", svg, StringComparison.Ordinal);

            var template = CoverArt.Svg(Template("mesh", "url(http://x)"), "bad", "Heft");
            XDocument.Parse(template);
            Assert.DoesNotContain("url(http", template, StringComparison.Ordinal);
            Assert.Contains("#8e8e93", template, StringComparison.Ordinal);
        }

        [Fact]
        public void An_unknown_template_or_style_gives_the_gradient_and_no_cover_gives_the_fallback_colour()
        {
            var unknown = CoverArt.Svg(Template("nonsense", "#336699"), "#8e8e93", "Heft");
            Assert.Contains("linearGradient", unknown, StringComparison.Ordinal);
            Assert.Contains("#336699", unknown, StringComparison.Ordinal);
            var future = CoverArt.Svg(new CoverInfo("hologram", "#336699", "#112233", null, null), "#8e8e93", "Heft");
            Assert.Contains("linearGradient", future, StringComparison.Ordinal);

            var none = CoverArt.Svg(null, "#445566", "Heft");
            XDocument.Parse(none);
            Assert.Contains("#445566", none, StringComparison.Ordinal);
        }

        [Fact]
        public void The_colour_tints_the_template_and_the_main_colour_stays_exact()
        {
            var mockup = CoverArt.Svg(Template("bauhaus", "#e63946"), "#8e8e93", "x");
            Assert.Contains("fill=\"#e63946\"", mockup, StringComparison.Ordinal);
            Assert.Contains("fill=\"#1d3557\"", mockup, StringComparison.Ordinal);
            var green = CoverArt.Svg(Template("bauhaus", "#2a9d3f"), "#8e8e93", "x");
            Assert.DoesNotContain("#e63946", green, StringComparison.Ordinal);
            Assert.Contains("fill=\"#2a9d3f\"", green, StringComparison.Ordinal);
        }

        [Fact]
        public void A_picture_is_named_only_by_the_safe_asset_address_and_a_plain_cover_shows_no_title_unless_asked()
        {
            var picture = Guid.NewGuid();
            var svg = CoverArt.Svg(new CoverInfo("image", "#111111", "#111111", picture, null), "#8e8e93", "Heft");
            XDocument.Parse(svg);
            Assert.Contains($"href=\"/Notes/Asset/{picture}\"", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("Heft", svg, StringComparison.Ordinal);
            Assert.Contains("Heft", CoverArt.Svg(new CoverInfo("gradient", "#111111", "#222222", null, null, null, "big"), "#8e8e93", "Heft"), StringComparison.Ordinal);
        }

        [Fact]
        public void A_long_title_gets_a_smaller_size()
        {
            var svg = CoverArt.Svg(Template("mesh"), "#8e8e93", new string('W', 60));
            Assert.DoesNotContain("font-size=\"26\"", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("\u0001", svg, StringComparison.Ordinal);
        }
    }
}
