using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Tasks
{
    /// <summary>
    /// What the tasks ask of the timetable: the day a new task is offered first ("bis zur nächsten Stunde" of its subject, else in a week) and the times lessons start. The timetable belongs to the installation and is read
    /// only for those who get it through /api/v1/school (an administrator and the person the shared token was written down for), the rule of the start page.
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

        public async Task<bool> MayReadTimetableAsync(Caller caller, CancellationToken ct) => caller.Role == Permissions.AdminRole || await owners.PinnedAsync(ct) == caller.UserId;

        /// <summary>For each subject of the person the day of its next lesson; empty for who does not get the timetable.</summary>
        public async Task<IReadOnlyDictionary<Guid, DateOnly>> NextLessonsAsync(Caller caller, IReadOnlyList<SubjectInfo> folders, CancellationToken ct)
        {
            var subjects = folders.Where(folder => folder.IsSubject).ToList();
            if (subjects.Count == 0 || !await MayReadTimetableAsync(caller, ct))
            {
                return new Dictionary<Guid, DateOnly>();
            }

            return (await TimetableAsync(ct)).NextLessonDays(subjects, Now);
        }

        /// <summary>The times lessons of the coming two weeks start; empty for who does not get the timetable.</summary>
        public async Task<IReadOnlyList<TimeOnly>> LessonStartsAsync(Caller caller, CancellationToken ct)
        {
            if (!await MayReadTimetableAsync(caller, ct))
            {
                return [];
            }

            var events = await school.EventsAsync(Now, Now.AddDays(14), ct);
            return [.. events.Where(item => !item.AllDay && !item.Cancelled).Select(item => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.Start, Zone).DateTime)).Distinct().Order()];
        }

        /// <summary>The day offered first for a task of this subject.</summary>
        public async Task<DateOnly> DefaultDueAsync(Caller caller, Guid? subject, IReadOnlyList<SubjectInfo> folders, CancellationToken ct) =>
            subject is { } id && (await NextLessonsAsync(caller, folders, ct)).TryGetValue(id, out var day) ? day : Today.AddDays(Fallback);

        private async Task<Timetable> TimetableAsync(CancellationToken ct) => new(await school.EventsAsync(Now, Now.AddDays(Days), ct), Zone);
    }
}
