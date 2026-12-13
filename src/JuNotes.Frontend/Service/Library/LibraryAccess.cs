using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Library
{
    /// <summary>A notebook as the shelf shows it. <c>Owner</c> is the name of the person who shares it, null for the person's own.</summary>
    public sealed record NotebookCard(Guid Id, Guid? SubjectId, string Title, CoverInfo? Cover, string Color, int Pages, DateTimeOffset? Changed, string? Owner, bool Locked = false);

    /// <summary>
    /// The one place where the pages of the library decide what a person may see (CLAUDE.md rule 6, "whose is a row"): the person's own notebooks and the notebooks that are shared with
    /// them now (the share is asked of the table at every request, so a revoke works at once). Whatever is not theirs is the same Error.NotFound as what is not there. Read only.
    /// </summary>
    internal sealed class LibraryAccess(Libraries libraries, ShareStore shares, LibraryActivity activity, OwnerDirectory owners)
    {
        /// <summary>The first request after the first account gives the old rows to their owner first (as the old web paths did).</summary>
        public Task ClaimAsync(CancellationToken ct) => owners.EnsureClaimedAsync(ct);

        public LibraryReader Own(Guid person) => libraries.Of(person);

        /// <summary>The person's own notebooks with their numbers, and the shared ones.</summary>
        public async Task<(IReadOnlyList<NotebookCard> Own, IReadOnlyList<NotebookCard> Shared)> NotebooksAsync(Guid person, IReadOnlyDictionary<Guid, string> subjectColors, CancellationToken ct)
        {
            await ClaimAsync(ct);
            var own = await libraries.Of(person).NotebooksAsync(ct);
            var numbers = await activity.OfAsync(person, null, ct);
            var mine = own.Select(notebook => Card(notebook, numbers, notebook.SubjectId is { } s && subjectColors.TryGetValue(s, out var color) ? color : "#8e8e93", null)).ToList();

            var shared = new List<NotebookCard>();
            foreach (var group in (await shares.ForRecipientAsync(person, ct)).GroupBy(share => share.OwnerId))
            {
                var ids = group.Select(share => share.NotebookId).ToList();
                var counts = await activity.OfAsync(group.Key, ids, ct);
                foreach (var share in group)
                {
                    // a locked notebook is not shown to anybody but its owner (the lock of the iPad)
                    if (await libraries.Of(group.Key).NotebookAsync(share.NotebookId, ct) is { Locked: false } notebook)
                    {
                        shared.Add(Card(notebook with { SubjectId = null }, counts, "#8e8e93", share.OwnerName));
                    }
                }
            }

            return (mine, shared);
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
