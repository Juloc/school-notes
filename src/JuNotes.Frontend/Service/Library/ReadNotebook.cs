using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;

namespace JuNotes.Frontend.Service.Library
{
    /// <summary><c>After</c> is the cursor of a whiteboard's tiles; <c>Page</c> is the page asked for (<c>?page=</c>), null for the one changed last.</summary>
    public sealed record NotebookQuery(Guid Id, Guid? After, int? Page = null);

    public sealed record PageTile(Guid Id, int Number, string? Heading);

    /// <summary>A page the document view shows: its picture's size in the page's own units, and whether it lies on a PDF (which the picture cannot hold).</summary>
    public sealed record ReadingPage(Guid Id, int Number, int Width, int Height, bool IsPdf);

    /// <summary>A line of the outline: a bookmark (<c>Level</c> 1, its title null when neither a name nor a heading was given) or the heading of a page (<c>Level</c> 2).</summary>
    public sealed record OutlineLine(string? Title, int Number, int Level);

    /// <summary>What the reading view shows: the page it is opened at, the pages of the window around it (<see cref="NotebookWindow"/>) and the outline of the whole notebook.</summary>
    public sealed record Reading(int Current, IReadOnlyList<ReadingPage> Window, IReadOnlyList<OutlineLine> Outline);

    public sealed record NotebookView(NotebookCard Card, Guid? SubjectId, string? SubjectName, int Total, IReadOnlyList<PageTile> Pages, Guid? NextAfter, Reading? Reading = null);

    /// <summary>The document view holds at most <c>DocView.MaxPages</c> pages: a longer notebook shows that many around the current page.</summary>
    internal static class NotebookWindow
    {
        public const int Size = Base.Ui.DocView.MaxPages;

        /// <summary>The number of the first page of the window of <paramref name="current"/> in a notebook of <paramref name="total"/> pages (1 to total).</summary>
        public static int Start(int current, int total) => total <= Size ? 1 : Math.Clamp(current - (Size / 2), 1, total - Size + 1);
    }

    /// <summary>
    /// A notebook. A whiteboard gives its pages as tiles, 24 at a time (LIST-01: a cursor, the id of the last page shown); any other notebook gives the reading view (<see cref="Reading"/>).
    /// The person's own notebook or one shared with them now; any other is a 404; a locked one gives its title only.
    /// </summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadNotebook(LibraryAccess access, Libraries libraries) : Service<NotebookQuery, NotebookView>
    {
        public const int PageSize = 24;

        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<NotebookView>> Run(Call<NotebookQuery> c)
        {
            if (await access.NotebookAsync(c.UserId, c.In.Id, c.Ct) is not { } found)
            {
                return Error.NotFound();
            }

            var (owner, ownerName, notebook) = found;

            // locked on the iPad: the owner gets the title and the word that it is locked, nothing of the inside
            if (notebook.Locked)
            {
                return new NotebookView(new NotebookCard(notebook.Id, notebook.SubjectId, notebook.Title, null, "#8e8e93", 0, null, null, true), notebook.SubjectId, null, 0, [], null);
            }

            var pages = await libraries.Of(owner).PagesAsync(notebook.Id, c.Ct);
            string? subjectName = null;
            if (ownerName is null && notebook.SubjectId is { } subject)
            {
                subjectName = (await access.Own(c.UserId).SubjectsAsync(c.Ct)).FirstOrDefault(item => item.Id == subject)?.Name;
            }

            var seen = await access.ActivityAsync(owner, notebook.Id, c.Ct);
            var changed = seen?.Changed ?? notebook.CreatedAt;
            IReadOnlyList<PageTile> tiles = [];
            Guid? next = null;
            Reading? reading = null;
            if (notebook.Type == "whiteboard")
            {
                var start = 0;
                if (c.In.After is { } after)
                {
                    var index = pages.ToList().FindIndex(page => page.Id == after);
                    start = index < 0 ? 0 : index + 1;
                }

                tiles = pages.Skip(start).Take(PageSize).Select((page, index) => new PageTile(page.Id, start + index + 1, page.Heading)).ToList();
                next = start + PageSize < pages.Count ? tiles[^1].Id : null;
            }
            else if (pages.Count > 0)
            {
                // a stroke changes no row of its page or notebook, so the time of the head is the later of the two
                var last = await access.LastPageAsync(owner, notebook.Id, c.Ct);
                if (last is { } at && !(changed >= at.At))
                {
                    changed = at.At;
                }

                reading = Read(notebook, pages, c.In.Page, last?.Page);
            }

            var card = new NotebookCard(notebook.Id, ownerName is null ? notebook.SubjectId : null, notebook.Title, notebook.Cover, "#8e8e93", pages.Count, changed, ownerName);
            return new NotebookView(card, subjectName is null ? null : notebook.SubjectId, subjectName, pages.Count, tiles, next, reading);
        }

        private static Reading Read(NotebookInfo notebook, IReadOnlyList<PageInfo> pages, int? asked, Guid? last)
        {
            // a page that is not there (?page=999, ?page=0) is the nearest one that is
            var current = asked is { } number ? Math.Clamp(number, 1, pages.Count) : Math.Max(1, pages.ToList().FindIndex(page => page.Id == last) + 1);
            var start = NotebookWindow.Start(current, pages.Count);
            var window = pages.Skip(start - 1).Take(NotebookWindow.Size).Select((page, index) =>
            {
                var (width, height) = PageRenderer.SizeOf(notebook.Type, page.PageSize ?? notebook.PageSize, page.Landscape ?? notebook.Landscape);
                return new ReadingPage(page.Id, start + index, (int)width, (int)height, page.ContentType == "pdf" || page.PaperIsPdf);
            }).ToList();

            // as on the iPad a bookmark is named after what she called it, else the heading of the page; a heading alone is a line under it
            var outline = new List<OutlineLine>();
            for (var i = 0; i < pages.Count; i++)
            {
                var name = string.IsNullOrWhiteSpace(pages[i].BookmarkTitle) ? null : pages[i].BookmarkTitle!.Trim();
                var heading = string.IsNullOrWhiteSpace(pages[i].Heading) ? null : pages[i].Heading!.Trim();
                if (pages[i].Bookmarked)
                {
                    outline.Add(new OutlineLine(name ?? heading, i + 1, 1));
                }
                else if (heading is not null)
                {
                    outline.Add(new OutlineLine(heading, i + 1, 2));
                }
            }

            return new Reading(current, window, outline);
        }
    }
}
