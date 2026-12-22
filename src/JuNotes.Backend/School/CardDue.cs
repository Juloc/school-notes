namespace JuNotes.Backend.School
{
    /// <summary>
    /// Whether a flashcard is due, as the iPad counts it (<c>CardSchedule.isDue</c>, clients/ios/JuNotesCore/Sources/JuNotesCore/Learning/Flashcards.swift): all of the day its review falls on,
    /// from the first minute. A card never reviewed has no date: it is new, not due. The web only counts; the schedule itself is worked out on the iPad.
    /// </summary>
    public static class CardDue
    {
        public static bool IsDue(DateTimeOffset? due, DateTimeOffset now, TimeZoneInfo zone) =>
            due is { } at && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime) <= DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
    }
}
