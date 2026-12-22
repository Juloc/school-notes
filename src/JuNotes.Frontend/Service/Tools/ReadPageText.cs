using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>The text of one page. For a notebook that holds data about children or is locked <c>Text</c> is empty and the stub says why. <c>Cut</c> is true when the text was longer than <see cref="PageTexts.MaxChars"/>.</summary>
    public sealed record ToolPageText(Guid Id, NotebookStub Notebook, int Number, int Total, string? Heading, string Text, bool Cut);

    /// <summary>
    /// Tool <c>read_page_text</c>: the recognised text of one page of the person's own notebook or of one shared with them now (any other page is a 404, <see cref="LibraryAccess.PageAsync"/>): the printed text of a PDF page, the text boxes in reading order and the
    /// handwriting the iPad read (<see cref="PageTexts"/>).
    /// </summary>
    [Tool(Main = true)]
    internal sealed class ReadPageText(LibraryAccess access, Libraries libraries, AiSwitch ai) : Service<Guid, ToolPageText>
    {
        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolPageText>> Run(Call<Guid> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            if (await access.PageAsync(c.UserId, c.In, c.Ct) is not { } found)
            {
                return Error.NotFound();
            }

            var (owner, _, notebook, page) = found;
            var children = await access.ChildrenDataAsync(owner, notebook, c.Ct);
            if (children || notebook.Locked)
            {
                return new ToolPageText(page.Id, new NotebookStub(notebook.Id, notebook.Title, children, notebook.Locked), 0, 0, null, string.Empty, false);
            }

            var reader = libraries.Of(owner);
            var pages = await reader.PagesAsync(notebook.Id, c.Ct);
            var index = pages.ToList().FindIndex(item => item.Id == page.Id);
            if (index < 0)
            {
                return Error.NotFound();
            }

            var (text, cut) = PageTexts.Compose(page, await reader.ObjectsAsync(page.Id, c.Ct));
            return new ToolPageText(page.Id, new NotebookStub(notebook.Id, notebook.Title), index + 1, pages.Count, page.Heading, text, cut);
        }
    }
}
