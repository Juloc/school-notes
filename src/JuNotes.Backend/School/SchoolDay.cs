namespace JuNotes.Backend.School
{
    /// <summary>A lesson at a moment: over, running, still to come, or cancelled (whatever the time).</summary>
    public enum LessonState { Past, Now, Later, Off }

    /// <summary>Where the day stands, for the one sentence of the start page.</summary>
    public enum DayPhase { NoLesson, Weekend, AllOff, Before, Lesson, Break, Over }

    /// <summary>
    /// The school day at a moment: its lessons in order (<see cref="Timetable.Lessons"/>), the one running, the next that takes place today, and the cancelled ones that have not passed. The moment is passed in; the day is the
    /// calendar day of the school's zone. Web only: the iPad has no start page like it.
    /// </summary>
    public sealed record SchoolDay(DayPhase Phase, IReadOnlyList<(StoredEvent Event, LessonState State)> Lessons, StoredEvent? Now, StoredEvent? Next, IReadOnlyList<StoredEvent> OffAhead)
    {
        public static LessonState StateOf(StoredEvent item, DateTimeOffset now) =>
            item.Cancelled ? LessonState.Off : item.End <= now ? LessonState.Past : item.Start <= now ? LessonState.Now : LessonState.Later;

        public static SchoolDay Of(Timetable timetable, DateTimeOffset now)
        {
            var lessons = timetable.Lessons(now).Select(item => (Event: item, State: StateOf(item, now))).ToList();
            var running = lessons.FirstOrDefault(lesson => lesson.State == LessonState.Now).Event;
            var next = lessons.FirstOrDefault(lesson => lesson.State == LessonState.Later).Event;
            var offAhead = lessons.Where(lesson => lesson.State == LessonState.Off && lesson.Event.End > now).Select(lesson => lesson.Event).ToList();

            DayPhase phase;
            if (lessons.Count == 0)
            {
                phase = timetable.DayOf(now).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? DayPhase.Weekend : DayPhase.NoLesson;
            }
            else if (lessons.All(lesson => lesson.State == LessonState.Off))
            {
                phase = DayPhase.AllOff;
            }
            else if (running is not null)
            {
                phase = DayPhase.Lesson;
            }
            else if (next is null)
            {
                phase = DayPhase.Over;
            }
            else
            {
                phase = lessons.Any(lesson => lesson.State == LessonState.Past) ? DayPhase.Break : DayPhase.Before;
            }

            return new SchoolDay(phase, lessons, running, next, offAhead);
        }
    }
}
