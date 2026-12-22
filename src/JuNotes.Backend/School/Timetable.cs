using JuNotes.Backend.Library;

namespace JuNotes.Backend.School
{
    /// <summary>
    /// The timetable and everything the school plans, with the questions asked of it: what is on now, what is next, what is cancelled, which tests are coming. The same answers as the iPad's
    /// <c>Timetable</c> and <c>Cockpit</c> (clients/ios/JuNotesCore/Sources/JuNotesCore/School); a change there is made here too. Days are the calendar days of the school's zone
    /// (<see cref="SchoolOptions.Zone"/>); the moment is passed in by the caller.
    /// </summary>
    public sealed class Timetable(IEnumerable<StoredEvent> events, TimeZoneInfo zone)
    {
        // Words that make an entry a test. Schools write them in the title or the description.
        private static readonly string[] ExamPrefixes = ["klassenarbeit", "klausur", "schulaufgabe", "lernzielkontrolle", "prüfung", "pruefung", "kursarbeit", "extemporale", "klarbeit"];
        // Short words that only count when they stand alone ("Test", not "Kontest").
        private static readonly string[] ExamWords = ["test", "ex", "lek"];

        private readonly List<StoredEvent> ordered = [.. events.OrderBy(item => item.Start).ThenBy(item => item.Summary, StringComparer.Ordinal)];

        public DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

        public static bool IsExam(StoredEvent item)
        {
            var text = (item.Summary + " " + (item.Description ?? string.Empty)).ToLowerInvariant();
            var words = new string([.. text.Select(c => char.IsLetter(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return words.Any(word => ExamWords.Contains(word) || ExamPrefixes.Any(prefix => word.StartsWith(prefix, StringComparison.Ordinal)));
        }

        /// <summary>The lessons on the day of <paramref name="at"/>, in order, the cancelled ones too. Holidays and all-day entries are not lessons.</summary>
        public IReadOnlyList<StoredEvent> Lessons(DateTimeOffset at) => [.. ordered.Where(item => !item.AllDay && DayOf(item.Start) == DayOf(at))];

        /// <summary>The lessons of the first day after the day of <paramref name="at"/> that has any; empty when none is planned. Web only.</summary>
        public IReadOnlyList<StoredEvent> NextLessonDay(DateTimeOffset at) =>
            ordered.FirstOrDefault(item => !item.AllDay && DayOf(item.Start) > DayOf(at)) is { } first ? Lessons(first.Start) : [];

        /// <summary>
        /// For each of the subjects the first day after the day of <paramref name="at"/> that has a lesson of it which takes place (matched by <see cref="SubjectMatcher"/>: the lesson's title, else its short code). Web only.
        /// </summary>
        public IReadOnlyDictionary<Guid, DateOnly> NextLessonDays(IReadOnlyList<SubjectInfo> subjects, DateTimeOffset at)
        {
            var result = new Dictionary<Guid, DateOnly>();
            var matched = new Dictionary<(string, string?), Guid?>();
            foreach (var item in ordered.Where(item => !item.AllDay && !item.Cancelled && DayOf(item.Start) > DayOf(at)))
            {
                if (!matched.TryGetValue((item.Summary, item.Code), out var subject))
                {
                    matched[(item.Summary, item.Code)] = subject = SubjectMatcher.Match(item, subjects)?.Id;
                }

                if (subject is { } id)
                {
                    result.TryAdd(id, DayOf(item.Start));
                }
            }

            return result;
        }

        /// <summary>The lesson running at <paramref name="at"/>, if it has not been cancelled.</summary>
        public StoredEvent? Current(DateTimeOffset at) => ordered.FirstOrDefault(item => !item.AllDay && !item.Cancelled && item.Start <= at && at < item.End);

        /// <summary>The next lesson that still takes place, today or later.</summary>
        public StoredEvent? Next(DateTimeOffset after) => ordered.FirstOrDefault(item => !item.AllDay && !item.Cancelled && item.Start > after);

        public IReadOnlyList<StoredEvent> CancelledOn(DateTimeOffset at) => [.. Lessons(at).Where(item => item.Cancelled)];

        /// <summary>The tests from <paramref name="from"/> on, within <paramref name="days"/> days. The same title on the same day counts once.</summary>
        public IReadOnlyList<StoredEvent> UpcomingExams(DateTimeOffset from, int days)
        {
            var limit = DayOf(from).AddDays(days);
            var seen = new HashSet<(string, DateOnly)>();
            return [.. ordered.Where(item => IsExam(item) && !item.Cancelled && item.End >= from && DayOf(item.Start) < limit && seen.Add((item.Summary, DayOf(item.Start))))];
        }
    }
}
