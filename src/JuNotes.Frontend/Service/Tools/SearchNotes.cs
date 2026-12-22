using Base.Core;
using Base.Service;
using Base.Web;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Service.Tools
{
    public sealed record NotesQuery(string Term);

    public sealed record FolderStub(Guid Id, string Name);

    public sealed record ToolHits(string Term, IReadOnlyList<FolderStub> Folders, IReadOnlyList<NotebookStub> Notebooks, IReadOnlyList<PageHit> Pages);

    /// <summary>
    /// Tool <c>search_notes</c>: the search of the library for an AI: names of folders and notebooks and the handwriting the iPad read (<see cref="HandwritingSearch"/>), over what the person can read now. A notebook that holds data about children appears
    /// by id and title with the flag, and its pages never appear as hits (they are left out in the statement, before the limit). The term is cleaned like the page's search (<see cref="SearchLibrary.Clean"/>); a person asks at most 120 times a minute.
    /// </summary>
    [Tool(Main = true)]
    internal sealed class SearchNotes(LibraryAccess access, HandwritingSearch handwriting, RateLimit limit, AiSwitch ai) : Service<NotesQuery, ToolHits>
    {
        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolHits>> Run(Call<NotesQuery> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            var term = SearchLibrary.Clean(c.In.Term);
            if (term.Length == 0)
            {
                return new ToolHits(term, [], [], []);
            }

            if (!limit.Allow("tool-search", c.UserId.ToString(), 120, out var wait))
            {
                return Error.TooMany(wait);
            }

            bool Has(string text) => text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
            var folders = (await access.Own(c.UserId).SubjectsAsync(c.Ct)).Where(item => Has(item.Name)).Take(SearchLibrary.MaxHits).Select(item => new FolderStub(item.Id, item.Name)).ToList();
            var visible = await access.VisibleAsync(c.UserId, c.Ct);
            var notebooks = visible.Where(item => !item.Notebook.Locked && Has(item.Notebook.Title)).Take(SearchLibrary.MaxHits).Select(item => new NotebookStub(item.Notebook.Id, item.Notebook.Title, item.ChildrenData)).ToList();
            var hidden = visible.Where(item => item.ChildrenData).Select(item => item.Notebook.Id).ToList();
            return new ToolHits(term, folders, notebooks, await handwriting.SearchAsync(c.UserId, term, hidden, c.Ct));
        }
    }
}
