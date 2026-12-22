using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using JuNotes.Backend.Library;

namespace JuNotes.Frontend.Files
{
    // The picture of a page as one SVG that loads nothing: what the renderer writes goes through the allow list (SvgAllowList, as before), and then every picture on the page (a photo,
    // a sticker) is put INTO the SVG as a data: address, so the picture asks for no address at all, neither of this server nor of any other (the file answer's policy says img-src data: only).
    // A picture that cannot be read (not the owner's file, gone, too large for the budget, not a JPEG or PNG) is a grey box, as the renderer draws a picture it has no file for.
    internal static partial class PagePicture
    {
        // Together at most this many bytes of pictures in one SVG (a page of photographs must not make an answer of hundreds of megabytes), and at most this many pictures.
        public const long MaxEmbeddedBytes = 12L * 1024 * 1024;
        public const int MaxPictures = 40;

        public delegate Task<(byte[] Bytes, string ContentType)?> OpenPicture(Guid asset, long budget, CancellationToken ct);

        // The page as the renderer draws it, cleaned by the allow list. The addresses of the pictures are still the allow list's own (SvgAllowList.AssetPrefix); Embed removes them.
        public static async Task<string> RenderAsync(LibraryReader reader, PageInfo page, NotebookInfo notebook, CancellationToken ct)
        {
            // the scan or the picture the page has as paper goes under the strokes (as in the export); a PDF page has none (a PDF is no <image>): the page says so, see PagePage
            var backdrop = PageRenderer.BackdropOf(page)?.ToString("D");
            var drawn = PageRenderer.Svg(notebook.Type, PageRenderer.TemplateOf(page, notebook), await reader.StrokesAsync(page.Id, ct), await reader.ObjectsAsync(page.Id, ct), SvgAllowList.AssetPrefix, page.PageSize ?? notebook.PageSize, page.Landscape ?? notebook.Landscape, backdrop: backdrop);
            var cleaned = SvgAllowList.Clean(drawn);
            // white paper in the picture itself: the document view shows it on the surface of the theme, and in the dark one dark ink could not be seen
            return cleaned.Insert(cleaned.IndexOf('>', StringComparison.Ordinal) + 1, "<rect x=\"0\" y=\"0\" width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
        }

        // The cleaned markup with its pictures inside. `open` gives the bytes of a picture of the page's owner (the owner check is the caller's: it opens the file for that person).
        public static async Task<string> EmbedAsync(string cleaned, OpenPicture open, CancellationToken ct)
        {
            var document = XDocument.Parse(cleaned);
            var svg = XNamespace.Get(SvgAllowList.Svg);
            var embedded = new Dictionary<Guid, string?>();
            long used = 0;
            foreach (var image in document.Descendants(svg + "image").ToList())
            {
                string? data = null;
                if (Reference().Match(image.Attribute("href")?.Value ?? string.Empty) is { Success: true } match && Guid.TryParse(match.Groups[1].Value, out var asset))
                {
                    if (!embedded.TryGetValue(asset, out data) && embedded.Count < MaxPictures)
                    {
                        var picture = await open(asset, MaxEmbeddedBytes - used, ct);
                        data = picture is { } found && found.ContentType is "image/png" or "image/jpeg" ? $"data:{found.ContentType};base64,{Convert.ToBase64String(found.Bytes)}" : null;
                        used += data is null ? 0 : picture!.Value.Bytes.Length;
                        embedded[asset] = data;
                    }
                }

                if (data is null)
                {
                    // a grey box where the picture was (the numbers were checked by the allow list)
                    var box = new XElement(svg + "rect", new XAttribute("fill", "#eeeeee"));
                    foreach (var name in new[] { "x", "y", "width", "height" })
                    {
                        if (image.Attribute(name) is { } value)
                        {
                            box.SetAttributeValue(name, value.Value);
                        }
                    }

                    image.ReplaceWith(box);
                }
                else
                {
                    image.SetAttributeValue("href", data);
                }
            }

            return document.Root!.ToString(SaveOptions.DisableFormatting);
        }

        // The check the file answer's tests (and a reviewer) hold the result to: it holds no script, no address of any kind and no reference but a data: picture.
        public static bool LoadsNothing(string markup)
        {
            XDocument document;
            try
            {
                using var reader = XmlReader.Create(new StringReader(markup), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                document = XDocument.Load(reader);
            }
            catch (XmlException)
            {
                return false;
            }

            foreach (var element in document.Descendants())
            {
                if (element.Name.LocalName is "script" or "style" or "a" or "use" or "link" or "iframe" or "object" or "embed" or "animate" or "set")
                {
                    return false;
                }

                foreach (var attribute in element.Attributes())
                {
                    if (attribute.IsNamespaceDeclaration)
                    {
                        continue;
                    }

                    var name = attribute.Name.LocalName;
                    if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || name is "src" or "action" or "formaction")
                    {
                        return false;
                    }

                    if (name == "href" && !(element.Name.LocalName == "image" && DataPicture().IsMatch(attribute.Value)))
                    {
                        return false;
                    }

                    // an address in a value (url(...), a scheme, a protocol-relative address) is not the renderer's: the style values hold none
                    if (attribute.Value.Contains("url(", StringComparison.OrdinalIgnoreCase) || (name != "href" && attribute.Value.Contains("://", StringComparison.Ordinal)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public static byte[] Bytes(string markup) => Encoding.UTF8.GetBytes(markup);

        [GeneratedRegex(@"^/api/web/v1/(?:shared/)?assets/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
        private static partial Regex Reference();

        [GeneratedRegex(@"^data:image/(png|jpeg);base64,[A-Za-z0-9+/]+=*$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
        private static partial Regex DataPicture();
    }
}
