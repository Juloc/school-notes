using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Library
{
    /// <summary>A folder as the lists show it. <c>Changed</c> and <c>TestInDays</c> are filled for the start page only.</summary>
    public sealed record SubjectCard(Guid Id, string Name, int Notebooks, DateTimeOffset? Changed = null, int? TestInDays = null, bool IsSubject = true);

    /// <summary>A lesson of the timetable, with the person's subject it matches (null when none does).</summary>
    public sealed record LessonCard(string Title, DateTimeOffset Start, DateTimeOffset End, string? Location, Guid? SubjectId);

    public sealed record TestCard(string Title, DateTimeOffset Start, int DaysLeft, Guid? SubjectId);

    /// <summary>What the timetable says now. <c>Zone</c> is the school's: the times are shown in it.</summary>
    public sealed record TodayView(LessonCard? Now, LessonCard? Next, IReadOnlyList<LessonCard> Cancelled, TestCard? NextTest, DateOnly Day, TimeZoneInfo Zone);

    /// <summary>A notebook used lately, with the name of the folder it lies in (null for a loose one).</summary>
    public sealed record RecentCard(NotebookCard Notebook, string? SubjectName);

    public sealed record LibraryStart(IReadOnlyList<RecentCard> Recent, IReadOnlyList<SubjectCard> Subjects, int LooseTotal, int SharedTotal, DateTimeOffset? LastSynced, TodayView? Today, int CardsDue);

    /// <summary>
    /// The start page: what the timetable says now, the cards due, the next test, the notebooks edited last, the subjects with the number of their notebooks, their last change and their next test, how many notebooks have no
    /// subject and how many are shared with the person (the lists are on /loose and /shared), and when a device last synced. Notebooks, subjects and cards are the person's own rows and live shares (<see cref="LibraryAccess"/>).
    /// The timetable belongs to the installation: it is shown to those who also get it through /api/v1/school (an administrator, and the person the shared token was written down for), and only with a subject of their own. A read, but Execute: it goes through the old readers of the app, which have their own connection
    /// (PERF-02: the page that calls it declares its budget with that reason).
    /// </summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadLibrary(LibraryAccess access, DeviceStore devices, OwnerDirectory owners, SchoolStore school, SchoolOptions options, TimeProvider time) : Service<None, LibraryStart>
    {
        public const int Recent = 8;

        /// <summary>How far ahead the next test is looked for.</summary>
        public const int TestDays = 90;

        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<LibraryStart>> Run(Call<None> c)
        {
            var reader = access.Own(c.UserId);
            var everything = await reader.SubjectsAsync(c.Ct);
            var colors = everything.ToDictionary(subject => subject.Id, subject => subject.Color);
            var (own, shared) = await access.NotebooksAsync(c.UserId, colors, c.Ct);
            var now = time.GetUtcNow();
            var zone = options.Zone;

            var matchable = everything.Where(subject => subject.IsSubject).ToList();
            TodayView? today = null;
            var testInDays = new Dictionary<Guid, int>();
            if (matchable.Count > 0 && await MayReadTimetableAsync(c.Caller, c.Ct))
            {
                today = await TodayAsync(matchable, testInDays, now, zone, c.Ct);
            }

            var known = everything.Select(subject => subject.Id).ToHashSet();
            var names = everything.ToDictionary(subject => subject.Id, subject => subject.Name);
            var recent = own.OrderByDescending(notebook => notebook.Changed).ThenBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).Take(Recent)
                .Select(notebook => new RecentCard(notebook, notebook.SubjectId is { } id && names.TryGetValue(id, out var name) ? name : null)).ToList();
            var cards = everything.Where(subject => subject.ParentId is null).Select(subject =>
            {
                var inside = own.Where(notebook => notebook.SubjectId == subject.Id).ToList();
                return new SubjectCard(subject.Id, subject.Name, inside.Count, inside.Max(notebook => notebook.Changed), testInDays.TryGetValue(subject.Id, out var days) ? days : null, subject.IsSubject);
            }).ToList();
            var loose = own.Count(notebook => notebook.SubjectId is not { } s || !known.Contains(s));
            var due = (await reader.CardsAsync(c.Ct)).Count(card => CardDue.IsDue(card.Due, now, zone));

            var list = await devices.ListAsync(c.UserId, c.Ct);
            return new LibraryStart(recent, cards, loose, shared.Count, list.Max(device => device.LastSeen), today, due);
        }

        // The same people as TokenOwner.Privileged at the door of the app: whoever else has an account does not read somebody's school day here.
        private async Task<bool> MayReadTimetableAsync(Caller caller, CancellationToken ct) => caller.Role == Permissions.AdminRole || await owners.PinnedAsync(ct) == caller.UserId;

        // The timetable of the installation, matched to this person's subjects only; testInDays gets the next test of each matched subject.
        private async Task<TodayView> TodayAsync(List<SubjectInfo> subjects, Dictionary<Guid, int> testInDays, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            var from = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)));
            var timetable = new Timetable(await school.EventsAsync(from, from.AddDays(TestDays + 1), ct), zone);

            LessonCard? Lesson(StoredEvent? item) => item is null ? null : new LessonCard(item.Summary, item.Start, item.End, item.Location, SubjectMatcher.Match(item.Summary, subjects)?.Id);

            TestCard? next = null;
            foreach (var exam in timetable.UpcomingExams(now, TestDays))
            {
                var subject = SubjectMatcher.Match(exam.Summary, subjects)?.Id;
                var days = Math.Max(0, timetable.DayOf(exam.Start).DayNumber - day.DayNumber);
                next ??= new TestCard(exam.Summary, exam.Start, days, subject);
                if (subject is { } id)
                {
                    testInDays.TryAdd(id, days);
                }
            }

            return new TodayView(Lesson(timetable.Current(now)), Lesson(timetable.Next(now)), [.. timetable.CancelledOn(now).Select(item => Lesson(item)!)], next, day, zone);
        }
    }
}
