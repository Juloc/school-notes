using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>
    /// The start page shows today first (the owner-approved draft): the lesson now and next with today's cancellations, the cards due and the next test, the notebooks edited last, the subjects, and rows that lead to the
    /// notebooks without a subject and the shared ones; the sync state is one line at the foot. Only their own rows and live shares, and the timetable only for a person with a subject (ReadLibrary).
    /// Read only; works without script (PAGE-01). The now card stands before the numbers in the source, so a phone reads it first; on a wide screen the numbers stand beside it (MainSide).
    /// </summary>
    // Budget: one service call; it is an Execute service (it goes through the app's old readers, which open their own connection), so PERF-02 asks the page to say so.
    [Page("/", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]
    internal sealed class LibraryPage(ReadLibrary read) : Page
    {
        private LibraryStart _start = new([], [], 0, 0, null, null, 0);

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new Base.Service.None());
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _start = result.Value;
        }

        public override void Define(PageBody page)
        {
            page.Title("today.title");
            page.Add(new ActionBar(null, null,
                new LinkButton("/search", "nav.search", ButtonKind.Primary) { IconName = Ic.Search },
                new LinkButton("/devices", "lib.devices", ButtonKind.Quiet) { IconName = Ic.Phone }));
            if (_start.Recent.Count == 0 && _start.Subjects.Count == 0 && _start.SharedTotal == 0)
            {
                page.Add(new EmptyState(Ic.Book, "lib.empty.title", "lib.empty.text", "/devices", "lib.empty_action", Ic.Phone));
                page.Add(SyncLine());
                return;
            }

            var numbers = Numbers();
            if (NowCard() is { } now)
            {
                page.Add(new MainSide([now], [numbers]));
            }
            else
            {
                page.Add(numbers);
            }

            var main = new List<IComponent>();
            if (_start.Recent.Count > 0)
            {
                main.Add(new MediaRow([.. _start.Recent.Select(RecentTile)]) { TitleKey = "lib.recent" });
            }

            if (_start.Subjects.Count > 0)
            {
                main.Add(new Card("lib.subjects", new RowList(_start.Subjects.Select(SubjectRow))));
            }

            var more = new List<IComponent>();
            if (_start.LooseTotal > 0)
            {
                more.Add(new ListRow(new Lead(Ic.Book), new T("lib.loose"), new Counted("lib.notebooks_n", _start.LooseTotal)) { Href = "/loose" });
            }

            if (_start.SharedTotal > 0)
            {
                more.Add(new ListRow(new Lead(Ic.Share), new T("lib.shared"), new Counted("lib.notebooks_n", _start.SharedTotal)) { Href = "/shared" });
            }

            page.Add(new MainSide([.. main], more.Count > 0 ? [new Card(null, new RowList(more)) { Flush = true }] : []));
            page.Add(SyncLine());
        }

        // Cards due (always) and the next test (when the timetable shows one).
        private Card Numbers()
        {
            var items = new List<TrioItem> { new(new Number(_start.CardsDue), new T("today.cards_due")) };
            if (_start.Today is { NextTest: { } test } today)
            {
                items.Add(new TrioItem(new SchoolDay(test.Start, today.Zone), new TestLabel(test), SubjectHref(test.SubjectId)));
            }

            return new Card(null, new NumberTrio([.. items]), new QuietLine(Ic.Info, new T("today.cards_ipad")));
        }

        // No timetable, or nothing left of it: no card.
        private Card? NowCard()
        {
            if (_start.Today is not { } today || (today.Now is null && today.Next is null && today.Cancelled.Count == 0))
            {
                return null;
            }

            var rows = new List<IComponent>();
            if (today.Now is { } running)
            {
                rows.Add(new ListRow(new Lead(Ic.Clock, "c"), new Text(running.Title), new LessonLine("today.now_until", running.End, running.Location, today)) { Href = SubjectHref(running.SubjectId) });
            }

            if (today.Next is { } next)
            {
                var key = today.Now is null ? "today.next" : "today.after";
                rows.Add(new ListRow(new Lead(today.Now is null ? Ic.Clock : Ic.Right), new Text(next.Title), new LessonLine(key, next.Start, next.Location, today)) { Href = SubjectHref(next.SubjectId) });
            }

            rows.AddRange(today.Cancelled.Select(lesson => new ListRow(new Lead(Ic.X), new Text(lesson.Title), new LessonLine("today.at", lesson.Start, null, today), new StateTag("warn") { TextKey = "today.cancelled", Fixed = false })
            {
                Href = SubjectHref(lesson.SubjectId),
            }));
            return new Card(null, new RowList(rows)) { Flush = true };
        }

        // A locked notebook (the Face ID lock of the iPad) shows its title and a lock, no picture of its cover.
        private static MediaCard RecentTile(RecentCard recent) => new(recent.Notebook.Title, "/notebooks/" + recent.Notebook.Id.ToString("D"))
        {
            Image = recent.Notebook.Locked ? null : CoverTile.Thumb(recent.Notebook.Id),
            Shape = MediaShape.Notebook,
            KindIcon = recent.Notebook.Locked ? Ic.Lock : Ic.Book,
            Kind = recent.SubjectName,
        };

        private static ListRow SubjectRow(SubjectCard subject) => new(new Lead(subject.IsSubject ? Ic.Book : Ic.Folder, "f"), new Text(subject.Name), new SubjectLine(subject),
            subject.TestInDays is { } days ? [Badge.Of(new TestDays(days), BadgeKind.Wait)] : [])
        {
            Href = "/subjects/" + subject.Id.ToString("D"),
        };

        private static string? SubjectHref(Guid? subject) => subject is { } id ? "/subjects/" + id.ToString("D") : null;

        internal static IComponent Heading(string key) => new El(Tag.H2, new T(key)).Class("h2");

        private QuietLine SyncLine() => new(Ic.Refresh, _start.LastSynced is { } at ? new SayAt("lib.synced", "when", at) : new T("lib.not_synced"));
    }

    /// <summary>A text with a count in it (<c>key.one</c> and <c>key.other</c>, I18N-01), written by the page's writer.</summary>
    internal sealed class Counted(string key, int n) : IComponent
    {
        public void Write(ref Html h) => h.Plural(key, n);
    }
}
