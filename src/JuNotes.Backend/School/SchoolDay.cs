namespace JuNotes.Backend.School
{
    /// <summary>A lesson at a moment: over, running, still to come, or cancelled (whatever the time).</summary>
    public enum LessonState { Past, Now, Later, Off }

    /// <summary>Where the day stands, for the one sentence of the start page.</summary>
    public enum DayPhase { NoLesson, Weekend, AllOff, Before, Lesson, Break, Over }

    /// <summary>
    /// The school day at a moment: its lessons in order (<see cref="Timetable.Lessons"/>, single periods of one block put together), the one running, the next that takes place today, the cancelled ones that have not passed
    /// and, once nothing of today is left (or there was nothing), the lessons of the next school day (<c>Coming</c>). The moment is passed in; the day is the
    /// calendar day of the school's zone. Web only: the iPad has no start page like it.
    /// </summary>
    public sealed record SchoolDay(DayPhase Phase, IReadOnlyList<(StoredEvent Event, LessonState State)> Lessons, StoredEvent? Now, StoredEvent? Next, IReadOnlyList<StoredEvent> OffAhead,
        IReadOnlyList<(StoredEvent Event, LessonState State)> Coming)
    {
        /// <summary>The longest pause between two single periods that still are one block; the breaks between blocks are longer.</summary>
        private static readonly TimeSpan WithinBlock = TimeSpan.FromMinutes(10);

        /// <summary>Periods of the same subject and room that follow each other (and are all cancelled or all not) as one entry, from the start of the first to the end of the last.</summary>
        public static IReadOnlyList<StoredEvent> Blocks(IReadOnlyList<StoredEvent> periods)
        {
            var result = new List<StoredEvent>(periods.Count);
            foreach (var period in periods)
            {
                if (result.Count > 0 && result[^1] is var last && last.Summary == period.Summary && last.Location == period.Location && last.Cancelled == period.Cancelled && period.Start - last.End <= WithinBlock)
                {
                    result[^1] = last with { End = period.End > last.End ? period.End : last.End };
                }
                else
                {
                    result.Add(period);
                }
            }

            return result;
        }

        public static LessonState StateOf(StoredEvent item, DateTimeOffset now) =>
            item.Cancelled ? LessonState.Off : item.End <= now ? LessonState.Past : item.Start <= now ? LessonState.Now : LessonState.Later;

        public static SchoolDay Of(Timetable timetable, DateTimeOffset now)
        {
            var lessons = Blocks(timetable.Lessons(now)).Select(item => (Event: item, State: StateOf(item, now))).ToList();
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

            var coming = lessons.All(lesson => lesson.Event.End <= now) ? Blocks(timetable.NextLessonDay(now)).Select(item => (Event: item, State: StateOf(item, now))).ToList() : [];
            return new SchoolDay(phase, lessons, running, next, offAhead, coming);
        }
    }
}
