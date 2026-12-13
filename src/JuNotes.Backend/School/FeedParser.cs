using System.Globalization;
using System.Xml.Linq;

namespace JuNotes.Backend.School
{
    public sealed record NewsItem(string Key, string Title, string? Link, DateTimeOffset? PublishedAt, string? Summary);

    // RSS 2.0 and Atom, which is what a school website's news come as.
    public static class FeedParser
    {
        public static IReadOnlyList<NewsItem> Parse(string xml) => Parse(settings => System.Xml.XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings));

        // From the bytes: the reader finds the encoding itself (byte order mark, then the declaration).
        public static IReadOnlyList<NewsItem> Parse(byte[] xml) => Parse(settings => System.Xml.XmlReader.Create(new MemoryStream(xml), settings));

        private static IReadOnlyList<NewsItem> Parse(Func<System.Xml.XmlReaderSettings, System.Xml.XmlReader> open)
        {
            XDocument document;
            try
            {
                // The feed comes from outside: a DOCTYPE is refused (DtdProcessing.Prohibit, so no entity is expanded or fetched) and no resolver is set.
                using var reader = open(new System.Xml.XmlReaderSettings { XmlResolver = null, DtdProcessing = System.Xml.DtdProcessing.Prohibit });
                document = XDocument.Load(reader, LoadOptions.None);
            }
            catch (System.Xml.XmlException)
            {
                // Not a feed (a login page, a portal): an error, so the news that are stored stay.
                throw new FeedFetchException("The answer is not a news feed.");
            }

            var root = document.Root ?? throw new FeedFetchException("The answer is not a news feed.");

            return root.Name.LocalName switch
            {
                "rss" => root.Descendants().Where(element => element.Name.LocalName == "item").Select(Rss).OfType<NewsItem>().ToList(),
                "feed" => root.Elements().Where(element => element.Name.LocalName == "entry").Select(Atom).OfType<NewsItem>().ToList(),
                _ => throw new FeedFetchException("The answer is not a news feed."),
            };
        }

        private static NewsItem? Rss(XElement item)
        {
            var title = Text(item, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            var link = WebLink(Text(item, "link"));
            return new NewsItem(Text(item, "guid") ?? link ?? title, title, link, Date(Text(item, "pubDate") ?? Text(item, "date")), Plain(Text(item, "description")));
        }

        private static NewsItem? Atom(XElement entry)
        {
            var title = Text(entry, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            var link = WebLink(entry.Elements().FirstOrDefault(element => element.Name.LocalName == "link" && ((string?)element.Attribute("rel") is null or "alternate"))?.Attribute("href")?.Value);
            return new NewsItem(Text(entry, "id") ?? link ?? title, title, link, Date(Text(entry, "published") ?? Text(entry, "updated")), Plain(Text(entry, "summary") ?? Text(entry, "content")));
        }

        // A link is kept only as an absolute http or https address: a javascript: or data: link must never reach a page.
        internal static string? WebLink(string? value)
            => Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? value!.Trim() : null;

        private static string? Text(XElement parent, string name) => parent.Elements().FirstOrDefault(element => element.Name.LocalName == name)?.Value.Trim();

        private static DateTimeOffset? Date(string? text)
            => text is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;

        // A summary may carry HTML; only the text is kept, and not too much of it.
        internal static string? Plain(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }

            // Entities are decoded first, so escaped markup ("&lt;b&gt;") is stripped as well and no tag is left for the page to show.
            var text = System.Net.WebUtility.HtmlDecode(html);
            text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            // A broken tag with no closing ">" is dropped to its end: no "<" stays.
            var open = text.IndexOf('<', StringComparison.Ordinal);
            if (open >= 0)
            {
                text = text[..open];
            }

            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Trim();
            return text.Length > 600 ? text[..600].TrimEnd() + " …" : text;
        }
    }
}
