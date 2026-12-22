using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Library
{
    /// <summary>A notebook as the shelf shows it. <c>Owner</c> is the name of the person who shares it, null for the person's own.</summary>
    public sealed record NotebookCard(Guid Id, Guid? SubjectId, string Title, CoverInfo? Cover, string Color, int Pages, DateTimeOffset? Changed, string? Owner, bool Locked = false);

    /// <summary>A notebook the person may see, with whose it is (<c>OwnerName</c> is null for their own) and whether it holds data about children.</summary>
    public sealed record Visible(Guid Owner, string? OwnerName, NotebookInfo Notebook, bool ChildrenData);

    /// <summary>
    /// The one place where the pages of the library decide what a person may see (CLAUDE.md rule 6, "whose is a row"): the person's own notebooks and the notebooks that are shared with
    /// them now (the share is asked of the table at every request, so a revoke works at once). Whatever is not theirs is the same Error.NotFound as what is not there. Read only.
    /// </summary>
    internal sealed class LibraryAccess(Libraries libraries, ShareStore shares, LibraryActivity activity, OwnerDirectory owners)
    {
        /// <summary>The first request after the first account gives the old rows to their owner first (as the old web paths did).</summary>
        public Task ClaimAsync(CancellationToken ct) => owners.EnsureClaimedAsync(ct);

        public LibraryReader Own(Guid person) => libraries.Of(person);

        /// <summary>
        /// Every notebook the person may see now, own and shared (the one rule, asked of the tables at every request; a locked one of somebody else is left out), each with the reader of its owner and whether it holds
        /// data about children (<see cref="Visible.ChildrenData"/>). The shelf, the lists and the tools are all made from this.
        /// </summary>
        public async Task<IReadOnlyList<Visible>> VisibleAsync(Guid person, CancellationToken ct)
        {
            await ClaimAsync(ct);
            var result = new List<Visible>();
            var mine = libraries.Of(person);
            var subjects = await mine.SubjectsAsync(ct);
            foreach (var notebook in await mine.NotebooksAsync(ct))
            {
                result.Add(new Visible(person, null, notebook, ChildrenData(subjects, notebook)));
            }

            foreach (var group in (await shares.ForRecipientAsync(person, ct)).GroupBy(share => share.OwnerId))
            {
                var reader = libraries.Of(group.Key);
                var theirs = await reader.SubjectsAsync(ct);   // the owner's folders: their mark decides, not any of the recipient's
                foreach (var share in group)
                {
                    // a locked notebook is not shown to anybody but its owner (the lock of the iPad)
                    if (await reader.NotebookAsync(share.NotebookId, ct) is { Locked: false } notebook)
                    {
                        result.Add(new Visible(group.Key, share.OwnerName, notebook, ChildrenData(theirs, notebook)));
                    }
                }
            }

            return result;
        }

        /// <summary>The person's own notebooks with their numbers, and the shared ones.</summary>
        public async Task<(IReadOnlyList<NotebookCard> Own, IReadOnlyList<NotebookCard> Shared)> NotebooksAsync(Guid person, IReadOnlyDictionary<Guid, string> subjectColors, CancellationToken ct)
        {
            var visible = await VisibleAsync(person, ct);
            var mine = new List<NotebookCard>();
            var shared = new List<NotebookCard>();
            foreach (var group in visible.GroupBy(item => item.Owner))
            {
                var counts = await activity.OfAsync(group.Key, group.Key == person ? null : group.Select(item => item.Notebook.Id).ToList(), ct);
                foreach (var item in group)
                {
                    if (item.OwnerName is null)
                    {
                        mine.Add(Card(item.Notebook, counts, item.Notebook.SubjectId is { } s && subjectColors.TryGetValue(s, out var color) ? color : "#8e8e93", null));
                    }
                    else
                    {
                        shared.Add(Card(item.Notebook with { SubjectId = null }, counts, "#8e8e93", item.OwnerName));
                    }
                }
            }

            return (mine, shared);
        }

        /// <summary>The page counts and the last change of the notebooks of one owner (the caller checked that they are the person's own or shared with them).</summary>
        public Task<IReadOnlyDictionary<Guid, NotebookActivity>> ActivityOfAsync(Guid owner, IReadOnlyCollection<Guid> notebooks, CancellationToken ct) => activity.OfAsync(owner, notebooks, ct);

        /// <summary>The number of the page changed last in these notebooks of this owner (checked by the caller, as in <see cref="ActivityOfAsync"/>).</summary>
        public Task<IReadOnlyDictionary<Guid, int>> LastPagesAsync(Guid owner, IReadOnlyCollection<Guid> notebooks, CancellationToken ct) => activity.LastPagesAsync(owner, notebooks, ct);

        /// <summary>Whether a notebook of this owner holds data about children: it is marked itself, or the folder it lies in, or a folder above that (the mark of the iPad, <c>sensitive</c>, travels in the rows).</summary>
        public async Task<bool> ChildrenDataAsync(Guid owner, NotebookInfo notebook, CancellationToken ct) => ChildrenData(await libraries.Of(owner).SubjectsAsync(ct), notebook);

        private static bool ChildrenData(IReadOnlyList<SubjectInfo> subjects, NotebookInfo notebook) => notebook.Sensitive || SensitiveFolder(subjects, notebook.SubjectId);

        /// <summary>Whether this folder, or one above it, is marked as holding data about children.</summary>
        public static bool SensitiveFolder(IReadOnlyList<SubjectInfo> subjects, Guid? folder)
        {
            var byId = subjects.ToDictionary(subject => subject.Id);
            var seen = new HashSet<Guid>();
            for (var at = folder; at is { } id && byId.TryGetValue(id, out var subject) && seen.Add(id); at = subject.ParentId)
            {
                if (subject.Sensitive)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>A notebook of this person, or one that is shared with them now: with the reader of the person who owns it. Anything else is null.</summary>
        public async Task<(Guid Owner, string? OwnerName, NotebookInfo Notebook)?> NotebookAsync(Guid person, Guid id, CancellationToken ct)
        {
            await ClaimAsync(ct);
            if (await libraries.Of(person).NotebookAsync(id, ct) is { } own)
            {
                return (person, null, own);
            }

            if (await shares.FindAsync(person, id, ct) is { } share && await libraries.Of(share.OwnerId).NotebookAsync(id, ct) is { Locked: false } shared)
            {
                return (share.OwnerId, share.OwnerName, shared);
            }

            return null;
        }

        /// <summary>A page of this person's own notebook or of one shared with them now (found through the share; the page must lie in the shared notebook).</summary>
        public async Task<(Guid Owner, string? OwnerName, NotebookInfo Notebook, PageInfo Page)?> PageAsync(Guid person, Guid id, CancellationToken ct)
        {
            await ClaimAsync(ct);
            var mine = libraries.Of(person);
            if (await mine.PageAsync(id, ct) is { } own && await mine.NotebookAsync(own.NotebookId, ct) is { } ownNotebook)
            {
                return (person, null, ownNotebook, own);
            }

            if (await shares.FindForPageAsync(person, id, ct) is { } share)
            {
                var reader = libraries.Of(share.OwnerId);
                if (await reader.PageAsync(id, ct) is { } page && page.NotebookId == share.NotebookId && await reader.NotebookAsync(share.NotebookId, ct) is { Locked: false } notebook)
                {
                    return (share.OwnerId, share.OwnerName, notebook, page);
                }
            }

            return null;
        }

        public async Task<NotebookActivity?> ActivityAsync(Guid owner, Guid notebook, CancellationToken ct) =>
            (await activity.OfAsync(owner, [notebook], ct)).GetValueOrDefault(notebook);

        private static NotebookCard Card(NotebookInfo notebook, IReadOnlyDictionary<Guid, NotebookActivity> numbers, string color, string? owner)
        {
            numbers.TryGetValue(notebook.Id, out var seen);
            return new NotebookCard(notebook.Id, notebook.SubjectId, notebook.Title, notebook.Cover, color, seen?.Pages ?? 0, seen?.Changed ?? notebook.CreatedAt, owner, notebook.Locked);
        }
    }
}
