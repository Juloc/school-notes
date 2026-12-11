using Base.Core;
using Base.Service;

namespace JuNotes.Frontend.Service.Library
{
    public sealed record SubjectView(Guid Id, string Name, Guid? ParentId, IReadOnlyList<SubjectCard> Folders, IReadOnlyList<NotebookCard> Notebooks);

    /// <summary>One subject (a folder) of the person: its folders and notebooks. Somebody else's subject, or none, is a 404. Shared notebooks have no subject of the recipient's.</summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadSubject(LibraryAccess access) : Service<Guid, SubjectView>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read) { Danger = Danger.None };

        protected override async ValueTask<Result<SubjectView>> Run(Call<Guid> c)
        {
            var everything = await access.Own(c.UserId).SubjectsAsync(c.Ct);
            if (everything.FirstOrDefault(subject => subject.Id == c.In) is not { } subject)
            {
                return Error.NotFound();
            }

            var (own, _) = await access.NotebooksAsync(c.UserId, everything.ToDictionary(item => item.Id, item => item.Color), c.Ct);
            var folders = everything.Where(item => item.ParentId == subject.Id).Select(item => new SubjectCard(item.Id, item.Name, own.Count(notebook => notebook.SubjectId == item.Id))).ToList();
            var notebooks = own.Where(notebook => notebook.SubjectId == subject.Id).OrderByDescending(notebook => notebook.Changed).ThenBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            return new SubjectView(subject.Id, subject.Name, subject.ParentId, folders, notebooks);
        }
    }
}
