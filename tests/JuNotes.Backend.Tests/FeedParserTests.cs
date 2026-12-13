using JuNotes.Backend.School;

namespace JuNotes.Backend.Tests
{
    public class FeedParserTests
    {
        [Fact]
        public void An_rss_feed_gives_its_items()
        {
            var items = FeedParser.Parse("""
                <?xml version="1.0"?><rss version="2.0"><channel><title>Schule</title>
                <item><title>Elternabend</title><link>https://s.example/n/1</link><guid>g1</guid><pubDate>Wed, 18 Nov 2026 10:00:00 GMT</pubDate><description>&lt;p&gt;Am &lt;b&gt;Dienstag&lt;/b&gt; um 19 Uhr.&lt;/p&gt;</description></item>
                <item><title>Ohne Guid</title><link>https://s.example/n/2</link></item>
                <item><description>kein Titel</description></item>
                </channel></rss>
                """);

            Assert.Equal(2, items.Count);
            Assert.Equal("g1", items[0].Key);
            Assert.Equal("Elternabend", items[0].Title);
            Assert.Equal(new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero), items[0].PublishedAt);
            Assert.Equal("Am Dienstag um 19 Uhr.", items[0].Summary);
            Assert.Equal("https://s.example/n/2", items[1].Key);
        }

        [Fact]
        public void An_atom_feed_gives_its_entries()
        {
            var items = FeedParser.Parse("""
                <feed xmlns="http://www.w3.org/2005/Atom"><title>Schule</title>
                <entry><title>Sportfest</title><id>urn:1</id><link rel="alternate" href="https://s.example/a"/><published>2026-11-17T08:00:00+01:00</published><summary>Alle machen mit.</summary></entry>
                </feed>
                """);

            var item = Assert.Single(items);
            Assert.Equal("urn:1", item.Key);
            Assert.Equal("https://s.example/a", item.Link);
            Assert.Equal(new DateTimeOffset(2026, 11, 17, 7, 0, 0, TimeSpan.Zero), item.PublishedAt!.Value.ToUniversalTime());
        }

        [Fact]
        public void A_long_summary_is_shortened()
        {
            var item = Assert.Single(FeedParser.Parse($"<rss><channel><item><title>T</title><description>{new string('a', 2000)}</description></item></channel></rss>"));

            Assert.True(item.Summary!.Length < 700);
            Assert.EndsWith("…", item.Summary);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not xml")]
        [InlineData("<html><body>captive portal</body></html>")]
        public void Anything_else_is_a_failure_not_an_empty_feed(string text) => Assert.Throws<FeedFetchException>(() => FeedParser.Parse(text));

        [Theory]
        [InlineData("""<?xml version="1.0"?><!DOCTYPE rss [<!ENTITY x SYSTEM "file:///etc/passwd">]><rss><channel><item><title>&x;</title></item></channel></rss>""")]
        [InlineData("""<?xml version="1.0"?><!DOCTYPE rss [<!ENTITY a "aaaa"><!ENTITY b "&a;&a;&a;&a;">]><rss><channel><item><title>&b;</title></item></channel></rss>""")]
        public void A_doctype_is_refused_so_no_entity_is_read_or_expanded(string xml) => Assert.Throws<FeedFetchException>(() => FeedParser.Parse(xml));

        [Fact]
        public void A_feed_in_latin1_is_read_from_its_declaration()
        {
            var bytes = System.Text.Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss><channel><item><title>Schülerfest</title></item></channel></rss>");

            Assert.Equal("Schülerfest", Assert.Single(FeedParser.Parse(bytes)).Title);
        }

        [Fact]
        public void A_feed_in_utf16_with_a_byte_order_mark_is_read()
        {
            var bytes = System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("<rss><channel><item><title>Fähre</title></item></channel></rss>")).ToArray();

            Assert.Equal("Fähre", Assert.Single(FeedParser.Parse(bytes)).Title);
        }

        [Fact]
        public void A_feed_with_a_byte_order_mark_parses()
        {
            var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat("<rss><channel><item><title>T</title></item></channel></rss>"u8.ToArray()).ToArray();

            Assert.Equal("T", Assert.Single(FeedParser.Parse(bytes)).Title);
            Assert.Equal("T", Assert.Single(FeedParser.Parse("\uFEFF<rss><channel><item><title>T</title></item></channel></rss>")).Title);
        }

        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("data:text/html,x")]
        [InlineData("/relative/path")]
        [InlineData("ftp://s.example/a")]
        public void A_link_that_is_not_an_absolute_web_address_is_dropped(string link)
        {
            var rss = Assert.Single(FeedParser.Parse($"<rss><channel><item><title>T</title><link>{link}</link></item></channel></rss>"));
            var atom = Assert.Single(FeedParser.Parse($"<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title>T</title><link href=\"{link}\"/></entry></feed>"));

            Assert.Null(rss.Link);
            Assert.Null(atom.Link);
        }

        [Fact]
        public void A_web_link_is_kept()
            => Assert.Equal("https://s.example/n/1", Assert.Single(FeedParser.Parse("<rss><channel><item><title>T</title><link>https://s.example/n/1</link></item></channel></rss>")).Link);

        [Fact]
        public void Escaped_markup_in_a_summary_is_stripped_too()
        {
            var item = Assert.Single(FeedParser.Parse("<rss><channel><item><title>T</title><description>&amp;lt;b&amp;gt;Elternabend&amp;lt;/b&amp;gt; &amp;lt;script&amp;gt;x&amp;lt;/script&amp;gt; um 19 Uhr</description></item></channel></rss>"));

            Assert.DoesNotContain("<", item.Summary);
            Assert.StartsWith("Elternabend", item.Summary);
        }

        [Theory]
        [InlineData("a <b>bold</b> c")]
        [InlineData("a &lt;script&gt;alert(1)")]
        [InlineData("a <img src=x onerror=alert(1)")]
        [InlineData("1 < 2 and more")]
        public void Plain_leaves_no_angle_bracket(string html) => Assert.DoesNotContain('<', FeedParser.Plain(html)!);
    }
}
