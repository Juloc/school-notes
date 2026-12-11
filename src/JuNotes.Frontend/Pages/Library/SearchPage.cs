using Base.Service;
using Base.Ui;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>The search (<c>?q=</c>): names of subjects and notebooks and the handwriting the iPad read, as rows. A plain GET form, no script (PAGE-01). Own notes and notebooks shared now (SearchLibrary).</summary>
    [Page("/search", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class SearchPage(SearchLibrary search) : Page
    {
        private LibraryHits _results = new(string.Empty, [], [], []);
        private string _term = string.Empty;

        public override async ValueTask Load(PageContext c)
        {
            _term = (c.Query("q") ?? string.Empty).Trim();
            if (_term.Length == 0)
            {
                return;
            }

            var result = await c.Run(search, _term);
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _results = result.Value;
        }

        public override void Define(PageBody page)
        {
            page.Title("nav.search");
            page.Add(new LibrarySearch(_results.Term.Length > 0 ? _results.Term : _term));
            if (_term.Length == 0)
            {
                page.Add(new El(Tag.P, new T("lib.search_note")).Class("muted"));
                return;
            }

            var r = _results;
            if (r.Subjects.Count + r.Notebooks.Count + r.Pages.Count == 0)
            {
                page.Add(new EmptyState(Ic.Search, "lib.no_hits.title", "lib.no_hits.text"));
                return;
            }

            if (r.Subjects.Count > 0)
            {
                page.Add(LibraryPage.Heading("lib.folders"));
                page.Add(new Card(null, new RowList(r.Subjects.Select(s => new ListRow(new Lead(Ic.Folder, "f"), new Text(s.Name), new Counted("lib.notebooks_n", s.Notebooks)) { Href = "/subjects/" + s.Id.ToString("D") }))) { Flush = true });
            }

            if (r.Notebooks.Count > 0)
            {
                page.Add(LibraryPage.Heading("lib.notebooks"));
                page.Add(new Card(null, new RowList(r.Notebooks.Select(n => new ListRow(new Lead(Ic.Book), new Text(n.Title), new Counted("lib.pages", n.Pages)) { Href = "/notebooks/" + n.Id.ToString("D") }))) { Flush = true });
            }

            if (r.Pages.Count > 0)
            {
                page.Add(LibraryPage.Heading("lib.pages_found"));
                page.Add(new Card(null, new RowList(r.Pages.Select(hit => new ListRow(new Lead(Ic.Edit), new Text(hit.NotebookTitle), new Hit(hit)) { Href = "/pages/" + hit.PageId.ToString("D") }))) { Flush = true });
            }
        }
    }

    /// <summary>The words around a find, the find itself marked (a bold element with the class <c>hit</c>); all of it encoded text (SEC-05).</summary>
    internal sealed class Hit(PageHit hit) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Text(hit.Before);
            if (hit.Match.Length > 0)
            {
                h.Open(Tag.B); h.Class("hit"u8); h.Text(hit.Match); h.Close(Tag.B);
            }

            h.Text(hit.After);
        }
    }
}
