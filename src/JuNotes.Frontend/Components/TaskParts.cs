using System.Globalization;
using Base.Ui;
using JuNotes.Backend.Library;
using JuNotes.Backend.Tasks;

namespace JuNotes.Frontend
{
    /// <summary>The words of a task as strings, for the places base takes one: the day, how long there still is, the kind.</summary>
    internal sealed class TaskWords(StartWords words, DateOnly today)
    {
        public DateOnly Today => today;

        public StartWords Words => words;

        /// <summary>"Mi, 6. Jan".</summary>
        public string Day(DateOnly day) =>
            words.Get(day.Year == today.Year ? "task.day" : "task.day_year",
                [("weekday", words.Get("task.weekday." + Number(((int)day.DayOfWeek + 6) % 7 + 1))), ("day", Number(day.Day)), ("month", words.Get("task.month." + Number(day.Month))), ("year", Number(day.Year))]);

        /// <summary>How long there is still time, in words: "überfällig", "heute", "morgen", "in 3 Tagen", "nächste Woche", "in 3 Wochen".</summary>
        public string Left(DateOnly due) => (due.DayNumber - today.DayNumber) switch
        {
            < 0 => words.Get("task.left.late"),
            0 => words.Get("task.left.today"),
            1 => words.Get("task.left.tomorrow"),
            var days and < 7 => words.Get("task.left.days", ("n", Number(days))),
            < 14 => words.Get("task.left.next_week"),
            var days => words.Get("task.left.weeks", ("n", Number(days / 7))),
        };

        public string Kind(string kind) => words.Get("task.kind." + kind);

        public string Steps(TaskItem task) => words.Get("task.steps_of", ("done", Number(task.StepsDone)), ("total", Number(task.Steps.Count)));

        private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A task as a row: the base's <see cref="TickCell"/> (tick ring, title as the way to the task, a line of the day, time, subject, kind and steps), a bar for the steps and, when asked for, the tag that says how long there is still time.
    /// Parts of the base only; this component places them in a row of a <see cref="RowList"/>.
    /// </summary>
    internal sealed class TaskRow(TaskItem task, TaskWords words, IReadOnlyList<SubjectInfo> folders, string back) : IComponent
    {
        public bool Date { get; init; } = true;
        public bool Subject { get; init; } = true;
        public bool Tag { get; init; } = true;

        /// <summary>For a narrow column (a day of the week, a subject's card): no row padding, and the tag stands under the task instead of beside it.</summary>
        public bool Narrow { get; init; }

        public void Write(ref Html h)
        {
            var late = !task.Done && task.Due < words.Today;
            var meta = new List<TickPart>();
            if (Date)
            {
                meta.Add(new TickPart(words.Day(task.Due), Ic.Calendar, late ? TickPartKind.Late : TickPartKind.Plain));
            }

            if (task.Time is { } time)
            {
                meta.Add(new TickPart(time.ToString("HH:mm", CultureInfo.InvariantCulture), Ic.Clock, TickPartKind.Accent));
            }

            if (Subject && folders.FirstOrDefault(folder => folder.Id == task.Subject) is { } subject)
            {
                meta.Add(new TickPart(subject.Name, Ic.Book));
            }

            meta.Add(new TickPart(words.Kind(task.Kind)));
            if (task.Steps.Count > 0)
            {
                meta.Add(new TickPart(words.Steps(task)));
            }

            h.Open(Base.Ui.Tag.Li);
            if (!Narrow)
            {
                h.Open(Base.Ui.Tag.Div); h.Class("row"u8); h.Class("wrap"u8);
                h.Open(Base.Ui.Tag.Div); h.Class("g"u8);
            }

            var address = "/tasks/" + task.Id.ToString("D");
            new TickCell(task.Title, address, address + "/tick", "task.tick_label")
            {
                Done = task.Done,
                DoneLabelKey = "task.untick_label",
                Tone = late ? TickTone.Danger : default,
                Fields = [("back", back)],
                Meta = [.. meta],
            }.Write(ref h);
            if (task.Steps.Count > 0)
            {
                new Meter(task.StepsDone, task.Steps.Count) { Bare = true }.Write(ref h);
            }

            if (!Narrow)
            {
                h.Close(Base.Ui.Tag.Div);
            }

            if (Tag)
            {
                var days = task.Due.DayNumber - words.Today.DayNumber;
                var badge = task.Done ? Badge.OfText(words.Words.Get("task.left.done"), BadgeKind.Ok)
                    : Badge.OfText(words.Left(task.Due), days <= 0 ? BadgeKind.Danger : days <= 2 ? BadgeKind.Gone : days <= 7 ? BadgeKind.Info : BadgeKind.Neutral);
                if (Narrow)
                {
                    h.Open(Base.Ui.Tag.Div); badge.Write(ref h); h.Close(Base.Ui.Tag.Div);
                }
                else
                {
                    badge.Write(ref h);
                }
            }

            if (!Narrow)
            {
                h.Close(Base.Ui.Tag.Div);
            }

            h.Close(Base.Ui.Tag.Li);
        }
    }

    /// <summary>A step of a task with its tick.</summary>
    internal sealed class StepRow(Guid task, TaskStep step) : IComponent
    {
        public void Write(ref Html h)
        {
            // the row is the list item itself: the base hides every div.done (a rule of its approval sheet)
            h.Open(Tag.Li); h.Class("row"u8); if (step.Done) h.Class("done"u8);
            TickButton.Write(ref h, "/tasks/" + task.ToString("D") + "/step", step.Done, step.Done ? "task.untick_label" : "task.tick_label",
                labelValues: [("title", step.Text)], fields: [("step", step.Id.ToString("D"))]);
            h.Open(Tag.Div); h.Class("g"u8);
            h.Open(Tag.Span); h.Class("rn"u8); h.Text(step.Text); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Close(Tag.Li);
        }
    }

    /// <summary>
    /// The base's scripts of the task dialog, asked for by the pages that open it over themselves: the base's dialog host takes the card out of the fetched page but loads none of the scripts that card needs, so without this the date field,
    /// the lists and the step lines of an opened dialog stay plain. Writes nothing.
    /// </summary>
    internal sealed class TaskDialogScripts : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("c/DatePicker.js");
            h.Use("c/Dropdown.js");
            h.Use("c/LineEditor.js");
        }
    }
}
