using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend
{
    /// <summary>"Test today", "tomorrow", "in 17 days".</summary>
    internal sealed class TestDays(int days) : IComponent
    {
        public void Write(ref Html h)
        {
            if (days <= 1)
            {
                h.T(days == 0 ? "today.test_today" : "today.test_tomorrow");
                return;
            }

            h.Plural("today.test_in", days);
        }
    }

    /// <summary>The second line of a lesson: what it is now ("Now · until 10:15"), its day when it is not today, and the room. Times are the school's.</summary>
    internal sealed class LessonLine(string key, DateTimeOffset at, string? location, TodayView today) : IComponent
    {
        public void Write(ref Html h)
        {
            var local = TimeZoneInfo.ConvertTime(at, today.Zone);
            h.T(key, ("time", local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
            if (DateOnly.FromDateTime(local.DateTime) is var day && day != today.Day)
            {
                h.Text(" · ");
                h.ShortDate(day);
            }

            if (!string.IsNullOrWhiteSpace(location))
            {
                h.Text(" · ");
                h.Text(location);
            }
        }
    }

    /// <summary>The second line of a subject: the number of its notebooks and the day one was last changed.</summary>
    internal sealed class SubjectLine(SubjectCard subject) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Plural("lib.notebooks_n", subject.Notebooks);
            if (subject.Changed is { } changed)
            {
                h.Text(" · ");
                h.DayName(changed);
            }
        }
    }
}
