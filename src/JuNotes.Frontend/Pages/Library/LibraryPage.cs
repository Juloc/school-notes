using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>
    /// The start page "Mein Schultag" (the owner-approved draft): the date and one sentence about the day, today's lessons (else the next school day's) with the notebook of each beside the next test with what to learn for it (one above the other on a
    /// phone), the notebooks to go on with, all subjects, and a row to the shared notebooks when there are any (the loose ones have their place in the menu). Without a timetable the page starts
    /// with the notebooks, and an empty one leads to where it is connected. Only their own rows and live shares (ReadLibrary). Read only; works without script (PAGE-01).
    /// </summary>
    // Budget: one service call; it is an Execute service (it goes through the app's old readers, which open their own connection), so PERF-02 asks the page to say so.
    [Page("/", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]
    internal sealed class LibraryPage(ReadLibrary read, TextCatalog texts) : Page
    {
        private LibraryStart _start = new([], [], 0, 0, null, null, default, TimeZoneInfo.Utc);
        private StartWords? _words;

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new Base.Service.None());
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _start = result.Value;
            _words = new StartWords(texts.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), _start.Now, _start.Zone);
        }

        public override void Define(PageBody page)
        {
            var words = _words!;
            // base hides a page's head under its bar; the date and the sentence are what the page says first, so they stand in the page itself (the draft)
            var date = words.Heading(_start.Now);
            page.TitleOf(date).WithoutHead();
            page.Add(DayHead.Of(date, _start.Today is { } day ? words.Sentence(day) : null));

            if (_start.Today is null && _start.GoOn.Count == 0 && _start.Subjects.Count == 0 && _start.SharedTotal == 0 && _start.LooseTotal == 0 && _start.Todo.Count == 0 && _start.Test is null)
            {
                page.Add(new EmptyState(Ic.Book, "lib.empty.title", "lib.empty.text", "/devices", "lib.empty_action", Ic.Phone));
                if (!_start.HasTimetable)
                {
                    page.Add(new Card(null, new RowList([new ListRow(new Lead(Ic.Calendar), new T("lib.timetable"), new T("lib.timetable_sub")) { Href = "/settings/timetable" }])) { Flush = true });
                }

                page.Add(SyncLine());
                return;
            }

            // the lessons beside the test on a wide screen, above it on a phone
            var lessons = _start.Today is { Lessons.Count: > 0 } today ? Lessons(today, words) : null;
            var side = new List<IComponent>();
            if (_start.Todo.Count > 0)
            {
                var todo = new TaskWords(words, words.Day(_start.Now));
                side.Add(new Card("task.todo", new RowList([.. _start.Todo.Select(task => (IComponent)new TaskRow(task, todo, _start.Folders, "/"))])) { Action = new LinkButton("/tasks", "task.all") { Mini = true } });
            }

            if (_start.Test is { } next)
            {
                side.Add(TestPanel.Of(next, words));
            }

            var beside = side.Count == 0 ? null : side.Count == 1 ? side[0] : new El(Tag.Div, [.. side]).Class("stack");
            if (lessons is not null && beside is not null)
            {
                // each in a column of its own, so the card of the lessons is not stretched to the height of the tasks beside it
                page.Add(new PanelRow((3, new El(Tag.Div, lessons).Class("stack")), (2, beside)));
            }
            else if ((lessons ?? beside) is { } only)
            {
                page.Add(only);
            }

            if (_start.GoOn.Count > 0)
            {
                page.Add(new MediaRow([.. _start.GoOn.Select(notebook => GoOnTile(notebook, words))]) { TitleKey = "lib.go_on" });
            }

            if (_start.Subjects.Count > 0)
            {
                page.Add(Heading("lib.all_subjects"));
                page.Add(new Shelf("lib.all_subjects", _start.Subjects.Select(SubjectStack.Of)));
            }

            var more = new List<IComponent>();
            if (_start.SharedTotal > 0)
            {
                more.Add(new ListRow(new Lead(Ic.Share), new T("lib.shared"), new Counted("lib.notebooks_n", _start.SharedTotal)) { Href = "/shared" });
            }

            // only loose sheets: the page would be empty, and they are not among the notebooks to go on with
            if (_start.Subjects.Count == 0 && _start.LooseTotal > 0)
            {
                more.Add(new ListRow(new Lead("file"), new T("lib.loose"), new Counted("lib.notebooks_n", _start.LooseTotal)) { Href = "/loose" });
            }

            if (more.Count > 0)
            {
                page.Add(new Card(null, new RowList(more)) { Flush = true });
            }

            page.Add(SyncLine());
        }

        // today's lessons under "Dein Schultag", those of the next school day under its name
        private static Card Lessons(TodayView today, StartWords words)
        {
            var rows = new RowList(today.Lessons.Select(lesson => LessonRow.Of(lesson, words)));
            return today.OtherDay is { } day ? new Card(null, new El(Tag.H2, new Text(words.ComingDay(day))).Class("ct"), rows) : new Card("today.school_day", rows);
        }

        // every card has a second line ("Seite 12 · heute"), so all are equally high
        private static MediaCard GoOnTile(GoOnCard notebook, StartWords words)
        {
            var when = notebook.Changed is { } changed ? words.Since(changed) : words.Get("startdate.today");
            return new(notebook.Title, "/notebooks/" + notebook.Id.ToString("D"))
            {
                Image = CoverTile.Thumb(notebook.Id),
                Shape = MediaShape.Notebook,
                KindIcon = Ic.Book,
                Kind = notebook.Page is { } page ? words.Get("startdate.page", ("n", page.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("when", when)) : when,
            };
        }

        internal static IComponent Heading(string key) => new El(Tag.H2, new T(key)).Class("h2");

        private QuietLine SyncLine() => new(Ic.Refresh, _start.LastSynced is { } at ? new SayAt("lib.synced", "when", at) : new T("lib.not_synced"));
    }

    /// <summary>A text with a count in it (<c>key.one</c> and <c>key.other</c>, I18N-01), written by the page's writer.</summary>
    internal sealed class Counted(string key, int n) : IComponent
    {
        public void Write(ref Html h) => h.Plural(key, n);
    }
}
