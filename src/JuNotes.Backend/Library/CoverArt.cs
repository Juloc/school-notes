using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;

namespace JuNotes.Backend.Library
{
    // The front of a notebook as one self-contained SVG (viewBox 0 0 300 400): no script, no outside address, only checked colours, the title escaped.
    // The twelve templates are the owner-approved ones of docs/mockup/umschlaege.html; each is tinted by the cover's first colour (ColorA takes the place of the template's
    // main colour, the other colours of the template keep their hue distance, saturation and lightness relation to it). iPad and web draw the same set.
    public static class CoverArt
    {
        public static readonly IReadOnlyList<string> Templates = ["mesh", "waves", "terrazzo", "bauhaus", "stripes", "sunset", "arcs", "leaves", "gingham", "stars", "confetti", "kraft"];

        private const string Font = "Inter Tight,system-ui,sans-serif";
        private const string Dark = "#1d1a16";

        public static string Svg(CoverInfo? cover, string fallbackColor, string title)
        {
            var fallback = PageRenderer.SafeColor(fallbackColor, "#8e8e93");
            var a = PageRenderer.SafeColor(cover?.ColorA, fallback);
            var b = PageRenderer.SafeColor(cover?.ColorB, a);
            var text = Clean(title, 40);
            var svg = new StringBuilder("<svg viewBox=\"0 0 300 400\" xmlns=\"http://www.w3.org/2000/svg\" aria-hidden=\"true\">");
            var id = "cv-" + a[1..].ToLowerInvariant();
            var style = cover?.Style ?? "color";
            var mode = cover?.Title is "label" or "big" or "small" or "none" ? cover.Title : null;

            var template = style == "template" && cover?.Template is { } name && Templates.Contains(name) ? name : null;
            if (template is not null)
            {
                Template(svg, template, a, mode, text, id);
                Decoration(svg, cover);
            }
            else
            {
                switch (style)
                {
                    case "color":
                        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{a}\"/>");
                        break;
                    case "image":
                        // her picture is not named here: an SVG shown as an image loads nothing, and the file answer sends the picture itself; the colour stays as its ground
                        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{a}\"/>");
                        break;
                    default:
                        svg.Append(CultureInfo.InvariantCulture, $"<defs><linearGradient id=\"{id}-g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"{a}\"/><stop offset=\"1\" stop-color=\"{b}\"/></linearGradient></defs><rect width=\"300\" height=\"400\" fill=\"url(#{id}-g)\"/>");
                        break;
                }

                Decoration(svg, cover);

                // a plain cover shows the title only when she asked for it, and after the pattern and the emoji, as on the iPad
                if (mode is not (null or "none"))
                {
                    svg.Append(Title(text, mode, Luminance(a) < 0.5 ? "#ffffff" : Dark));
                }
            }

