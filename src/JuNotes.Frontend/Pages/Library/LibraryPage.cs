using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>
    /// The library start page (the owner-approved mockup docs/mockup/bibliothek-*): the search, the line of the last sync with the button to the devices page, the notebooks edited last, the subjects
    /// as folder tiles with their count, the loose notebooks and the ones shared with the person. Only their own rows and live shares (ReadLibrary). Read only; works without script (PAGE-01).
    /// </summary>
    // Budget: one service call; it is an Execute service (it goes through the app's old readers, which open their own connection), so PERF-02 asks the page to say so.
    [Page("/", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]
    internal sealed class LibraryPage(ReadLibrary read) : Page
    {
        private LibraryStart _start = new([], [], [], 0, [], 0, null, 0);

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new Base.Service.None());
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _start = result.Value;
        }

        public override void Define(PageBody page)
        {
            page.Title("nav.library");
            page.Add(new LibrarySearch());
            page.Add(new Card(null, new RowList(new ListRow(new Lead(Ic.Refresh), SyncTitle(), SyncSub(), new El(Tag.A, new T("lib.devices")).Class("btn").Set(Attr.Href, "/devices")))) { Flush = true });
            if (_start.Recent.Count == 0 && _start.Subjects.Count == 0 && _start.Shared.Count == 0)
            {
                page.Add(new EmptyState(Ic.Book, "lib.empty.title", "lib.empty.text", "/devices", "lib.empty_action", Ic.Phone));
                return;
            }

            if (_start.Recent.Count > 0)
            {
                page.Add(Heading("lib.recent"));
                page.Add(new Shelf("lib.recent", _start.Recent.Select(CoverTile.Of)));
            }

            if (_start.Subjects.Count > 0)
            {
                page.Add(Heading("lib.subjects"));
                page.Add(new FileGrid("lib.subjects", [.. _start.Subjects.Select(SubjectTile.Of)]));
            }

            if (_start.Loose.Count > 0)
            {
                page.Add(Heading("lib.loose"));
                page.Add(new Shelf("lib.loose", _start.Loose.Select(CoverTile.Of)));
                ShowAll(page, "/loose", _start.LooseTotal);
            }

            if (_start.Shared.Count > 0)
            {
                page.Add(Heading("lib.shared"));
                page.Add(new Shelf("lib.shared", _start.Shared.Select(CoverTile.Of)));
                ShowAll(page, "/shared", _start.SharedTotal);
            }
        }

        // the first 24 are on this page; the rest is one link away (LIST-01), so the page does not grow with the number of notebooks
        private static void ShowAll(PageBody page, string href, int total)
        {
            if (total > ReadNotebook.PageSize)
            {
                page.Add(new El(Tag.P, new El(Tag.A, new Say("lib.show_all", ("n", total.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Class("btn").Class("ghost").Set(Attr.Href, href)));
            }
        }

        internal static IComponent Heading(string key) => new El(Tag.H2, new T(key)).Class("lib-h");

        private IComponent SyncTitle() => _start.LastSynced is { } at ? new SayAt("lib.synced", "when", at) : new T("lib.not_synced");

        private Counted SyncSub() => new Counted("lib.devices_n", _start.Devices);
    }

    /// <summary>A text with a count in it (<c>key.one</c> and <c>key.other</c>, I18N-01), written by the page's writer.</summary>
    internal sealed class Counted(string key, int n) : IComponent
    {
        public void Write(ref Html h) => h.Plural(key, n);
    }
}
