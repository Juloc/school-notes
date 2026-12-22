using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>
    /// The address of one page. It leads to the notebook at that page (NotebookPage). A whiteboard and a locked notebook keep this page: the picture large with the previous and the next page, or the word that it is locked.
    /// Own or of a notebook shared now; any other is a 404 (ReadPage).
    /// </summary>
    [Page("/pages/{id:guid}", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class PagePage(ReadPage read) : Page
    {
        private PageOpened? _page;

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _page = result.Value;
            if (_page is { Locked: false, Whiteboard: false } found)
            {
                c.Redirect(NotebookLinks.View(found.NotebookId, found.Number, found.Total));
            }
        }

        public override void Define(PageBody page)
        {
            if (_page is not { } opened)
            {
                return;
            }

            page.TitleOf(opened.NotebookTitle).Back("/notebooks/" + opened.NotebookId.ToString("D"));
            if (opened.Locked)
            {
                page.Add(new El(Tag.Div, new EmptyState(Ic.Lock, "lib.locked.title", "lib.locked.text")).Class("locked-note"));
                return;
            }

            page.Add(new El(Tag.P, new Say("lib.page_of", ("n", opened.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("total", opened.Total.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Class("muted"));
            page.Add(Nav(opened));
            page.Add(new PageImage(opened.Id, "lib.page_alt"));
            if (opened.IsPdf)
            {
                // the picture holds the strokes only: a PDF cannot be drawn into it (PagePicture)
                page.Add(new El(Tag.P, new T("lib.page_pdf")).Class("muted"));
            }

            page.Add(Nav(opened));
        }

        private static El Nav(PageOpened opened)
        {
            var bar = new El(Tag.Div).Class("cluster").Class("between");
            bar.Add(opened.Previous is { } previous
                ? new El(Tag.A, new Icon(Ic.Left), new T("lib.prev")).Class("btn").Set(Attr.Href, "/pages/" + previous.ToString("D")).Set(Attr.Rel, "prev")
                : new El(Tag.Span));
            bar.Add(opened.Next is { } next
                ? new El(Tag.A, new T("lib.next"), new Icon(Ic.Right)).Class("btn").Set(Attr.Href, "/pages/" + next.ToString("D")).Set(Attr.Rel, "next")
                : new El(Tag.Span));
            return bar;
        }
    }
}
