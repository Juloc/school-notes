namespace JuNotes.Backend.School
{
    /// <summary>What a fetch asks for: all four, the timetable and the messages of the day, or the timetable only.</summary>
    public enum FetchKind { All, Morning, Week }

    /// <summary>
    /// When the server asks Untis, rarely (docs/ARCHITECTURE.md 8). Pure: the moment, the school days and the last fetch are passed in; the clock times are the school's.
    /// <list type="bullet">
    /// <item>the evening before a school day at about 19:30: all four;</item>
    /// <item>on a school morning at about 6:30: the timetable and the messages of the day;</item>
    /// <item>while no day of the coming week is a school day: once a week, the timetable only.</item>
    /// </list>
    /// A school day is a day the timetable has a lesson on. Each person has a shift of up to ten minutes, so not everybody asks in the same second.
    /// </summary>
    public static class UntisPlan
    {
        public static readonly TimeOnly Evening = new(19, 30);
        public static readonly TimeOnly Morning = new(6, 30);
        public static readonly TimeSpan MaxShift = TimeSpan.FromMinutes(10);

        /// <summary>The wait after the first, second and third failure; after that only the planned times.</summary>
        private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)];

        private const int Ahead = 16;

        public static DateOnly DayOf(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

        public static (DateTimeOffset At, FetchKind Kind) Next(DateTimeOffset after, IReadOnlySet<DateOnly> schoolDays, DateTimeOffset? lastSuccess, TimeSpan shift, TimeZoneInfo zone)
        {
            var today = DayOf(after, zone);
            var found = new List<(DateTimeOffset At, FetchKind Kind)>();
            for (var i = 0; i <= Ahead; i++)
            {
                var day = today.AddDays(i);
                if (schoolDays.Contains(day) && At(day, Morning) is var morning && morning > after)
                {
                    found.Add((morning, FetchKind.Morning));
                }

                if (schoolDays.Contains(day.AddDays(1)) && At(day, Evening) is var evening && evening > after)
                {
                    found.Add((evening, FetchKind.All));
                }
            }

            // the look of the week: a week after the last fetch (an hour less, so that the same evening counts), and only if no day of the week after it is a school day
            var due = lastSuccess is { } last ? last.AddDays(7).AddHours(-1) : after;
            var from = DayOf(due > after ? due : after, zone);
            var week = At(from, Evening) is var first && first > after && first >= due ? from : from.AddDays(1);
            if (!Enumerable.Range(1, 7).Any(i => schoolDays.Contains(week.AddDays(i))))
            {
                found.Add((At(week, Evening), FetchKind.Week));
            }

            // never empty: where the look of the week is left out, a school day lies close enough to give an evening above
            return found.MinBy(item => item.At);

            DateTimeOffset At(DateOnly day, TimeOnly clock)
            {
                var local = day.ToDateTime(clock) + shift;
                return new DateTimeOffset(local, zone.GetUtcOffset(local));
            }
        }

        /// <summary>After the <paramref name="failures"/>th failure in a row: again after 15, 30, 60 minutes (or at the planned time if that comes first), then only at the planned times.</summary>
        public static (DateTimeOffset At, FetchKind Kind) AfterFailure(int failures, FetchKind failed, DateTimeOffset now, (DateTimeOffset At, FetchKind Kind) planned) =>
            failures >= 1 && failures <= Backoff.Length && now + Backoff[failures - 1] < planned.At ? (now + Backoff[failures - 1], failed) : planned;
    }
}
