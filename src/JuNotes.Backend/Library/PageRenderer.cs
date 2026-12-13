using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;

namespace JuNotes.Backend.Library
{
    // A page as SVG, drawn in the page's own units (a sheet of paper is 595 by 842, a whiteboard 3000 by 2000), so it looks the same at any size. The printed
    // lines of the paper and her strokes are drawn here; text the app printed on the page is laid over it by the web page itself.
    public static class PageRenderer
    {
        public const double PageWidth = 595;
        public const double PageHeight = 842;
        public const double BoardWidth = 3000;
        public const double BoardHeight = 2000;

        // The sheets of paper, upright, in the same units as on the iPad (JuNotesCore PageSizeKind): an unknown name is an A4 sheet.
        public static (double Width, double Height) PaperSize(string? pageSize) => pageSize switch
        {
            "a5" => (420, 595),
            "letter" => (612, 792),
            "screen" => (600, 800),
            _ => (PageWidth, PageHeight),
        };

        public static (double Width, double Height) SizeOf(string notebookType, string? pageSize = null, bool landscape = false)
        {
            if (notebookType == "whiteboard")
            {
                return (BoardWidth, BoardHeight);
            }

            var (width, height) = PaperSize(pageSize);
            return landscape ? (height, width) : (width, height);
        }

        public static string Svg(string notebookType, string template, IReadOnlyList<StrokeInfo> strokes, IReadOnlyList<ObjectInfo>? objects = null, string assetPath = "/Notes/Asset/", string? pageSize = null, bool landscape = false, Func<Guid, string?>? fileName = null, string? backdrop = null)
        {
            var (width, height) = SizeOf(notebookType, pageSize, landscape);
            var svg = new StringBuilder();
            svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {Num(width)} {Num(height)}\" preserveAspectRatio=\"xMidYMid meet\">");
            svg.Append("<g class=\"paper\" stroke-width=\"0.6\">");
            Background(svg, template, width, height);
            svg.Append("</g>");

