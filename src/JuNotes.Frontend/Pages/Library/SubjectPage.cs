using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>One subject (a folder) of the person: its folders and its notebooks as tiles. Somebody else's subject is a 404 (ReadSubject).</summary>
    [Page("/subjects/{id:guid}", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class SubjectPage(ReadSubject read) : Page
    {
        private SubjectView? _subject;
        private Guid _id;

        public override async ValueTask Load(PageContext c)
        {
            _id = c.RouteGuid("id") ?? Guid.Empty;
            var result = await c.Run(read, new SubjectQuery(_id, c.QueryGuid("after")));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _subject = result.Value;
        }

        public override void Define(PageBody page)
        {
            if (_subject is not { } subject)
            {
                return;
            }

            page.TitleOf(subject.Name).Back(subject.ParentId is { } parent ? "/subjects/" + parent.ToString("D") : "/");
            page.Add(new LibrarySearch());
            if (subject.Folders.Count == 0 && subject.Notebooks.Count == 0)
            {
                page.Add(new EmptyState(Ic.Folder, "lib.folder_empty.title", "lib.folder_empty.text"));
                return;
            }

            if (subject.Folders.Count > 0)
            {
                page.Add(new FileGrid("lib.folders", [.. subject.Folders.Select(SubjectTile.Of)]));
            }

            if (subject.Notebooks.Count > 0)
            {
                page.Add(new Shelf("lib.notebooks", subject.Notebooks.Select(CoverTile.Of)));
                page.Add(new Pager(subject.NextAfter is { } after ? "/subjects/" + _id.ToString("D") + "?after=" + after.ToString("D") : null));
            }
        }
    }
}
