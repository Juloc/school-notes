using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Tasks
{
    /// <summary>
    /// What the tasks ask of the timetable: the day a new task is offered first ("bis zur nächsten Stunde" of its subject, else in a week) and the times lessons start. The timetable is the caller's own
    /// (<see cref="SchoolStore.EventsAsync"/>), the rule of the start page; nobody else's lessons are read, and nothing of an event but its day and time leaves this class.
    /// </summary>
    internal sealed class TaskPlans(SchoolStore school, SchoolOptions options, OwnerDirectory owners, TimeProvider time)
    {
        /// <summary>How far ahead the next lesson of a subject is looked for.</summary>
        public const int Days = 60;

        /// <summary>The day offered when the subject has no lesson to come.</summary>
        public const int Fallback = 7;

        public TimeZoneInfo Zone => options.Zone;

        public DateTimeOffset Now => time.GetUtcNow();

        public DateOnly Today => TaskDates.Today(Now, Zone);

        /// <summary>For each subject of the person the day of its next lesson; empty without a timetable.</summary>
        public async Task<IReadOnlyDictionary<Guid, DateOnly>> NextLessonsAsync(Caller caller, IReadOnlyList<SubjectInfo> folders, CancellationToken ct)
        {
            var subjects = folders.Where(folder => folder.IsSubject).ToList();
            return subjects.Count == 0
                ? new Dictionary<Guid, DateOnly>()
                : new Timetable(await EventsAsync(caller, Days, ct), Zone).NextLessonDays(subjects, Now);
        }

        /// <summary>The times lessons of the coming two weeks start; empty without a timetable.</summary>
        public async Task<IReadOnlyList<TimeOnly>> LessonStartsAsync(Caller caller, CancellationToken ct)
        {
            var events = await EventsAsync(caller, 14, ct);
            return [.. events.Where(item => !item.AllDay && !item.Cancelled).Select(item => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.Start, Zone).DateTime)).Distinct().Order()];
        }

        /// <summary>The day offered first for a task of this subject.</summary>
        public async Task<DateOnly> DefaultDueAsync(Caller caller, Guid? subject, IReadOnlyList<SubjectInfo> folders, CancellationToken ct) =>
            subject is { } id && (await NextLessonsAsync(caller, folders, ct)).TryGetValue(id, out var day) ? day : Today.AddDays(Fallback);

        private async Task<IReadOnlyList<StoredEvent>> EventsAsync(Caller caller, int days, CancellationToken ct)
        {
            // the feed of the installation is the person's the shared token is written down for: written down first, as on the start page
            await owners.EnsureClaimedAsync(ct);
            return await school.EventsAsync(caller.UserId, Now, Now.AddDays(days), ct);
        }
    }
}
