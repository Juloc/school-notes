using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Library
{
    public sealed record SubjectCard(Guid Id, string Name, int Notebooks);

    public sealed record LibraryStart(IReadOnlyList<NotebookCard> Recent, IReadOnlyList<SubjectCard> Subjects, IReadOnlyList<NotebookCard> Loose, IReadOnlyList<NotebookCard> Shared, DateTimeOffset? LastSynced, int Devices);

    /// <summary>
    /// The start page of the library: the notebooks edited last, the subjects with the number of their notebooks, the notebooks without a subject, the notebooks shared with the person, and when a
    /// device last synced. Only the person's own rows and live shares (<see cref="LibraryAccess"/>). A read, but Execute: it goes through the old readers of the app, which have their own connection
    /// (PERF-02: the page that calls it declares its budget with that reason).
    /// </summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadLibrary(LibraryAccess access, DeviceStore devices) : Service<None, LibraryStart>
    {
        public const int Recent = 8;

        public override ServiceInfo Info => new(Op.Execute, Perm.Read) { Danger = Danger.None };

        protected override async ValueTask<Result<LibraryStart>> Run(Call<None> c)
        {
            var everything = await access.Own(c.UserId).SubjectsAsync(c.Ct);
            var subjects = everything.Where(subject => subject.ParentId is null).ToList();
            var colors = everything.ToDictionary(subject => subject.Id, subject => subject.Color);
            var (own, shared) = await access.NotebooksAsync(c.UserId, colors, c.Ct);

            var known = everything.Select(subject => subject.Id).ToHashSet();
            var recent = own.OrderByDescending(notebook => notebook.Changed).ThenBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).Take(Recent).ToList();
            var cards = subjects.Select(subject => new SubjectCard(subject.Id, subject.Name, own.Count(notebook => notebook.SubjectId == subject.Id))).ToList();
            var loose = own.Where(notebook => notebook.SubjectId is not { } s || !known.Contains(s)).OrderBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

            var list = await devices.ListAsync(c.UserId, c.Ct);
            return new LibraryStart(recent, cards, loose, shared, list.Max(device => device.LastSeen), list.Count);
        }
    }
}