            svg.Append("<rect width=\"14\" height=\"400\" fill=\"#000\" fill-opacity=\".10\"/></svg>");
            return svg.ToString();
        }

        // ---------- the twelve templates ----------

        private static void Template(StringBuilder s, string name, string a, string? requested, string title, string id)
        {
            switch (name)
            {
                case "mesh":
                {
                    var t = new Tint(a, "#bdb2ff");
                    s.Append(CultureInfo.InvariantCulture, $"<defs><filter id=\"{id}-b\"><feGaussianBlur stdDeviation=\"40\"/></filter></defs><rect width=\"300\" height=\"400\" fill=\"{t.Of("#f6d5e4")}\"/><g filter=\"url(#{id}-b)\"><circle cx=\"60\" cy=\"80\" r=\"120\" fill=\"{t.Of("#ffd6a5")}\"/><circle cx=\"260\" cy=\"140\" r=\"120\" fill=\"{t.Of("#bdb2ff")}\"/><circle cx=\"120\" cy=\"360\" r=\"140\" fill=\"{t.Of("#a0e7e5")}\"/></g>");
                    Mode(s, title, requested, "label", Dark);
                    break;
                }

                case "waves":
                {
                    var t = new Tint(a, "#1d7874");
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#0f4c5c")}\"/><path d=\"M0 230 C80 200 160 270 300 220 V400 H0Z\" fill=\"{t.Of("#1d7874")}\"/><path d=\"M0 280 C90 250 190 320 300 270 V400 H0Z\" fill=\"{t.Of("#5fb49c")}\"/><path d=\"M0 330 C100 300 200 370 300 320 V400 H0Z\" fill=\"{t.Of("#c4f1be")}\"/>");
                    var mode = requested ?? "label";
                    if (mode is "label" or "big")
                    {
                        s.Append(Text(title, 28, 90, mode == "big" ? 56 : 44, "800", "#ffffff", 244));
                    }
                    else if (mode == "small")
                    {
                        s.Append(Text(title, 28, 368, 24, "700", t.Of("#0f4c5c"), 244));
                    }

                    break;
                }

                case "terrazzo":
                {
                    var t = new Tint(a, "#e07a5f");
                    string[] c = [t.Of("#e07a5f"), t.Of("#3d405b"), t.Of("#81b29a"), t.Of("#f2cc8f")];
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#f4f1de")}\"/>");
                    for (var i = 0; i < 46; i++)
                    {
                        var x = i * 97 % 300;
                        var y = (i * 53 + (i % 7 * 31)) % 400;
                        var r = 4 + (i % 5 * 2);
                        s.Append(CultureInfo.InvariantCulture, $"<ellipse cx=\"{x}\" cy=\"{y}\" rx=\"{r + 3}\" ry=\"{r}\" transform=\"rotate({i * 37} {x} {y})\" fill=\"{c[i % 4]}\"/>");
                    }

                    Mode(s, title, requested, "label", Dark);
                    break;
                }

                case "bauhaus":
                {
                    var t = new Tint(a, "#e63946");
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#f1e9da")}\"/><circle cx=\"210\" cy=\"110\" r=\"70\" fill=\"{t.Of("#e63946")}\"/><path d=\"M40 190 A80 80 0 0 1 200 190 Z\" fill=\"{t.Of("#1d3557")}\"/><rect x=\"40\" y=\"190\" width=\"160\" height=\"40\" fill=\"{t.Of("#f4a261")}\"/><rect x=\"200\" y=\"190\" width=\"60\" height=\"130\" fill=\"{t.Of("#2a9d8f")}\"/>");
                    Mode(s, title, requested, "small", t.Of("#1d3557"));
                    break;
                }

                case "stripes":
                {
                    var t = new Tint(a, "#e5989b");
                    s.Append(CultureInfo.InvariantCulture, $"<defs><pattern id=\"{id}-p\" width=\"40\" height=\"40\" patternUnits=\"userSpaceOnUse\" patternTransform=\"rotate(35)\"><rect width=\"40\" height=\"40\" fill=\"{t.Of("#ffb4a2")}\"/><rect width=\"18\" height=\"40\" fill=\"{t.Of("#e5989b")}\"/></pattern></defs><rect width=\"300\" height=\"400\" fill=\"url(#{id}-p)\"/>");
                    Mode(s, title, requested, "label", Dark);
                    break;
                }

                case "sunset":
                {
                    var t = new Tint(a, "#ff7e5f");
                    s.Append(CultureInfo.InvariantCulture, $"<defs><linearGradient id=\"{id}-g\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"{t.Of("#ff7e5f")}\"/><stop offset=\".6\" stop-color=\"{t.Of("#feb47b")}\"/><stop offset=\"1\" stop-color=\"{t.Of("#ffe29a")}\"/></linearGradient><filter id=\"{id}-n\"><feTurbulence type=\"fractalNoise\" baseFrequency=\".9\" numOctaves=\"2\"/><feColorMatrix values=\"0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  0 0 0 .18 0\"/></filter></defs><rect width=\"300\" height=\"400\" fill=\"url(#{id}-g)\"/><circle cx=\"150\" cy=\"250\" r=\"70\" fill=\"{t.Of("#fff6e0")}\" fill-opacity=\".8\"/><rect width=\"300\" height=\"400\" filter=\"url(#{id}-n)\"/>");
                    Mode(s, title, requested, "small", t.Of("#5b2a1c"));
                    break;
                }

                case "arcs":
                {
                    var t = new Tint(a, "#264653");
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#264653")}\"/>");
                    for (var i = 0; i < 9; i++)
                    {
                        s.Append(CultureInfo.InvariantCulture, $"<circle cx=\"300\" cy=\"0\" r=\"{60 + (i * 34)}\" fill=\"none\" stroke=\"{t.Of("#e9c46a")}\" stroke-width=\"3\"/>");
                    }

                    Mode(s, title, requested, "big", "#ffffff");
                    break;
                }

                case "leaves":
                {
                    var t = new Tint(a, "#588157");
                    string[] c = [t.Of("#588157"), t.Of("#a3b18a"), t.Of("#3a5a40")];
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#dad7cd")}\"/>");
                    for (var i = 0; i < 9; i++)
                    {
                        var x = 40 + (i % 3 * 110);
                        var y = 40 + (i / 3 * 70);
                        s.Append(CultureInfo.InvariantCulture, $"<path d=\"M{x} {y} q30 -40 60 0 q-30 40 -60 0z\" fill=\"{c[i % 3]}\" transform=\"rotate({-30 + (i * 17)} {x + 30} {y})\"/>");
                    }

                    Mode(s, title, requested, "label", Dark);
                    break;
                }

                case "gingham":
                {
                    var t = new Tint(a, "#9bb7e0");
                    s.Append(CultureInfo.InvariantCulture, $"<defs><pattern id=\"{id}-p\" width=\"36\" height=\"36\" patternUnits=\"userSpaceOnUse\"><rect width=\"36\" height=\"36\" fill=\"#fff\"/><rect width=\"18\" height=\"36\" fill=\"{t.Of("#9bb7e0")}\" fill-opacity=\".55\"/><rect width=\"36\" height=\"18\" fill=\"{t.Of("#9bb7e0")}\" fill-opacity=\".55\"/></pattern></defs><rect width=\"300\" height=\"400\" fill=\"url(#{id}-p)\"/>");
                    Mode(s, title, requested, "label", Dark);
                    break;
                }

                case "stars":
                {
                    var t = new Tint(a, "#14213d");
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#14213d")}\"/>");
                    for (var i = 0; i < 60; i++)
                    {
                        s.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{i * 71 % 300}\" cy=\"{i * 113 % 330}\" r=\"{(i % 3 * 0.8) + 0.6:0.##}\" fill=\"#fff\" fill-opacity=\"{0.4 + (i % 4 * 0.15):0.##}\"/>");
                    }

                    s.Append(CultureInfo.InvariantCulture, $"<circle cx=\"220\" cy=\"80\" r=\"28\" fill=\"{t.Of("#fca311")}\"/>");
                    Mode(s, title, requested, "small", "#ffffff");
                    break;
                }

                case "confetti":
                {
                    var t = new Tint(a, "#ff595e");
                    string[] c = [t.Of("#ff595e"), t.Of("#ffca3a"), t.Of("#8ac926"), t.Of("#1982c4"), t.Of("#6a4c93")];
                    s.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{t.Of("#fffaf0")}\"/>");
                    for (var i = 0; i < 40; i++)
                    {
                        var x = i * 89 % 290;
                        var y = i * 61 % 390;
                        s.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{y}\" width=\"10\" height=\"4\" rx=\"2\" fill=\"{c[i % 5]}\" transform=\"rotate({i * 29} {x} {y})\"/>");
                    }

                    Mode(s, title, requested, "label", Dark);
                    break;
                }

                case "kraft":
                {
                    var t = new Tint(a, "#c8a27a");
                    s.Append(CultureInfo.InvariantCulture, $"<defs><filter id=\"{id}-n\"><feTurbulence type=\"fractalNoise\" baseFrequency=\".6\" numOctaves=\"3\"/><feColorMatrix values=\"0 0 0 0 .3  0 0 0 0 .2  0 0 0 0 .1  0 0 0 .22 0\"/></filter></defs><rect width=\"300\" height=\"400\" fill=\"{t.Of("#c8a27a")}\"/><rect width=\"300\" height=\"400\" filter=\"url(#{id}-n)\"/>");
                    var mode = requested ?? "label";
                    if (mode != "none")
                    {
                        var size = mode == "big" ? 40 : mode == "small" ? 22 : 30;
                        s.Append(CultureInfo.InvariantCulture, $"<rect x=\"36\" y=\"70\" width=\"228\" height=\"110\" rx=\"8\" fill=\"#fffdf7\"/><line x1=\"56\" y1=\"140\" x2=\"244\" y2=\"140\" stroke=\"#d9cbb7\" stroke-width=\"2\"/>");
                        s.Append(Fit($"<text x=\"150\" y=\"125\" font-family=\"Georgia,serif\" font-size=\"\u0001\" font-style=\"italic\" text-anchor=\"middle\" fill=\"#3b2f25\">{Esc(title)}</text>", title, size, 200));
                    }

                    break;
                }
            }
        }

        // ---------- pattern and emoji (over every cover, under a plain cover's title, as on the iPad) ----------

        // Lines, grid and dots of the iPad's CoverView in the 300 x 400 space (its step is a twelfth of the width), white at 22 percent. The emoji sits in the middle at a third
        // of the width. A symbol of the iPad (SF Symbols, Apple's own font) cannot be drawn here: it stays out, DECISIONS 34.
        private static void Decoration(StringBuilder s, CoverInfo? cover)
        {
            const int step = 25;
            const string ink = "fill=\"none\" stroke=\"#fff\" stroke-opacity=\".22\"";
            switch (cover?.Pattern)
            {
                case "lines":
                    for (var y = step; y < 400; y += step)
                    {
                        s.Append(CultureInfo.InvariantCulture, $"<line x1=\"0\" y1=\"{y}\" x2=\"300\" y2=\"{y}\" {ink} stroke-width=\"1\"/>");
                    }

                    break;
                case "grid":
                    for (var y = step; y < 400; y += step)
                    {
                        s.Append(CultureInfo.InvariantCulture, $"<line x1=\"0\" y1=\"{y}\" x2=\"300\" y2=\"{y}\" {ink} stroke-width=\".8\"/>");
                    }

                    for (var x = step; x < 300; x += step)
                    {
                        s.Append(CultureInfo.InvariantCulture, $"<line x1=\"{x}\" y1=\"0\" x2=\"{x}\" y2=\"400\" {ink} stroke-width=\".8\"/>");
                    }

                    break;
                case "dots":
                    for (var y = step; y < 400; y += step)
                    {
                        for (var x = step; x < 300; x += step)
                        {
                            s.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{x}\" cy=\"{y}\" r=\"1.5\" fill=\"#fff\" fill-opacity=\".22\"/>");
                        }
                    }

                    break;
            }

            var emoji = Clean(cover?.Emoji, 2);
            if (emoji.Length > 0)
            {
                s.Append(CultureInfo.InvariantCulture, $"<text x=\"150\" y=\"200\" font-size=\"102\" text-anchor=\"middle\" dominant-baseline=\"central\">{Esc(emoji)}</text>");
            }
        }

        // ---------- the title ----------

        private static void Mode(StringBuilder s, string title, string? requested, string fallbackMode, string ink)
        {
            var mode = requested ?? fallbackMode;
            if (mode != "none")
            {
                s.Append(Title(title, mode, ink));
            }
        }

        private static string Title(string title, string mode, string ink) => mode switch
        {
            "label" => title.Length == 0 ? string.Empty : $"<rect x=\"40\" y=\"250\" width=\"220\" height=\"64\" rx=\"14\" fill=\"#fff\" fill-opacity=\".92\"/>{Text(title, 150, 291, 26, "700", Dark, 196, "middle")}",
            "big" => Text(title, 28, 340, 56, "800", ink, 244, letterSpacing: -2),
            "small" => Text(title, 28, 368, 24, "700", ink, 244),
            _ => string.Empty,
        };

        private static string Text(string title, int x, int y, int size, string weight, string fill, int maxWidth, string anchor = "start", int letterSpacing = 0)
        {
            var spacing = letterSpacing == 0 ? string.Empty : $" letter-spacing=\"{letterSpacing}\"";
            return Fit($"<text x=\"{x}\" y=\"{y}\" font-family=\"{Font}\" font-size=\"\u0001\" font-weight=\"{weight}\"{spacing} text-anchor=\"{anchor}\" fill=\"{fill}\">{Esc(title)}</text>", title, size, maxWidth);
        }

        // A long title gets a smaller size so it stays on the cover (an average letter is about 0.58 of the size wide).
        private static string Fit(string template, string title, int size, int maxWidth)
        {
            var letters = new StringInfo(title).LengthInTextElements;   // letters as she sees them (an emoji is one), as the iPad counts
            var fitted = letters == 0 ? size : Math.Clamp((int)(maxWidth / (0.58 * letters)), 9, size);
            return template.Replace("\u0001", fitted.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        private static string Esc(string text) => WebUtility.HtmlEncode(text);

        // At most `max` characters as she sees them (an emoji with its skin colour is one), and only characters XML allows (the others would make the whole picture unreadable).
        private static string Clean(string? text, int max)
        {
            var allowed = new StringBuilder();
            foreach (var rune in (text ?? string.Empty).Trim().EnumerateRunes())
            {
                if (rune.Value >= 0x10000 || XmlConvert.IsXmlChar((char)rune.Value))
                {
                    allowed.Append(rune.ToString());
                }
            }

            var clean = new StringBuilder();
            var elements = StringInfo.GetTextElementEnumerator(allowed.ToString());
            for (var count = 0; count < max && elements.MoveNext(); count++)
            {
                clean.Append(elements.GetTextElement());
            }

            return clean.ToString();
        }

        // ---------- colours ----------

        private static double Luminance(string hex)
        {
            var (r, g, b) = Rgb(hex);
            return ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / 255;
        }

        private static (int R, int G, int B) Rgb(string hex) => (int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

        // The template's colours in the cover's colour: only the hue turns, by the distance between the cover's colour and the template's main colour. Every colour keeps its own
        // saturation and lightness; near-grey colours (little difference between the channels: white, paper, dots) stay as they are. With A equal to the main colour the colours are the mockup's own.
        private sealed class Tint(string a, string main)
        {
            private readonly double _shift = Hsl(a).H - Hsl(main).H;

            public string Of(string color)
            {
                var c = Hsl(color);
                return Chroma(color) < 0.12 ? color : Hex((c.H + _shift + 720) % 360, c.S, c.L);
            }
        }

        // How far a colour is from grey (largest minus smallest channel, 0..1); the saturation of HSL is misleading near white.
        private static double Chroma(string hex)
        {
            var (r, g, b) = Rgb(hex);
            return (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;
        }

        private static (double H, double S, double L) Hsl(string hex)
        {
            var (ri, gi, bi) = Rgb(hex);
            double r = ri / 255.0, g = gi / 255.0, b = bi / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var l = (max + min) / 2;
            if (max == min)
            {
                return (0, 0, l);
            }

            var d = max - min;
            var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            var h = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;
            return (h * 60, s, l);
        }

        private static string Hex(double h, double s, double l)
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
            var p = (2 * l) - q;
            return "#" + Channel(p, q, (h / 360) + (1.0 / 3)) + Channel(p, q, h / 360) + Channel(p, q, (h / 360) - (1.0 / 3));
        }

        private static string Channel(double p, double q, double t)
        {
            t = (t + 1) % 1;
            var v = t < 1.0 / 6 ? p + ((q - p) * 6 * t) : t < 0.5 ? q : t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6) : p;
            return ((int)Math.Round(v * 255)).ToString("x2", CultureInfo.InvariantCulture);
        }
    }
}
