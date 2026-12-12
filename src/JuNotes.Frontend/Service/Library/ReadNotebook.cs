using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;

namespace JuNotes.Frontend.Service.Library
{
    public sealed record NotebookQuery(Guid Id, Guid? After);

    public sealed record PageTile(Guid Id, int Number, string? Heading);

    public sealed record NotebookView(NotebookCard Card, Guid? SubjectId, string? SubjectName, int Total, IReadOnlyList<PageTile> Pages, Guid? NextAfter);

    /// <summary>A notebook with its pages, 24 at a time (LIST-01: a cursor, the id of the last page shown). The person's own notebook or one shared with them now; any other is a 404.</summary>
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
            var start = 0;
            if (c.In.After is { } after)
            {
                var index = pages.ToList().FindIndex(page => page.Id == after);
                start = index < 0 ? 0 : index + 1;
            }

            var shown = pages.Skip(start).Take(PageSize).Select((page, index) => new PageTile(page.Id, start + index + 1, page.Heading)).ToList();
            var next = start + PageSize < pages.Count ? shown[^1].Id : (Guid?)null;
            string? subjectName = null;
            if (ownerName is null && notebook.SubjectId is { } subject)
            {
                subjectName = (await access.Own(c.UserId).SubjectsAsync(c.Ct)).FirstOrDefault(item => item.Id == subject)?.Name;
            }

            var seen = await access.ActivityAsync(owner, notebook.Id, c.Ct);
            var card = new NotebookCard(notebook.Id, ownerName is null ? notebook.SubjectId : null, notebook.Title, notebook.Cover, "#8e8e93", pages.Count, seen?.Changed ?? notebook.CreatedAt, ownerName);
            return new NotebookView(card, subjectName is null ? null : notebook.SubjectId, subjectName, pages.Count, shown, next);
        }
    }
}