            // The scan or the paper picture of the page (only the export gives one): drawn over the printed paper, under everything else.
            if (backdrop is not null)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<image href=\"{WebUtility.HtmlEncode(assetPath + backdrop)}\" x=\"0\" y=\"0\" width=\"{Num(width)}\" height=\"{Num(height)}\" preserveAspectRatio=\"xMidYMid meet\"/>");
            }

            // Photos, text boxes, stickers and tape lie under the handwriting, as on the iPad; recordings lie on top.
            var items = objects ?? [];
            svg.Append("<g class=\"objects\">");
            foreach (var item in items.Where(item => item.Type != "audio"))
            {
                Item(svg, item, assetPath, fileName);
            }

            svg.Append("</g><g class=\"ink\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
            foreach (var stroke in strokes)
            {
                Stroke(svg, stroke);
            }

            svg.Append("</g><g class=\"recordings\">");
            foreach (var item in items.Where(item => item.Type == "audio"))
            {
                Item(svg, item, assetPath, fileName);
            }

            svg.Append("</g></svg>");
            return svg.ToString();
        }

        // One object. Every value from the data is checked or encoded on its way into the SVG: colours must be plain hex, numbers finite and bounded, text encoded.
        private static void Item(StringBuilder svg, ObjectInfo item, string assetPath, Func<Guid, string?>? fileName)
        {
            var x = Clamp(item.X, -5000, 5000);
            var y = Clamp(item.Y, -5000, 5000);
            var width = Clamp(item.Width, 1, 5000);
            var height = Clamp(item.Height, 1, 5000);
            var rotation = Clamp(item.Rotation, -3600, 3600);
            svg.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({Num(rotation)} {Num(x + (width / 2))} {Num(y + (height / 2))})\">");
            switch (item.Type)
            {
                case "text":
                    var size = Clamp(item.FontSize, 6, 200);
                    svg.Append(CultureInfo.InvariantCulture, $"<foreignObject x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\"><div xmlns=\"http://www.w3.org/1999/xhtml\" style=\"font:{Num(size)}px sans-serif;color:{SafeColor(item.Color, "#1d1d1f")};white-space:pre-wrap;overflow-wrap:anywhere\">{Escape(item.Text)}</div></foreignObject>");
                    break;
                case "image":
                    // With a resolver (the export) the href names the file as it is in the ZIP; a picture that is not there leaves a grey box.
                    var target = item.AssetId is { } picture ? (fileName is null ? picture.ToString() : fileName(picture)) : null;
                    if (target is not null)
                    {
                        svg.Append(CultureInfo.InvariantCulture, $"<image href=\"{WebUtility.HtmlEncode(assetPath + target)}\" x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\" preserveAspectRatio=\"xMidYMid slice\"/>");
                    }
                    else
                    {
                        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\" fill=\"#eeeeee\" stroke=\"none\"/>");
                    }

                    break;
                case "sticker":
                    // An emoji is drawn as it is. A symbol of the iPad has no counterpart here and becomes a star in its colour.
                    var glyph = item.Text is { Length: > 0 } text && !text.Any(char.IsAsciiLetter) ? text : "★";
                    var fill = glyph == item.Text ? "#000000" : SafeColor(item.Color, "#ff9f0a");
                    svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{Num(x + (width / 2))}\" y=\"{Num(y + (height / 2))}\" font-size=\"{Num(Math.Min(width, height) * 0.8)}\" text-anchor=\"middle\" dominant-baseline=\"central\" fill=\"{fill}\" stroke=\"none\">{Escape(glyph)}</text>");
                    break;
                case "tape":
                    svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\" fill=\"{SafeColor(item.Color, "#ffd15c")}\" fill-opacity=\"0.62\" stroke=\"none\"/>");
                    break;
                case "cover":
                    // a strip that hides an answer on the iPad (D2): here only its place is shown, since nothing can be uncovered in the web
                    svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\" rx=\"4\" fill=\"{SafeColor(item.Color, "#6c5ce7")}\" fill-opacity=\"0.12\" stroke=\"{SafeColor(item.Color, "#6c5ce7")}\" stroke-opacity=\"0.5\" stroke-dasharray=\"6 4\"/>");
                    break;
                case "link":
                    // a reference to another page (C4): drawn as a chip with its words; following it is for the iPad
                    svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\" rx=\"{Num(height / 2)}\" fill=\"#ece9fd\" stroke=\"#6c5ce7\" stroke-width=\"1\"/><text x=\"{Num(x + (width / 2))}\" y=\"{Num(y + (height / 2))}\" font-size=\"{Num(Math.Min(14, height * 0.45))}\" text-anchor=\"middle\" dominant-baseline=\"central\" fill=\"#3d2fb5\" stroke=\"none\">↪ {Escape(item.Text)}</text>");
                    break;
                case "audio":
                    svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{Num(x)}\" y=\"{Num(y)}\" width=\"{Num(width)}\" height=\"{Num(height)}\" rx=\"{Num(height / 2)}\" fill=\"#6c5ce7\" stroke=\"none\"/><text x=\"{Num(x + (width / 2))}\" y=\"{Num(y + (height / 2))}\" font-size=\"{Num(Math.Min(14, height * 0.45))}\" text-anchor=\"middle\" dominant-baseline=\"central\" fill=\"#ffffff\" stroke=\"none\">▶ Aufnahme</text>");
                    break;
            }

            svg.Append("</g>");
        }

        // Text from the data goes into markup: what XML 1.0 does not allow at all (control characters but newline and tab, U+FFFE and U+FFFF, a lone surrogate) is dropped, a valid surrogate pair
        // (an emoji) stays; the rest is encoded.
        internal static string Escape(string? text)
        {
            if (text is null)
            {
                return string.Empty;
            }

            var kept = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    kept.Append(text[i]).Append(text[i + 1]);
                    i++;
                }
                else if (XmlConvert.IsXmlChar(text[i]))
                {
                    kept.Append(text[i]);
                }
            }

            return WebUtility.HtmlEncode(kept.ToString());
        }

        // The printed paper a page is drawn on: a page with a paper of her own (a picture or a PDF as paper), a scan or a PDF page has no printed ruling. One place for the picture, the export and the web view.
        public static string TemplateOf(PageInfo page, NotebookInfo notebook)
            => page.ContentType == "drawing" && page.PaperAssetId is null ? page.Template ?? notebook.Template : "blank";

        // The file drawn under the strokes: the picture the page was given as paper, or the scan. A PDF cannot be an <image> in a browser, so a PDF page has none.
        public static Guid? BackdropOf(PageInfo page)
            => page.PaperAssetId is { } paper ? (page.PaperIsPdf ? null : paper) : page.ContentType == "scan" ? page.AssetId : null;

        private static double Clamp(double value, double low, double high) => double.IsFinite(value) ? Math.Min(high, Math.Max(low, value)) : low;

        // A colour from the data goes into an attribute, so only a plain hex colour is allowed through.
        internal static string SafeColor(string? color, string fallback)
            => color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit) ? color : fallback;

        private static readonly string[] Days = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

        // The printed paper, drawn as in the app: ruled (three distances, with a margin), grids, dots, Cornell, a checklist or a week planner.
        internal static void Background(StringBuilder svg, string template, double width, double height)
        {
            const string line = "#c7ddf5";
            const string margin = "#f5a3a3";
            var lineSpacing = template switch { "ruled" or "cornell" => 28.0, "ruledMedium" => 20.0, "ruledFine" => 14.0, _ => 0.0 };
            var lineTop = template switch { "ruled" => 60.0, "cornell" => 90.0, "ruledMedium" or "ruledFine" => 50.0, _ => 0.0 };
            var gridSpacing = template switch { "grid" => 20.0, "gridFine" => 14.0, "gridLarge" => 28.0, _ => 0.0 };

            if (lineSpacing > 0)
            {
                Lines(svg, line, width, height, lineSpacing, lineTop);
            }

            if (template is "ruled" or "ruledMedium" or "ruledFine")
            {
                Line(svg, margin, 64, 0, 64, height, 1);
            }

            if (gridSpacing > 0)
            {
                Lines(svg, line, width, height, gridSpacing, 0);
                for (var x = gridSpacing; x < width; x += gridSpacing)
                {
                    Line(svg, line, x, 0, x, height, 0.6);
                }
            }

            switch (template)
            {
                case "dotted":
                    for (var y = 20.0; y < height; y += 20)
                    {
                        for (var x = 20.0; x < width; x += 20)
                        {
                            svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{Num(x)}\" cy=\"{Num(y)}\" r=\"0.9\" fill=\"#b3b3b3\" stroke=\"none\"/>");
                        }
                    }

                    break;
                case "cornell":
                    Line(svg, margin, 170, 70, 170, height - 150, 1);
                    Line(svg, margin, 0, height - 150, width, height - 150, 1);
                    break;
                case "checklist":
                    for (var y = 70.0; y < height - 30; y += 38)
                    {
                        Line(svg, line, 70, y, width - 40, y, 0.8);
                        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"40\" y=\"{Num(y - 22)}\" width=\"18\" height=\"18\" rx=\"3\" fill=\"none\" stroke=\"#999999\" stroke-width=\"1\"/>");
                    }

                    break;
                case "planner":
                    var top = 60.0;
                    var bottom = height - 40;
                    var block = (bottom - top) / 7;
                    for (var index = 0; index < 7; index++)
                    {
                        var y = top + (block * index);
                        Line(svg, margin, 30, y, width - 30, y, 1);
                        svg.Append(CultureInfo.InvariantCulture, $"<text x=\"36\" y=\"{Num(y + 18)}\" font-size=\"12\" font-weight=\"600\" fill=\"#8c8c8c\" stroke=\"none\">{Days[index]}</text>");
                    }

                    Line(svg, margin, 30, bottom, width - 30, bottom, 1);
                    break;
            }
        }

        private static void Lines(StringBuilder svg, string color, double width, double height, double spacing, double top)
        {
            for (var y = Math.Max(top, spacing); y < height; y += spacing)
            {
                Line(svg, color, 0, y, width, y, 0.6);
            }
        }

        private static void Line(StringBuilder svg, string color, double x1, double y1, double x2, double y2, double weight)
            => svg.Append(CultureInfo.InvariantCulture, $"<line x1=\"{Num(x1)}\" y1=\"{Num(y1)}\" x2=\"{Num(x2)}\" y2=\"{Num(y2)}\" stroke=\"{color}\" stroke-width=\"{Num(weight)}\"/>");

        private static void Stroke(StringBuilder svg, StrokeInfo stroke)
        {
            if (stroke.Points.Count == 0)
            {
                return;
            }

            var marker = stroke.Tool == "marker";
            var path = new StringBuilder();
            path.Append(CultureInfo.InvariantCulture, $"M{Num(stroke.Points[0].X)} {Num(stroke.Points[0].Y)}");
            if (stroke.Points.Count == 1)
            {
                // A tap leaves a dot: a zero-length line with round caps.
                path.Append(CultureInfo.InvariantCulture, $" L{Num(stroke.Points[0].X)} {Num(stroke.Points[0].Y)}");
            }

            for (var index = 1; index < stroke.Points.Count; index++)
            {
                path.Append(CultureInfo.InvariantCulture, $" L{Num(stroke.Points[index].X)} {Num(stroke.Points[index].Y)}");
            }

            svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{path}\" stroke=\"{SafeColor(stroke.Color)}\" stroke-width=\"{Num(Math.Clamp(stroke.Width, 0.5, 60))}\"{(marker ? " stroke-opacity=\"0.45\"" : "")}/>");
        }

        // A colour from the data may only be a hex colour: it goes into markup, so nothing else is allowed through.
        internal static string SafeColor(string? color)
            => color is { Length: 7 } && color[0] == '#' && color[1..].All(char.IsAsciiHexDigit) ? color : "#000000";

        private static string Num(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
    }
}
