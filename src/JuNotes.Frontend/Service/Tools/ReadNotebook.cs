using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>Which notebook, and which pages of its list: <c>After</c> is the <c>next</c> of the previous page of pages.</summary>
    public sealed record NotebookRead(Guid Id, int? Limit = null, string? After = null);

    public sealed record PageRef(Guid Id, int Number, string? Heading);

    /// <summary>The outline is the bookmarked pages. A notebook that holds data about children or is locked is only its <c>Stub</c>: no subject, tags, outline or pages.</summary>
    public sealed record ToolNotebookView(NotebookStub Stub, string? Subject, IReadOnlyList<string>? Tags, bool? Favourite, string? SharedBy, int Pages, IReadOnlyList<PageRef>? Outline, IReadOnlyList<PageRef>? PageList, string? Next);

    /// <summary>
    /// Tool <c>read_notebook</c>: one notebook of the person's, or one shared with them now (any other is a 404, <see cref="LibraryAccess.NotebookAsync"/>): title, subject, tags, the outline (bookmarks) and the list of its pages with numbers, 100 pages at a time.
    /// Not the text: that is <c>read_page_text</c>. It sits beside the page's <c>ReadNotebook</c> in the library (which has the tiles for people) and uses the same access.
    /// </summary>
    [Tool(Main = true)]
    internal sealed class ReadNotebook(LibraryAccess access, JuNotes.Backend.Library.Libraries libraries, AiSwitch ai) : Service<NotebookRead, ToolNotebookView>
    {
        public const int Standard = 50, Most = 100;

        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolNotebookView>> Run(Call<NotebookRead> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            if (ToolRules.ReadCursor(c.In.After, out var after) is { } bad)
            {
                return bad;
            }

            if (await access.NotebookAsync(c.UserId, c.In.Id, c.Ct) is not { } found)
            {
                return Error.NotFound();
            }

            var (owner, ownerName, notebook) = found;
            var children = await access.ChildrenDataAsync(owner, notebook, c.Ct);
            if (children || notebook.Locked)
            {
                return new ToolNotebookView(new NotebookStub(notebook.Id, notebook.Title, children, notebook.Locked), null, null, null, null, 0, null, null, null);
            }

            var pages = await libraries.Of(owner).PagesAsync(notebook.Id, c.Ct);
            var start = after is { } last && pages.ToList().FindIndex(page => page.Id == last) is var index and >= 0 ? index + 1 : 0;
            var size = ToolRules.Limit(c.In.Limit, Standard, Most);
            var shown = pages.Skip(start).Take(size).Select((page, at) => new PageRef(page.Id, start + at + 1, page.Heading)).ToList();
            var outline = pages.Select((page, at) => (page, at)).Where(item => item.page.Bookmarked).Select(item => new PageRef(item.page.Id, item.at + 1, item.page.BookmarkTitle ?? item.page.Heading)).ToList();
            string? subject = null;
            if (ownerName is null && notebook.SubjectId is { } folder)
            {
                subject = (await access.Own(c.UserId).SubjectsAsync(c.Ct)).FirstOrDefault(item => item.Id == folder)?.Name;
            }

            return new ToolNotebookView(new NotebookStub(notebook.Id, notebook.Title), subject, notebook.Tags, notebook.Favorite, ownerName, pages.Count, outline, shown, start + size < pages.Count ? Cursor.Encode(shown[^1].Id) : null);
        }
    }
}
