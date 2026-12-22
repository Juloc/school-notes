namespace JuNotes.Backend.School
{
    /// <summary>The periods of Untis as the events the app has (<see cref="IcsEvent"/>): lessons and exams, with what changed. Pure.</summary>
    public static class UntisEvents
    {
        public const string Source = "untis";

        public const string RoomChanged = "room";
        public const string Substituted = "substitution";
        public const string Extra = "extra";

        public static DateTimeOffset At(DateTime local, TimeZoneInfo zone) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone.GetUtcOffset(local));

        public static IReadOnlyList<IcsEvent> From(IReadOnlyList<UntisPeriod> periods, UntisNames names, TimeZoneInfo zone) =>
            [.. periods.Where(IsLesson).Select(period => Event(period, names, zone)).OrderBy(item => item.Start).ThenBy(item => item.Summary, StringComparer.Ordinal)];

        // Breaks and office hours are not lessons.
        private static bool IsLesson(UntisPeriod period) => !period.States.Any(state => state is "BREAK_SUPERVISION" or "OFFICE_HOUR" or "OFFICE_HOUR_REGISTRATION");

        private static IcsEvent Event(UntisPeriod period, UntisNames names, TimeZoneInfo zone)
        {
            var subjects = period.Subjects.Select(id => names.Subjects.GetValueOrDefault(id)).OfType<UntisName>().ToList();
            var rooms = period.Rooms.Select(id => names.Rooms.GetValueOrDefault(id)).OfType<UntisName>().Take(3).ToList();
            var subject = subjects.Count > 0 ? subjects[0].Long : period.Lesson ?? "Unterricht";
            var cancelled = period.States.Contains("CANCELLED");

            string? change = null;
            string? words = null;
            if (!cancelled)
            {
                if (period.ReplacedRooms.Count > 0)
                {
                    change = RoomChanged;
                    var before = string.Join(", ", period.ReplacedRooms.Select(id => names.Rooms.GetValueOrDefault(id)?.Short).OfType<string>());
                    words = before.Length == 0 ? "Raum geändert" : "Raum geändert (statt " + before + ")";
                }
                else if (period.States.Contains("IRREGULAR"))
                {
                    // nothing was replaced: the lesson is on top of the plan (a reading of the answer that only the real service can confirm)
                    change = period.OtherReplaced ? Substituted : Extra;
                    words = period.OtherReplaced ? "Vertretung" : "Zusätzliche Stunde";
                }
            }

            var notes = new[] { words, period.Substitution, period.Info, period.ExamName }.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            var room = rooms.Count == 0 ? null : string.Join(", ", rooms.Select(item => item.Short));
            return new IcsEvent("untis-" + period.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), At(period.Start, zone), At(period.End, zone),
                period.Exam ? "Klassenarbeit " + subject : subject, room, notes.Count == 0 ? null : string.Join(" · ", notes), cancelled, false)
            {
                Code = subjects.Count > 0 ? subjects[0].Short : null,
                RoomName = rooms.Count == 0 ? null : string.Join(", ", rooms.Select(item => item.Long)),
                Change = change,
            };
        }
    }
}
