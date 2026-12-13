using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>The notebooks without a subject, as tiles, 24 at a time with a cursor (<c>?after=</c>, the id of the last one shown; LIST-01). Only the person's own (ReadShelf).</summary>
    [Page("/loose", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class LoosePage(ReadShelf read) : ShelfPage(read, ShelfKind.Loose, "/loose", "lib.loose");

    /// <summary>The notebooks shared with the person now, as tiles, 24 at a time with a cursor. A share that is revoked is gone at the next request (ReadShelf).</summary>
    [Page("/shared", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class SharedPage(ReadShelf read) : ShelfPage(read, ShelfKind.Shared, "/shared", "lib.shared");

    internal abstract class ShelfPage(ReadShelf read, ShelfKind which, string route, string titleKey) : Page
    {
        private NotebookSlice _slice = new([], 0, null);

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new ShelfQuery(which, c.QueryGuid("after")));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _slice = result.Value;
        }

        public override void Define(PageBody page)
        {
            page.Title(titleKey).Back("/");
            if (_slice.Total == 0)
            {
                page.Add(new EmptyState(Ic.Book, "lib.empty.title", "lib.empty.text"));
                return;
            }

            page.Add(new El(Tag.P, new Counted("lib.notebooks_n", _slice.Total)).Class("muted"));
            page.Add(new Shelf(titleKey, _slice.Notebooks.Select(CoverTile.Of)));
            page.Add(new Pager(_slice.NextAfter is { } after ? route + "?after=" + after.ToString("D") : null));
        }
    }
}
