using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>Which notebook, how many pages at most (default 20, at most 50) and where to go on (<c>After</c> is the <c>next</c> of the previous answer).</summary>
    public sealed record NotebookExport(Guid Id, int? Pages = null, string? After = null);

    public sealed record ExportedPage(Guid Id, int Number, string? Heading, string Text, bool Cut);

    /// <summary>The text of some pages of a notebook, in page order. <c>Next</c> is the cursor of the following pages, null at the end. A notebook that holds data about children or is locked gives only its stub.</summary>
    public sealed record ToolNotebookText(NotebookStub Notebook, int Total, IReadOnlyList<ExportedPage> Pages, string? Next);

    /// <summary>
    /// Tool <c>export_notebook_text</c>: the recognised text of a notebook, page by page, for summaries and quizzes. One answer holds at most <see cref="PageTexts.ExportChars"/> characters and at most 50 pages (the first page always, cut to
    /// <see cref="PageTexts.MaxChars"/>); <c>next</c> goes on. The same access and the same text as <c>read_page_text</c>.
    /// </summary>
    [Tool]
    internal sealed class ExportNotebookText(LibraryAccess access, Libraries libraries, AiSwitch ai) : Service<NotebookExport, ToolNotebookText>
    {
        public const int Standard = 20, Most = 50;

        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolNotebookText>> Run(Call<NotebookExport> c)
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

            var (owner, _, notebook) = found;
            var children = await access.ChildrenDataAsync(owner, notebook, c.Ct);
            if (children || notebook.Locked)
            {
                return new ToolNotebookText(new NotebookStub(notebook.Id, notebook.Title, children, notebook.Locked), 0, [], null);
            }

            var reader = libraries.Of(owner);
            var pages = await reader.PagesAsync(notebook.Id, c.Ct);
            var start = after is { } last && pages.ToList().FindIndex(page => page.Id == last) is var index and >= 0 ? index + 1 : 0;
            var most = ToolRules.Limit(c.In.Pages, Standard, Most);
            var done = new List<ExportedPage>();
            var used = 0;
            var at = start;
            for (; at < pages.Count; at++)
            {
                var (text, cut) = PageTexts.Compose(pages[at], await reader.ObjectsAsync(pages[at].Id, c.Ct));
                if (!PageTexts.Fits(used, done.Count, text.Length, most))
                {
                    break;
                }

                done.Add(new ExportedPage(pages[at].Id, at + 1, pages[at].Heading, text, cut));
                used += text.Length;
            }

            return new ToolNotebookText(new NotebookStub(notebook.Id, notebook.Title), pages.Count, done, at < pages.Count ? Cursor.Encode(done[^1].Id) : null);
        }
    }
}
