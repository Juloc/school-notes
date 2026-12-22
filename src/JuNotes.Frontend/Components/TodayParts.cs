using System.Globalization;
using System.Net;
using System.Text;
using Base.Ui;
using JuNotes.Backend.School;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend
{
    /// <summary>
    /// The words of the start page as strings, for the places base takes a string (the heading, the second line of a media card): texts of the person's language with data put in (encoded once, when written), and dates
    /// in words in the school's zone.
    /// </summary>
    internal sealed class StartWords(TextSet texts, DateTimeOffset now, TimeZoneInfo zone)
    {
        public string Get(string key, params (string Name, string Value)[] values)
        {
            var text = WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.Get(key)));
            // one pass, so that a name with braces in it is never filled in again
            var result = new StringBuilder(text.Length);
            var at = 0;
            while (at < text.Length)
            {
                var open = text.IndexOf('{', at);
                var close = open < 0 ? -1 : text.IndexOf('}', open);
                if (close < 0)
                {
                    break;
                }

                var name = text[(open + 1)..close];
                result.Append(text, at, open - at).Append(values.First(value => value.Name == name).Value);
                at = close + 1;
            }

            return result.Append(text, at, text.Length - at).ToString();
        }

        public DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

        /// <summary>"08:00".</summary>
        public string Time(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture);

        /// <summary>"Dienstag, 22. Dezember".</summary>
        public string Heading(DateTimeOffset at) => Heading(Day(at));

        private string Heading(DateOnly day) => Get("startdate.heading", ("weekday", Weekday(day)), ("day", Number(day.Day)), ("month", Month(day)));

        /// <summary>The heading of the lessons of another day: "Morgen", else "Mittwoch, 13. Januar".</summary>
        public string ComingDay(DateTimeOffset at) => Day(at).DayNumber == Day(now).DayNumber + 1 ? Get("today.tomorrow") : Heading(at);

        /// <summary>"Freitag, 8. Januar, 9:00 Uhr".</summary>
        public string TestAt(DateTimeOffset at, bool withTime = true) => !withTime ? Heading(at) : Get("today.test_at", ("date", Heading(at)), ("time", TimeZoneInfo.ConvertTime(at, zone).ToString("H:mm", CultureInfo.InvariantCulture)));

        /// <summary>A day that has been: "heute", "gestern", the weekday within the last week, else "16. Dezember" (with the year when it is another one).</summary>
        public string Since(DateTimeOffset at)
        {
            var (day, today) = (Day(at), Day(now));
            var ago = today.DayNumber - day.DayNumber;
            return ago switch
            {
                <= 0 => Get("startdate.today"),
                1 => Get("startdate.yesterday"),
                < 7 => Weekday(day),
                _ => Get(day.Year == today.Year ? "startdate.short" : "startdate.short_year", day.Year == today.Year ? [("day", Number(day.Day)), ("month", Month(day))] : [("day", Number(day.Day)), ("month", Month(day)), ("year", Number(day.Year))]),
            };
        }

        private string Weekday(DateOnly day) => Get("startdate.weekday." + Number(((int)day.DayOfWeek + 6) % 7 + 1));

        private string Month(DateOnly day) => Get("startdate.month." + Number(day.Month));

        private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

        /// <summary>The one sentence under the date: what is on now and next, and what of today is still to be cancelled.</summary>
        public string Sentence(TodayView today)
        {
            var off = today.OffAhead.Select(lesson => lesson.Title).Distinct().ToList();
            var gone = off.Count switch
            {
                0 => null,
                1 => Get("schoolday.off_one", ("a", off[0])),
                _ => Get("schoolday.off_many", ("a", Get("schoolday.and", ("a", string.Join(", ", off[..^1])), ("b", off[^1])))),
            };
            var alone = gone is null ? "" : " " + Get("schoolday.off_alone", ("off", gone));
            return today.Phase switch
            {
                DayPhase.Weekend => Get("schoolday.weekend"),
                DayPhase.NoLesson => Get("schoolday.none"),
                DayPhase.AllOff => Get("schoolday.all_off"),
                DayPhase.Over => Get("schoolday.over"),
                DayPhase.Before => Get("schoolday.before", ("time", Time(today.Next!.Start)), ("next", today.Next.Title)) + alone,
                DayPhase.Break => Get("schoolday.break", ("time", Time(today.Next!.Start)), ("next", today.Next.Title)) + alone,
                _ when today.Next is null => Get("schoolday.last", ("now", today.Now!.Title)) + alone,
                _ => Get("schoolday.now", ("now", today.Now!.Title)) + " " + (gone is null ? Get("schoolday.then", ("next", today.Next.Title)) : Get("schoolday.then_off", ("next", today.Next.Title), ("off", gone))),
            };
        }
    }

    /// <summary>
    /// A lesson of today as a row that leads to its notebook (else its subject, else nowhere). Stand-in for base's ListRow.State (Now, Past, Off) and CoverThumb, which come with the next lift: until then the state is
    /// an icon and words and the lead an icon. This is the one place to swap.
    /// </summary>
    internal static class LessonRow
    {
        public static ListRow Of(LessonCard lesson, StartWords words)
        {
            var lead = lesson.State switch
            {
                LessonState.Past => new Lead(Ic.CheckCircle),
                LessonState.Now => new Lead(Ic.Clock, "c"),
                LessonState.Off => new Lead(Ic.X, "d"),
                _ => new Lead(Ic.Clock),
            };
            var parts = new List<string>();
            switch (lesson.State)
            {
                case LessonState.Past: parts.Add(words.Get("today.over")); break;
                case LessonState.Now: parts.Add(words.Get("today.until", ("time", words.Time(lesson.End)))); break;
                case LessonState.Off: parts.Add(words.Get("today.off")); break;
                default: break;
            }

            if (lesson.State != LessonState.Off && !string.IsNullOrWhiteSpace(lesson.Location))
            {
                parts.Add(lesson.Location);
            }

            if (lesson.Notebook is { } notebook)
            {
                parts.Add(notebook.Title);
            }

            IComponent[] end = lesson.State switch
            {
                LessonState.Now => [new StateTag("waiting") { TextKey = "today.now" }],
                LessonState.Off => [new StateTag("warn") { TextKey = "today.cancelled" }],
                _ => [],
            };
            var href = lesson.Notebook is { } open ? "/notebooks/" + open.Id.ToString("D") : lesson.SubjectId is { } subject ? "/subjects/" + subject.ToString("D") : null;
            return new ListRow(lead, new Text(words.Time(lesson.Start) + "  " + lesson.Title), parts.Count == 0 ? null : new Text(string.Join(" · ", parts)), end) { Href = href };
        }
    }

    /// <summary>The date as the heading of the page, with the sentence about the day under it.</summary>
    internal static class DayHead
    {
        public static IComponent Of(string date, string? sentence)
        {
            var head = new El(Tag.Div, new El(Tag.H1, new Text(date)).Class("page-title")).Class("stack").Class("s");
            return sentence is null ? head : head.Add(new El(Tag.P, new Text(sentence)).Class("muted"));
        }
    }

    /// <summary>
    /// The big "17 Tage" of the next test with its name and date. Stand-in for base's CountTile, which comes with the next lift: one number box with its icon. This is the one place to swap.
    /// </summary>
    internal static class TestCount
    {
        public static IComponent Of(TestCard test, StartWords words)
        {
            var count = test.DaysLeft switch
            {
                0 => words.Get("today.today"),
                1 => words.Get("today.tomorrow"),
                var days => words.Get("today.in_days", ("n", days.ToString(CultureInfo.InvariantCulture))),
            };
            var href = test.SubjectId is { } subject ? "/subjects/" + subject.ToString("D") : null;
            return new NumberStrip("today.next_test", new NumberBox(Ic.Calendar, count, "today.next_test", href) { LabelText = test.Title, Sub = words.TestAt(test.Start, test.HasTime), ShowIcon = true }) { Many = true, Raised = true };
        }
    }

    /// <summary>
    /// The next test with what to learn for it: how long it is, its name and date, the notebook of its subject and the flashcards due there (they are turned over on the iPad; the web has no page for them, so no link).
    /// The lead of the notebook row is the place for base's CoverThumb.
    /// </summary>
    internal static class TestPanel
    {
        public static Card Of(TestCard test, StartWords words)
        {
            var parts = new List<IComponent> { TestCount.Of(test, words) };
            var learn = new List<IComponent>();
            if (test.Notebook is { } notebook)
            {
                learn.Add(new ListRow(new Lead(Ic.Book, "f"), new Text(notebook.Title), new Pages(notebook.Pages)) { Href = "/notebooks/" + notebook.Id.ToString("D") });
            }

            if (test.CardsDue > 0)
            {
                learn.Add(new ListRow(new Lead(Ic.Bookmark, "c"), new Cards(test.CardsDue), new T("today.cards_where")));
            }

            if (learn.Count > 0)
            {
                parts.Add(new El(Tag.P, new T("today.learn")).Class("muted"));
                parts.Add(new RowList(learn));
            }

            return new Card("today.next_test", [.. parts]);
        }

        private sealed class Pages(int n) : IComponent
        {
            public void Write(ref Html h) => h.Plural("lib.pages", n);
        }

        private sealed class Cards(int n) : IComponent
        {
            public void Write(ref Html h) => h.Plural("today.cards", n);
        }
    }

    /// <summary>
    /// A subject as a tile with a cover. Stand-in for base's stack of CoverThumbs, which comes with the next lift: the tile shows the first of the covers (a folder when there is none). This is the one place to swap.
    /// </summary>
    internal static class SubjectStack
    {
        public static FileTile Of(SubjectCard subject) => new(subject.Name)
        {
            Thumb = subject.Covers.Count > 0 ? CoverTile.Thumb(subject.Covers[0]) : null,
            Folder = subject.Covers.Count == 0,
            Href = "/subjects/" + subject.Id.ToString("D"),
            MetaPart = new SubjectMeta(subject.Notebooks),
        };
    }
}
