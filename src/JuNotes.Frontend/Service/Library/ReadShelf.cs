using Base.Core;
using Base.Service;

namespace JuNotes.Frontend.Service.Library
{
    public enum ShelfKind { Loose, Shared }

    public sealed record ShelfQuery(ShelfKind Which, Guid? After);

    /// <summary>The person's loose notebooks (no subject) or the ones shared with them now, 24 at a time with a cursor (LIST-01). Only their own rows and live shares (<see cref="LibraryAccess"/>).</summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadShelf(LibraryAccess access) : Service<ShelfQuery, NotebookSlice>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<NotebookSlice>> Run(Call<ShelfQuery> c)
        {
            var everything = await access.Own(c.UserId).SubjectsAsync(c.Ct);
            var (own, shared) = await access.NotebooksAsync(c.UserId, everything.ToDictionary(subject => subject.Id, subject => subject.Color), c.Ct);
            if (c.In.Which == ShelfKind.Shared)
            {
                return NotebookPaging.Slice(shared, c.In.After);
            }

            var known = everything.Select(subject => subject.Id).ToHashSet();
            return NotebookPaging.Slice(own.Where(notebook => notebook.SubjectId is not { } s || !known.Contains(s)), c.In.After);
        }
    }
}
