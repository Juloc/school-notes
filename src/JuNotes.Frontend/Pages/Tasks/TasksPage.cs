using Base.Core;
using Base.Service;
using Base.Ui;
using JuNotes.Backend.Library;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend.Service.Tasks;

namespace JuNotes.Frontend.Pages.Tasks
{
    /// <summary>
    /// "Aufgaben" (the owner-approved draft): the person's tasks in three views, a list (by date or by subject), this and next week (Monday to Friday side by side, one below the other on a phone) and by subject. The choice is in the address
    /// and kept per person. Done tasks leave the views; "Erledigte anzeigen" shows them again. Ticking off is a form of its own, with an Undo in the hint. Read and posts work without script (PAGE-01).
    /// </summary>
    // Budget: one service call; it is an Execute service (it keeps the chosen view and goes through the app's old readers, which open their own connections), so PERF-02 asks the page to say so.
    [Page("/tasks", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]
    internal sealed class TasksPage(ReadTaskPage read, TaskPlans plans, TextCatalog texts) : Page
    {
        private const int PerPage = 40;
        private const int PerGroup = 8;
        private const int DoneShown = 20;
        private const int PerDay = 4;

        private TaskPageData _data = new(TaskViews.List, TaskViews.ByDate, [], [], default);
        private TaskWords? _words;
        private bool _done;
        private int _page = 1;

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new TaskPageQuery(c.Query("view"), c.Query("by")));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _data = result.Value;
            _done = c.QueryFlag("done") == true;
            _page = Math.Max(1, c.QueryInt("p") ?? 1);
            var words = new StartWords(texts.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), plans.Now, plans.Zone);
            _words = new TaskWords(words, _data.Today);
        }

        public override void Define(PageBody page)
        {
            var words = _words!;
            page.Title("task.title");
            page.Add(new Capsule("task.views",
                new NavLink(Address(TaskViews.List), "task.view.list", _data.View == TaskViews.List, "list"),
                new NavLink(Address(TaskViews.Week), "task.view.week", _data.View == TaskViews.Week, Ic.Calendar),
                new NavLink(Address(TaskViews.Subjects), "task.view.subjects", _data.View == TaskViews.Subjects, Ic.Book)));

            var chips = new List<Chip>();
            if (_data.View == TaskViews.List)
            {
                chips.Add(new Chip(Address(TaskViews.List, TaskViews.ByDate, _done), "task.by_date", _data.By == TaskViews.ByDate));
                chips.Add(new Chip(Address(TaskViews.List, TaskViews.BySubject, _done), "task.by_subject", _data.By == TaskViews.BySubject));
            }

            chips.Add(new Chip(Address(_data.View, _data.By, !_done), "task.show_done", _done, IconName: Ic.CheckCircle));
            page.Add(new Chips("task.views", [.. chips]) { Wrap = true });

            // The dialog of a task is a page of its own, not a dialog over this one: the lists of the base's date picker and dropdown open behind a modal dialog (a base defect).
            // The place of the one-line input of the draft: it waits for a base part (the sentence reader of another app). Until then the plain action.
            page.Add(new ActionBar(null, null, new LinkButton("/tasks/new", "task.new", ButtonKind.Primary) { IconName = Ic.Plus }) { InHeadWide = true });

            var open = Sorted(_data.Tasks.Where(task => !task.Done));
            var done = _done ? _data.Tasks.Where(task => task.Done).OrderByDescending(task => task.DoneAt).Take(DoneShown).ToList() : [];
            if (_data.Tasks.Count == 0)
            {
                page.Add(new EmptyState(Ic.CheckCircle, "task.empty.title", "task.empty.text", "/tasks/new", "task.new"));
                return;
            }

            switch (_data.View)
            {
                case TaskViews.Week: Week(page, words, open, done); break;
                case TaskViews.Subjects: Subjects(page, words, open, done); break;
                default: ByList(page, words, open, done); break;
            }
        }

        private string Address(string view) => Address(view, view == TaskViews.List ? _data.By : null, _done);

        private static string Address(string view, string? by, bool done) =>
            "/tasks?view=" + view + (view == TaskViews.List && by is not null ? "&by=" + by : "") + (done ? "&done=1" : "");

        private string Here => Address(_data.View, _data.By, _done) + (_page > 1 ? "&p=" + _page.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");

        private static List<TaskItem> Sorted(IEnumerable<TaskItem> tasks) =>
            [.. tasks.OrderBy(task => task.Due).ThenBy(task => task.Time).ThenBy(task => task.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(task => task.Id)];

        private SubjectInfo? FolderOf(TaskItem task) => _data.Folders.FirstOrDefault(folder => folder.Id == task.Subject);

        private Card Rows(TaskWords words, IEnumerable<TaskItem> tasks, bool subject = true) =>
            new(null, new RowList([.. tasks.Select(task => (IComponent)new TaskRow(task, words, _data.Folders, Here) { Subject = subject })])) { Flush = true };

        // by date: what is late, this and next week, later; by subject: one group per subject. 40 rows a page (LIST-01). On a wide screen two columns (by date: what is near at the left, the rest at the right), one below the other on a phone.
        private void ByList(PageBody page, TaskWords words, List<TaskItem> open, List<TaskItem> done)
        {
            var bySubject = _data.By == TaskViews.BySubject;
            var ordered = bySubject
                ? [.. open.OrderBy(task => FolderOf(task) is null).ThenBy(task => FolderOf(task)?.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(task => task.Subject).ThenBy(task => task.Due).ThenBy(task => task.Time)]
                : open;
            var shown = ordered.Skip((_page - 1) * PerPage).Take(PerPage).ToList();
            var later = TaskDates.Later(words.Today);
            var groups = (bySubject
                ? shown.GroupBy(task => FolderOf(task)?.Name ?? words.Words.Get("task.no_subject")).Select(group => (Title: group.Key, Tasks: group.ToList()))
                : new[]
                {
                    (Title: words.Words.Get("task.group.late"), Tasks: shown.Where(task => task.Due < words.Today).ToList()),
                    (Title: words.Words.Get("task.group.soon"), Tasks: shown.Where(task => task.Due >= words.Today && task.Due < later).ToList()),
                    (Title: words.Words.Get("task.group.later"), Tasks: shown.Where(task => task.Due >= later).ToList()),
                }.AsEnumerable()).Where(group => group.Tasks.Count > 0).ToList();

            var left = new List<IComponent>();
            var right = new List<IComponent>();
            var soon = shown.Count(task => task.Due < later);
            var filled = 0;
            foreach (var (title, tasks) in groups)
            {
                // by date the later tasks stand at the right; by subject the first half of the rows stands at the left
                var side = (bySubject ? filled * 2 < shown.Count : tasks[0].Due < later || soon == 0) ? left : right;
                side.Add(Heading(title));
                side.Add(Rows(words, tasks, subject: !bySubject));
                filled += tasks.Count;
            }

            if (open.Count == 0)
            {
                left.Add(new Card(null, new EmptyState(Ic.CheckCircle, "task.all_done.title", "task.all_done.text") { Compact = true }));
            }

            if (done.Count > 0 && _page == 1)
            {
                right.Add(Heading(words.Words.Get("task.group.done")));
                right.Add(Rows(words, done));
            }

            page.Add(right.Count == 0 ? Column(left) : new PanelRow((1, Column(left)), (1, Column(right))));
            if (ordered.Count > _page * PerPage)
            {
                page.Add(new Pager(Address(_data.View, _data.By, _done) + "&p=" + (_page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        private static El Column(List<IComponent> parts) => new El(Tag.Div, [.. parts]).Class("stack");

        private void Week(PageBody page, TaskWords words, List<TaskItem> open, List<TaskItem> done)
        {
            var start = TaskDates.WeekStart(words.Today);
            var all = Sorted(open.Concat(done));
            var late = open.Where(task => task.Due < start).Take(PerGroup).ToList();
            if (late.Count > 0)
            {
                page.Add(Heading(words.Words.Get("task.group.late")));
                page.Add(Rows(words, late));
            }

            var ahead = start > words.Today;
            for (var week = 0; week < 2; week++)
            {
                var monday = start.AddDays(7 * week);
                page.Add(Heading(words.Words.Get(ahead ? week == 0 ? "task.week.next" : "task.week.after" : week == 0 ? "task.week.this" : "task.week.next")));
                var days = new (int, IComponent)[5];
                for (var i = 0; i < 5; i++)
                {
                    var day = monday.AddDays(i);
                    var due = all.Where(task => task.Due == day).ToList();
                    var mine = due.Take(PerDay).ToList();
                    var head = new El(Tag.H3, new Text(words.Day(day) + (day == words.Today ? " · " + words.Words.Get("task.left.today") : ""))).Class("ct");
                    IComponent body = mine.Count == 0
                        ? new El(Tag.P, new T("task.nothing")).Class("muted")
                        : new RowList([.. mine.Select(task => (IComponent)new TaskRow(task, words, _data.Folders, Here) { Date = false, Tag = false, Narrow = true })]);
                    days[i] = (1, due.Count > PerDay
                        ? new Card(null, head, body, new QuietLink("/tasks?view=list", "task.more"))
                        : new Card(null, head, body));
                }

                page.Add(new PanelRow(days));
                var weekend = all.Where(task => task.Due >= monday.AddDays(5) && task.Due < monday.AddDays(7)).Take(PerGroup).ToList();
                if (weekend.Count > 0)
                {
                    page.Add(Heading(words.Words.Get("task.group.weekend")));
                    page.Add(Rows(words, weekend));
                }
            }

            var later = open.Where(task => task.Due >= start.AddDays(14)).Take(PerGroup).ToList();
            if (later.Count > 0)
            {
                page.Add(Heading(words.Words.Get("task.group.later")));
                page.Add(Rows(words, later));
            }
        }

        // a card per subject, four side by side, the one with the nearest task first
        private void Subjects(PageBody page, TaskWords words, List<TaskItem> open, List<TaskItem> done)
        {
            var all = Sorted(open).Concat(done).ToList();
            var groups = _data.Folders.Where(folder => folder.IsSubject || all.Any(task => task.Subject == folder.Id))
                .Select(folder => (folder.Name, Folder: (Guid?)folder.Id, Tasks: all.Where(task => task.Subject == folder.Id).ToList()))
                .OrderBy(group => group.Tasks.Count == 0).ThenBy(group => group.Tasks.Count == 0 ? default : group.Tasks[0].Due).ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var loose = all.Where(task => FolderOf(task) is null).ToList();
            if (loose.Count > 0)
            {
                groups.Add((words.Words.Get("task.no_subject"), null, loose));
            }

            var panels = groups.Select(group =>
            {
                var openHere = group.Tasks.Count(task => !task.Done);
                var card = new List<IComponent>
                {
                    new El(Tag.H2, new Text(group.Name)).Class("ct"),
                    new El(Tag.P, openHere == 0 ? new T("task.nothing_open") : new Counted("task.open_n", openHere)).Class("muted"),
                };
                if (group.Tasks.Count > 0)
                {
                    card.Add(new RowList([.. group.Tasks.Take(5).Select(task => (IComponent)new TaskRow(task, words, _data.Folders, Here) { Subject = false, Narrow = true })]));
                }

                if (group.Tasks.Count > 5)
                {
                    card.Add(new QuietLink("/tasks?view=list&by=subject" + (_done ? "&done=1" : ""), "task.more"));
                }

                return (IComponent)new Card(null, [.. card]);
            }).ToList();

            foreach (var row in panels.Chunk(4))
            {
                page.Add(new PanelRow([.. Enumerable.Range(0, 4).Select(i => (1, i < row.Length ? row[i] : new El(Tag.Div)))]));
            }
        }

        private static El Heading(string text) => new El(Tag.H2, new Text(text)).Class("h2");
    }
}
