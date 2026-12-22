using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend.Service.Tasks;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Library
{
    /// <summary>A folder as the lists show it. <c>Covers</c> (up to three of its notebooks, changed last first, no locked one) is filled for the start page only.</summary>
    public sealed record SubjectCard(Guid Id, string Name, int Notebooks)
    {
        public IReadOnlyList<Guid> Covers { get; init; } = [];
    }

    /// <summary>The notebook a lesson or a test leads to: the person's own, not locked.</summary>
    public sealed record NotebookLink(Guid Id, string Title, int Pages);

    /// <summary>A lesson of today, with the person's subject it matches (null when none does) and that subject's notebook changed last (null when it has none that can be opened).</summary>
    public sealed record LessonCard(string Title, DateTimeOffset Start, DateTimeOffset End, string? Location, LessonState State, Guid? SubjectId, NotebookLink? Notebook);

    /// <summary>The next test: <c>CardsDue</c> are the flashcards of its subject that are due today.</summary>
    public sealed record TestCard(string Title, DateTimeOffset Start, int DaysLeft, Guid? SubjectId, NotebookLink? Notebook, int CardsDue)
    {
        /// <summary>False for a task of the kind test without a time: only the day is said.</summary>
        public bool HasTime { get; init; } = true;
    }

    /// <summary>
    /// The school day for one person: where today stands (<c>Now</c>, <c>Next</c> and <c>OffAhead</c> for the sentence), the next test, and the lessons to show: today's, or, once nothing of today is left, those of the next
    /// school day, whose start is then in <c>OtherDay</c>.
    /// </summary>
    public sealed record TodayView(DayPhase Phase, IReadOnlyList<LessonCard> Lessons, LessonCard? Now, LessonCard? Next, IReadOnlyList<LessonCard> OffAhead, TestCard? NextTest)
    {
        public DateTimeOffset? OtherDay { get; init; }
    }

    /// <summary>A notebook to go on with: the number of the page changed last (null without a page) and when the notebook was changed.</summary>
    public sealed record GoOnCard(Guid Id, string Title, int? Page, DateTimeOffset? Changed);

    /// <summary>What the start page shows. <c>Now</c> and <c>Zone</c> (the school's) give the date in the heading; <c>Today</c> is null for who does not get the timetable.</summary>
    public sealed record LibraryStart(IReadOnlyList<GoOnCard> GoOn, IReadOnlyList<SubjectCard> Subjects, int LooseTotal, int SharedTotal, DateTimeOffset? LastSynced, TodayView? Today, DateTimeOffset Now, TimeZoneInfo Zone)
    {
        /// <summary>The nearer of the next test of the timetable and of the person's tasks.</summary>
        public TestCard? Test { get; init; }

        /// <summary>The person's open tasks due today or late, then the next three.</summary>
        public IReadOnlyList<TaskItem> Todo { get; init; } = [];

        public IReadOnlyList<SubjectInfo> Folders { get; init; } = [];
    }

    /// <summary>
    /// The start page: today's lessons with the notebook of each, the next test with what to learn for it, the notebooks of a subject to go on with, the subjects with up to three covers, how many notebooks have no subject
    /// and how many are shared with the person (the lists are on /loose and /shared), and when a device last synced. Notebooks, subjects and cards are the person's own rows and live shares (<see cref="LibraryAccess"/>);
    /// a lesson or a test only ever leads to an own notebook that is not locked.
    /// The timetable belongs to the installation: it is shown to those who also get it through /api/v1/school (an administrator, and the person the shared token was written down for), and only with a subject of their own. A read, but Execute: it goes through the old readers of the app, which have their own connection
    /// (PERF-02: the page that calls it declares its budget with that reason).
    /// </summary>
    [NoTool("the library pages are for people; tools for notes come with the MCP slice (BASE-MOVE.md)")]
    internal sealed class ReadLibrary(LibraryAccess access, DeviceStore devices, OwnerDirectory owners, SchoolStore school, SchoolOptions options, TimeProvider time) : Service<None, LibraryStart>
    {
        public const int GoOn = 8;

        /// <summary>How many tasks still to come the card "Zu erledigen" shows after those due today or late.</summary>
        public const int Next = 3;

        /// <summary>The most it shows of those due today or late.</summary>
        public const int Now = 10;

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

            var known = everything.Select(subject => subject.Id).ToHashSet();
            var inSubject = own.Where(notebook => notebook.SubjectId is { } id && known.Contains(id))
                .OrderByDescending(notebook => notebook.Changed).ThenBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            var open = inSubject.Where(notebook => !notebook.Locked).ToList();

            TodayView? today = null;
            var matchable = everything.Where(subject => subject.IsSubject).ToList();
            if (matchable.Count > 0 && await MayReadTimetableAsync(c.Caller, c.Ct))
            {
                today = await TodayAsync(reader, matchable, open, now, zone, c.Ct);
            }

            var latest = open.Take(GoOn).ToList();
            var pages = await access.LastPagesAsync(c.UserId, latest.Select(notebook => notebook.Id).ToList(), c.Ct);
            var goOn = latest.Select(notebook => new GoOnCard(notebook.Id, notebook.Title, pages.TryGetValue(notebook.Id, out var page) ? page : null, notebook.Changed)).ToList();
            var cards = everything.Where(subject => subject.ParentId is null).Select(subject => new SubjectCard(subject.Id, subject.Name, inSubject.Count(notebook => notebook.SubjectId == subject.Id))
            {
                Covers = [.. open.Where(notebook => notebook.SubjectId == subject.Id).Take(3).Select(notebook => notebook.Id)],
            }).ToList();

            var tasks = (await reader.TasksAsync(c.Ct)).Where(task => !task.Done).OrderBy(task => task.Due).ThenBy(task => task.Time).ThenBy(task => task.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            var day = TaskDates.Today(now, zone);
            var todo = tasks.Where(task => task.Due <= day).Take(Now).Concat(tasks.Where(task => task.Due > day).Take(Next)).ToList();
            var test = today?.NextTest;
            if (tasks.FirstOrDefault(task => task.Kind == TaskKinds.Test && task.Due >= day && task.Due.DayNumber - day.DayNumber < TestDays) is { } written
                && (test is null || written.Due.DayNumber - day.DayNumber < test.DaysLeft))
            {
                test = await TestOfAsync(reader, written, open, day, now, zone, c.Ct);
            }

            var list = await devices.ListAsync(c.UserId, c.Ct);
            return new LibraryStart(goOn, cards, own.Count - inSubject.Count, shared.Count, list.Max(device => device.LastSeen), today, now, zone) { Test = test, Todo = todo, Folders = everything };
        }

        // A test the person wrote down as a task, as the card of the start page shows it.
        private static async Task<TestCard> TestOfAsync(LibraryReader reader, TaskItem task, List<NotebookCard> open, DateOnly today, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
        {
            var local = task.Due.ToDateTime(task.Time ?? TimeOnly.MinValue);
            var start = new DateTimeOffset(local, zone.GetUtcOffset(local));
            var notebook = task.Subject is { } id && open.FirstOrDefault(item => item.SubjectId == id) is { } found ? new NotebookLink(found.Id, found.Title, found.Pages) : null;
            var due = task.Subject is null ? 0 : (await reader.CardsAsync(ct)).Count(card => card.SubjectId == task.Subject && CardDue.IsDue(card.Due, now, zone));
            return new TestCard(task.Title, start, task.Due.DayNumber - today.DayNumber, task.Subject, notebook, due) { HasTime = task.Time is not null };
        }

        // The same people as TokenOwner.Privileged at the door of the app: whoever else has an account does not read somebody's school day here.
        private async Task<bool> MayReadTimetableAsync(Caller caller, CancellationToken ct) => caller.Role == Permissions.AdminRole || await owners.PinnedAsync(ct) == caller.UserId;

        // The timetable of the installation, matched to this person's subjects and to their own notebooks that can be opened (changed last first) only.
        private async Task<TodayView> TodayAsync(LibraryReader reader, List<SubjectInfo> subjects, List<NotebookCard> open, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            var from = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)));
            var timetable = new Timetable(await school.EventsAsync(from, from.AddDays(TestDays + 1), ct), zone);

            NotebookLink? NotebookOf(Guid? subject) => subject is { } id && open.FirstOrDefault(notebook => notebook.SubjectId == id) is { } found ? new NotebookLink(found.Id, found.Title, found.Pages) : null;

            TestCard? test = null;
            if (timetable.UpcomingExams(now, TestDays) is [var exam, ..])
            {
                var subject = SubjectMatcher.Match(exam.Summary, subjects)?.Id;
                var due = subject is null ? 0 : (await reader.CardsAsync(ct)).Count(card => card.SubjectId == subject && CardDue.IsDue(card.Due, now, zone));
                test = new TestCard(exam.Summary, exam.Start, Math.Max(0, timetable.DayOf(exam.Start).DayNumber - day.DayNumber), subject, NotebookOf(subject), due);
            }

            var schoolDay = SchoolDay.Of(timetable, now);
            LessonCard Card(StoredEvent item, LessonState state)
            {
                var subject = SubjectMatcher.Match(item.Summary, subjects)?.Id;
                return new LessonCard(item.Summary, item.Start, item.End, item.Location, state, subject, NotebookOf(subject));
            }

            LessonCard? Of(StoredEvent? item) => item is null ? null : Card(item, SchoolDay.StateOf(item, now));
            var other = schoolDay.Coming.Count > 0;
            var shown = (other ? schoolDay.Coming : schoolDay.Lessons).Select(lesson => Card(lesson.Event, lesson.State)).ToList();
            return new TodayView(schoolDay.Phase, shown, Of(schoolDay.Now), Of(schoolDay.Next), [.. schoolDay.OffAhead.Select(item => Of(item)!)], test)
            {
                OtherDay = other ? schoolDay.Coming[0].Event.Start : null,
            };
        }
    }
}
