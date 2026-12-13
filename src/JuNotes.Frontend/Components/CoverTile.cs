using Base.Ui;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend
{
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
