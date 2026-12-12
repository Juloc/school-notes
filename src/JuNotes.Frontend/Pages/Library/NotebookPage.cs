using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>A notebook with its pages as tiles (the picture of each page is the file answer), 24 at a time with a cursor (<c>?after=</c>, the id of the last page shown). Own or shared now; any other is a 404.</summary>
    [Page("/notebooks/{id:guid}", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class NotebookPage(ReadNotebook read) : Page
    {
        private NotebookView? _view;
        private Guid _id;

        public override async ValueTask Load(PageContext c)
        {
            _id = c.RouteGuid("id") ?? Guid.Empty;
            var result = await c.Run(read, new NotebookQuery(_id, c.QueryGuid("after")));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _view = result.Value;
        }

        public override void Define(PageBody page)
        {
            if (_view is not { } view)
            {
                return;
            }

            page.TitleOf(view.Card.Title).Back(view.SubjectId is { } subject ? "/subjects/" + subject.ToString("D") : "/");
            if (view.Card.Locked)
            {
                page.Add(new El(Tag.Div, new EmptyState(Ic.Lock, "lib.locked.title", "lib.locked.text")).Class("locked-note"));
                return;
            }

            if (view.Total == 0)
            {
                page.Add(new EmptyState(Ic.Book, "lib.no_pages.title", "lib.no_pages.text"));
                return;
            }

            var meta = new List<IComponent> { new Counted("lib.pages", view.Total) };
            if (view.Card.Owner is { } owner)
            {
                meta.Add(new Say("lib.shared_by", ("name", owner)));
            }

            if (view.SubjectName is { } name)
            {
                meta.Add(new El(Tag.Span, new Text(" · " + name)));
            }

            page.Add(new El(Tag.P, [.. meta]).Class("muted"));
            page.Add(new El(Tag.Div, new FileGrid("lib.pages_found", [.. view.Pages.Select(Tile)])).Class("pg-grid"));
            page.Add(new Pager(view.NextAfter is { } after ? "/notebooks/" + _id.ToString("D") + "?after=" + after.ToString("D") : null));
        }

        private static FileTile Tile(PageTile tile) => new(string.Empty) { Thumb = "/files/pages/" + tile.Id.ToString("D"), Href = "/pages/" + tile.Id.ToString("D"), MetaPart = new Say("lib.page_n", ("n", tile.Number.ToString(System.Globalization.CultureInfo.InvariantCulture))) };
    }
}
