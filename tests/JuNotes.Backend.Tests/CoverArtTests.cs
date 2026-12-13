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
        public void The_colour_turns_only_the_hue_and_the_main_colour_stays_exact()
        {
            var mockup = CoverArt.Svg(Template("bauhaus", "#e63946"), "#8e8e93", "x");
            Assert.Contains("fill=\"#e63946\"", mockup, StringComparison.Ordinal);
            Assert.Contains("fill=\"#1d3557\"", mockup, StringComparison.Ordinal);
            var other = CoverArt.Svg(Template("bauhaus", "#2a9d3f"), "#8e8e93", "x");
            Assert.DoesNotContain("#e63946", other, StringComparison.Ordinal);
            Assert.DoesNotContain("#1d3557", other, StringComparison.Ordinal);
            // near-grey colours stay: the label's white and the kraft paper card
            Assert.Contains("fill=\"#fff\"", CoverArt.Svg(Template("mesh", "#2a9d3f"), "#8e8e93", "x"), StringComparison.Ordinal);
            Assert.Contains("fill=\"#fffdf7\"", CoverArt.Svg(Template("kraft", "#2a9d3f"), "#8e8e93", "x"), StringComparison.Ordinal);
        }

        [Fact]
        public void A_picture_cover_names_no_address_and_a_plain_cover_shows_no_title_unless_asked()
        {
            var svg = CoverArt.Svg(new CoverInfo("image", "#111111", "#111111", Guid.NewGuid(), null), "#8e8e93", "Heft");
            XDocument.Parse(svg);
            Assert.DoesNotContain("href", svg, StringComparison.Ordinal);
            Assert.Contains("#111111", svg, StringComparison.Ordinal);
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

        // ---------- the same cover on iPad and web (I9 to I11) ----------

        [Theory]
        [InlineData("lines", 15, 0)]
        [InlineData("grid", 15 + 11, 0)]
        [InlineData("dots", 0, 15 * 11)]
        public void A_pattern_is_drawn_over_a_plain_and_a_template_cover(string pattern, int lines, int dots)
        {
            foreach (var cover in new[] { new CoverInfo("gradient", "#336699", "#112233", null, null, Pattern: pattern), new CoverInfo("template", "#bdb2ff", "#bdb2ff", null, null, "mesh", "none", pattern) })
            {
                var svg = CoverArt.Svg(cover, "#8e8e93", "Heft");
                XDocument.Parse(svg);
                Assert.Equal(lines, Count(svg, "<line "));
                Assert.Equal(dots, Count(svg, "r=\"1.5\""));
            }

            var none = CoverArt.Svg(new CoverInfo("gradient", "#336699", "#112233", null, null, Pattern: "none"), "#8e8e93", "Heft");
            var unknown = CoverArt.Svg(new CoverInfo("gradient", "#336699", "#112233", null, null, Pattern: "spiral"), "#8e8e93", "Heft");
            Assert.Equal(0, Count(none, "<line ") + Count(none, "r=\"1.5\""));
            Assert.Equal(0, Count(unknown, "<line ") + Count(unknown, "r=\"1.5\""));
        }

        private static readonly string[] EmojiPair = ["\U0001F9F8\U0001F600"];
        private static readonly string[] EmojiAndTitle = ["\U0001F9F8", "Heft"];

        [Fact]
        public void An_emoji_is_drawn_in_the_middle_two_at_most_and_an_sf_symbol_is_not_drawn()
        {
            var svg = CoverArt.Svg(new CoverInfo("gradient", "#336699", "#112233", null, "\U0001F9F8\u0001\U0001F600\U0001F680", Symbol: "function"), "#8e8e93", "Heft");
            Assert.Contains("x=\"150\" y=\"200\" font-size=\"102\"", svg, StringComparison.Ordinal);
            Assert.Equal(EmojiPair, TextsOf(svg));
            Assert.DoesNotContain("function", svg, StringComparison.Ordinal);

            var onlySymbol = CoverArt.Svg(new CoverInfo("gradient", "#336699", "#112233", null, null, Symbol: "function"), "#8e8e93", "Heft");
            Assert.DoesNotContain("<text", onlySymbol, StringComparison.Ordinal);
            Assert.DoesNotContain("function", onlySymbol, StringComparison.Ordinal);
        }

        [Fact]
        public void On_a_plain_cover_the_title_comes_after_the_pattern_and_the_emoji()
        {
            var svg = CoverArt.Svg(new CoverInfo("color", "#336699", "#336699", null, "\U0001F9F8", Title: "big", Pattern: "lines"), "#8e8e93", "Heft");
            Assert.Equal(EmojiAndTitle, TextsOf(svg));
            Assert.True(svg.LastIndexOf("<line ", StringComparison.Ordinal) < svg.IndexOf("font-size=\"102\"", StringComparison.Ordinal));
            Assert.True(svg.IndexOf("font-size=\"102\"", StringComparison.Ordinal) < svg.IndexOf("font-size=\"56\"", StringComparison.Ordinal));
        }

        [Fact]
        public void An_empty_title_leaves_out_the_label_box_and_the_text()
        {
            var template = CoverArt.Svg(Template("mesh", title: "label"), "#8e8e93", "  ");
            var plain = CoverArt.Svg(new CoverInfo("color", "#336699", "#336699", null, null, Title: "label"), "#8e8e93", string.Empty);
            foreach (var svg in new[] { template, plain })
            {
                XDocument.Parse(svg);
                Assert.DoesNotContain("fill-opacity=\".92\"", svg, StringComparison.Ordinal);
                Assert.DoesNotContain("<text", svg, StringComparison.Ordinal);
            }

            Assert.Contains("fill-opacity=\".92\"", CoverArt.Svg(Template("mesh", title: "label"), "#8e8e93", "Heft"), StringComparison.Ordinal);
        }

        [Fact]
        public void The_title_is_cut_and_sized_by_letters_as_she_sees_them_not_by_code_units()
        {
            // ten emoji are twenty code units; counted as ten they fit the label at its full size 26 (196 / (0.58 * 10) = 33)
            var emoji = CoverArt.Svg(Template("mesh", title: "label"), "#8e8e93", string.Concat(Enumerable.Repeat("\U0001F600", 10)));
            Assert.Contains("font-size=\"26\"", emoji, StringComparison.Ordinal);

            var long40 = CoverArt.Svg(Template("mesh", title: "label"), "#8e8e93", new string('a', 50));
            Assert.Equal(new[] { new string('a', 40) }, TextsOf(long40));
            var family = string.Concat(Enumerable.Repeat("\U0001F468\u200D\U0001F469\u200D\U0001F467", 41));   // one letter each
            var cut = Assert.Single(TextsOf(CoverArt.Svg(Template("mesh", title: "label"), "#8e8e93", family)));
            Assert.Equal(40, new System.Globalization.StringInfo(cut).LengthInTextElements);
        }

        [Fact]
        public void A_cover_without_a_colour_takes_the_folder_colour_the_one_fallback()
        {
            foreach (var cover in new[] { new CoverInfo("color", string.Empty, string.Empty, null, null), new CoverInfo("gradient", string.Empty, string.Empty, null, null) })
            {
                var svg = CoverArt.Svg(cover, "#a1b2c3", "Heft");
                XDocument.Parse(svg);
                Assert.Contains("#a1b2c3", svg, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("#8e8e93", svg, StringComparison.Ordinal);
            }

            // a template is tinted by it
            Assert.Equal(CoverArt.Svg(Template("waves", "#a1b2c3"), "#000000", "Heft"), CoverArt.Svg(new CoverInfo("template", string.Empty, string.Empty, null, null, "waves"), "#a1b2c3", "Heft"));
        }

        // The words on the cover, read the way a viewer reads them.
        private static List<string> TextsOf(string svg) => XDocument.Parse(svg).Descendants().Where(element => element.Name.LocalName == "text").Select(element => element.Value).ToList();

        private static int Count(string text, string part)
        {
            var count = 0;
            for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }
    }
}
