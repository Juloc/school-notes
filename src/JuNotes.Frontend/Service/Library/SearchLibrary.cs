using Base.Core;
using Base.Service;
using Base.Web;
using JuNotes.Backend.Library;

namespace JuNotes.Frontend.Service.Library
{
    public sealed record LibraryHits(string Term, IReadOnlyList<SubjectCard> Subjects, IReadOnlyList<NotebookCard> Notebooks, IReadOnlyList<PageHit> Pages);

    /// <summary>
    /// The search of the library: names of subjects and notebooks, and the handwriting the iPad read (<see cref="HandwritingSearch"/>: own pages and pages of notebooks shared now; never the trash,
    /// never a locked notebook). A person asks at most 120 times a minute. Nothing of anybody else: the readers are the person's, the handwriting search names the person in every statement.
    /// </summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class SearchLibrary(LibraryAccess access, HandwritingSearch handwriting, RateLimit limit) : Service<string, LibraryHits>
    {
        public const int MaxHits = 30;

        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        /// <summary>The term as it is searched: trimmed, and a term longer than the limit is cut to it (the page shows the cut term in its box).</summary>
        public static string Clean(string? text)
        {
            var term = (text ?? string.Empty).Trim();
            if (term.Length > HandwritingSearch.MaxTerm)
            {
                term = term[..HandwritingSearch.MaxTerm];
                term = (char.IsHighSurrogate(term[^1]) ? term[..^1] : term).TrimEnd();
            }

            return term;
        }

        protected override async ValueTask<Result<LibraryHits>> Run(Call<string> c)
        {
            var term = Clean(c.In);

            if (term.Length == 0)
            {
                return new LibraryHits(term, [], [], []);
            }

            if (!limit.Allow("web-search", c.UserId.ToString(), 120, out var wait))
            {
                return Error.TooMany(wait);
            }

            bool Has(string text) => text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
            var everything = await access.Own(c.UserId).SubjectsAsync(c.Ct);
            var (own, shared) = await access.NotebooksAsync(c.UserId, everything.ToDictionary(item => item.Id, item => item.Color), c.Ct);
            var subjects = everything.Where(item => Has(item.Name)).Take(MaxHits).Select(item => new SubjectCard(item.Id, item.Name, own.Count(notebook => notebook.SubjectId == item.Id))).ToList();
            var notebooks = own.Concat(shared).Where(notebook => !notebook.Locked && Has(notebook.Title)).Take(MaxHits).ToList();
            return new LibraryHits(term, subjects, notebooks, await handwriting.SearchAsync(c.UserId, term, c.Ct));
        }
    }
}
