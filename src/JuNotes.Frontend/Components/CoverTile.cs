using System.Globalization;
using System.Security;
using System.Text;

using Base.Ui;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend
{
    /// <summary>
    /// THE one place where a notebook's cover is drawn for the library (the shelf, a subject, search). <see cref="Svg"/> is the one function that makes the picture; the file answer
    /// <c>/files/notebooks/{id}/face</c> sends it, and <see cref="CoverTile.Of"/> points the tile of the shelf at that address. The twelve cover templates (the mockup
    /// docs/mockup/umschlaege.html) replace the body of <see cref="Svg"/>; nothing else changes. A picture the person chose as the cover is sent as it is, before this is asked.
    /// </summary>
    internal static class CoverFace
    {
        private const string Fallback = "#8e8e93";

        /// <summary>The cover as a picture of 300 by 400 (3:4): her colours (one, or two as a gradient), a darker spine at the left, her emoji, and the title on a label. Only checked colours and escaped text go in.</summary>
        public static string Svg(NotebookInfo notebook)
        {
            var cover = notebook.Cover;
            var emojiText = cover?.Emoji is { } rawEmoji ? Clean(rawEmoji) : string.Empty;
            var a = Colour(cover?.ColorA, Fallback);
            var b = Colour(cover?.ColorB, a);
            var solid = cover?.Style == "color" || a == b;
            var label = Label(notebook.Title);
            var size = label.Length switch { <= 6 => 34, <= 9 => 28, _ => 23 };
            var svg = new StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 300 400\">");
            svg.Append(CultureInfo.InvariantCulture, $"<defs><linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"{a}\"/><stop offset=\"1\" stop-color=\"{b}\"/></linearGradient></defs>");
            svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"300\" height=\"400\" fill=\"{(solid ? a : "url(#g)")}\"/>");
            svg.Append("<rect width=\"26\" height=\"400\" fill=\"#000\" fill-opacity=\".18\"/>");
            if (emojiText.Length > 0 && new StringInfo(emojiText).LengthInTextElements <= 3)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<text x=\"163\" y=\"130\" text-anchor=\"middle\" font-size=\"60\">{SecurityElement.Escape(emojiText)}</text>");
            }

            svg.Append("<rect x=\"58\" y=\"160\" width=\"210\" height=\"68\" rx=\"12\" fill=\"#fff\" fill-opacity=\".92\"/>");
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"163\" y=\"{(size >= 28 ? 205 : 203)}\" text-anchor=\"middle\" font-family=\"sans-serif\" font-weight=\"700\" font-size=\"{size}\" fill=\"#1d1d1f\">{SecurityElement.Escape(label)}</text>");
            return svg.Append("</svg>").ToString();
        }

        // The short word on the label: the title up to a dash ("Mathe - Bruchrechnung" gives "Mathe"), at most 12 letters.
        internal static string Label(string rawTitle)
        {
            var title = Clean(rawTitle);
            var cut = title.IndexOfAny(['–', '—', '-']);
            var word = (cut > 0 ? title[..cut] : title).Trim();
            if (word.Length == 0)
            {
                word = title.Trim();
            }

            // cut by what a person sees as one letter (a text element), never inside a surrogate pair
            var info = new StringInfo(word);
            return info.LengthInTextElements > 12 ? info.SubstringByTextElements(0, 11) + "…" : word;
        }

        /// <summary>Text from the data for an SVG: characters XML does not allow (control characters, lone surrogates, U+FFFE, U+FFFF) are dropped, so the picture is always well-formed.</summary>
        internal static string Clean(string text)
        {
            var clean = new StringBuilder(text.Length);
            foreach (var rune in text.EnumerateRunes())
            {
                var v = rune.Value;
                if (v == Rune.ReplacementChar.Value)
                {
                    continue;
                }

                if (v is 0x9 or 0xA or 0xD || (v >= 0x20 && v <= 0xD7FF) || (v >= 0xE000 && v <= 0xFFFD) || v >= 0x10000)
                {
                    clean.Append(rune.ToString());
                }
            }

            return clean.ToString();
        }

        private static string Colour(string? color, string fallback) => color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit) ? color : fallback;
    }

    /// <summary>The second line of a notebook tile: the number of pages and when it was last changed.</summary>
    internal sealed class NotebookMeta(NotebookCard card) : IComponent
    {
        public void Write(ref Html h)
        {
            if (card.Locked)
            {
                h.T("lib.locked_short");
                return;
            }

            h.Plural("lib.pages", card.Pages);
            if (card.Owner is { } owner)
            {
                h.Text(" · "); h.Text(owner);
            }
            else if (card.Changed is { } changed)
            {
                h.Text(" · "); h.On(changed);
            }
        }
    }

    /// <summary>The tile of a notebook (a portrait cover, 3:4, by the rule <c>.nb-grid .ft-pic</c> of app.css) and of a subject (a folder tile with its count).</summary>
    internal static class CoverTile
    {
        public static string Thumb(Guid notebook) => "/files/notebooks/" + notebook.ToString("D") + "/face";

        // A locked notebook (the Face ID lock of the iPad) shows its title and a lock, no picture of its cover.
        public static FileTile Of(NotebookCard card) => new(card.Title) { Thumb = card.Locked ? null : Thumb(card.Id), Ending = card.Locked ? "🔒" : null, Href = "/notebooks/" + card.Id.ToString("D"), MetaPart = new NotebookMeta(card) };
    }

    /// <summary>The tile of a subject (a folder): its name and the number of notebooks in it.</summary>
    internal sealed class SubjectMeta(int notebooks) : IComponent
    {
        public void Write(ref Html h) => h.Plural("lib.notebooks_n", notebooks);
    }

    internal static class SubjectTile
    {
        public static FileTile Of(SubjectCard card) => new(card.Name) { Folder = true, Href = "/subjects/" + card.Id.ToString("D"), MetaPart = new SubjectMeta(card.Notebooks) };
    }

    /// <summary>The shelf: notebook tiles in a grid with portrait covers. The class <c>nb-grid</c> is what makes the pictures 3:4.</summary>
    internal sealed class Shelf(string labelKey, IEnumerable<FileTile> tiles) : IComponent
    {
        public void Write(ref Html h) => new El(Tag.Div, new FileGrid(labelKey, [.. tiles])).Class("nb-grid").Write(ref h);
    }

    /// <summary>The search of the library: a field and a button, a plain form that asks (GET /search?q=), so it works without script (PAGE-01).</summary>
    internal sealed class LibrarySearch(string value = "") : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Form); h.Class("list-bar"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, "/search"); h.Set(Attr.Role, "search"); h.AttrT(Attr.AriaLabel, "lib.search");
            h.Open(Tag.Div); h.Class("list-bar-row"u8);
            h.Open(Tag.Div); h.Class("search"u8); h.Class("list-bar-search"u8);
            Icon.Write(ref h, Ic.Search);
            h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, value); h.Set(Attr.Maxlength, "100");
            h.AttrT(Attr.Placeholder, "lib.search"); h.AttrT(Attr.AriaLabel, "lib.search"); h.Set(Attr.Autocomplete, "off");
            h.Close(Tag.Div);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Set(Attr.Type, "submit"); h.T("lib.search_button"); h.Close(Tag.Button);
            h.Close(Tag.Div);
            h.Close(Tag.Form);
        }
    }

    /// <summary>The picture of a page (the file answer, an SVG that loads nothing), as an image with a text for a screen reader.</summary>
    internal sealed class PageImage(Guid page, string altKey, bool large) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Img); h.Class(large ? "page-img"u8 : "page-img-s"u8);
            h.SetUrl(Attr.Src, "/files/pages/", page, ""); h.AttrT(Attr.Alt, altKey);
            h.Close(Tag.Img);
        }
    }
}
