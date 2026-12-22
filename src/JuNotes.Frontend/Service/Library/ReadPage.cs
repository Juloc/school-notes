using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;

namespace JuNotes.Frontend.Service.Library
{
    public sealed record PageOpened(Guid Id, Guid NotebookId, string NotebookTitle, string? OwnerName, int Number, int Total, Guid? Previous, Guid? Next, string? Heading, bool Locked = false, bool IsPdf = false, bool Whiteboard = false);

    /// <summary>One page of the person's own notebook or of one shared with them now, with its place in the notebook and its neighbours. Any other page is a 404. The picture is the file answer.</summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadPage(LibraryAccess access, Libraries libraries) : Service<Guid, PageOpened>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<PageOpened>> Run(Call<Guid> c)
        {
            if (await access.PageAsync(c.UserId, c.In, c.Ct) is not { } found)
            {
                return Error.NotFound();
            }

            var (owner, ownerName, notebook, page) = found;

            if (notebook.Locked)
            {
                return new PageOpened(page.Id, notebook.Id, notebook.Title, null, 0, 0, null, null, null, true);
            }

            var pages = await libraries.Of(owner).PagesAsync(notebook.Id, c.Ct);
            var index = pages.ToList().FindIndex(item => item.Id == page.Id);
            if (index < 0)
            {
                return Error.NotFound();
            }

            return new PageOpened(page.Id, notebook.Id, notebook.Title, ownerName, index + 1, pages.Count, index > 0 ? pages[index - 1].Id : null, index + 1 < pages.Count ? pages[index + 1].Id : null, page.Heading, IsPdf: page.ContentType == "pdf" || page.PaperIsPdf, Whiteboard: notebook.Type == "whiteboard");
        }
    }
}
