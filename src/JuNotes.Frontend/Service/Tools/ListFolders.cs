using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>A folder of the person (a subject when <c>IsSubject</c>) with the notebooks directly in it and in all folders below it.</summary>
    public sealed record FolderNode(Guid Id, string Name, bool IsSubject, int Notebooks, int NotebooksTotal, bool ChildrenData, IReadOnlyList<FolderNode> Folders);

    public sealed record FolderTree(IReadOnlyList<FolderNode> Folders, int Loose, int Shared);

    /// <summary>
    /// Tool <c>list_folders</c>: the person's folders and subjects as a tree with the number of notebooks in each; <c>Loose</c> are the notebooks in no folder, <c>Shared</c> those shared with the person. Only their own rows and live shares
    /// (<see cref="LibraryAccess"/>). A read; the readers underneath have their own connection (like the library services).
    /// </summary>
    [Tool(Main = true)]
    internal sealed class ListFolders(LibraryAccess access, AiSwitch ai) : Service<None, FolderTree>
    {
        private const int MaxDepth = 12;

        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<FolderTree>> Run(Call<None> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            var folders = await access.Own(c.UserId).SubjectsAsync(c.Ct);
            var visible = await access.VisibleAsync(c.UserId, c.Ct);
            var own = visible.Where(item => item.OwnerName is null).Select(item => item.Notebook).ToList();
            var known = folders.Select(folder => folder.Id).ToHashSet();
            var byParent = folders.Where(folder => folder.ParentId is { } p && known.Contains(p)).ToLookup(folder => folder.ParentId!.Value);

            FolderNode Node(SubjectInfo folder, int depth, bool inherited)
            {
                var marked = inherited || folder.Sensitive;
                var below = depth >= MaxDepth ? [] : byParent[folder.Id].Select(child => Node(child, depth + 1, marked)).ToList();
                var direct = own.Count(notebook => notebook.SubjectId == folder.Id);
                return new FolderNode(folder.Id, folder.Name, folder.IsSubject, direct, direct + below.Sum(child => child.NotebooksTotal), marked, below);
            }

            var roots = folders.Where(folder => folder.ParentId is not { } p || !known.Contains(p)).Select(folder => Node(folder, 1, false)).ToList();
            var loose = own.Count(notebook => notebook.SubjectId is not { } s || !known.Contains(s));
            var shared = visible.Count(item => item.OwnerName is not null);
            return new FolderTree(roots, loose, shared);
        }
    }
}
