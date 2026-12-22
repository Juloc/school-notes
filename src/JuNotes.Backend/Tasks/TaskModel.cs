using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JuNotes.Backend.Tasks
{
    /// <summary>The kinds of a task. The words are what stands in the row and what the tools take.</summary>
    public static class TaskKinds
    {
        public const string Homework = "homework";
        public const string Paper = "paper";
        public const string Learn = "learn";
        public const string Test = "test";

        public static readonly IReadOnlyList<string> All = [Homework, Paper, Learn, Test];
    }

    public sealed record TaskStep(Guid Id, string Text, bool Done);

    /// <summary>
    /// A task of one person, a row of <c>entities</c> with the kind <c>task</c>. <c>Subject</c> is a folder of the person (it may be gone by now), <c>Due</c> is a calendar day of the school's zone,
    /// <c>Time</c> a time of that day when there is one.
    /// </summary>
    public sealed record TaskItem(Guid Id, string Title, string Kind, Guid? Subject, DateOnly Due, TimeOnly? Time, IReadOnlyList<TaskStep> Steps, DateTimeOffset? DoneAt, string? Note)
    {
        public const int MaxTitle = 200;
        public const int MaxNote = 4000;
        public const int MaxStep = 200;
        public const int MaxSteps = 50;

        public bool Done => DoneAt is not null;

        public int StepsDone => Steps.Count(step => step.Done);

        /// <summary>The payload of the row.</summary>
        public string ToJson()
        {
            var node = new JsonObject
            {
                ["title"] = Title,
                ["kind"] = Kind,
                ["due"] = Due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["steps"] = new JsonArray([.. Steps.Select(step => (JsonNode)new JsonObject { ["id"] = step.Id.ToString("D"), ["text"] = step.Text, ["done"] = step.Done })]),
            };
            if (Subject is { } subject)
            {
                node["subject"] = subject.ToString("D");
            }

            if (Time is { } time)
            {
                node["time"] = time.ToString("HH:mm", CultureInfo.InvariantCulture);
            }

            if (DoneAt is { } done)
            {
                node["doneAt"] = done.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }

            if (!string.IsNullOrEmpty(Note))
            {
                node["note"] = Note;
            }

            return node.ToJsonString();
        }

        /// <summary>The task of a row; null when the payload is not one (no title or no day).</summary>
        public static TaskItem? Read(Guid id, JsonElement payload)
        {
            if (payload.ValueKind != JsonValueKind.Object || Text(payload, "title") is not { } title || ParseDay(Text(payload, "due")) is not { } due)
            {
                return null;
            }

            var kind = Text(payload, "kind") is { } word && TaskKinds.All.Contains(word) ? word : TaskKinds.Homework;
            var steps = new List<TaskStep>();
            if (payload.TryGetProperty("steps", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var step in list.EnumerateArray())
                {
                    if (step.ValueKind == JsonValueKind.Object && Guid.TryParse(Text(step, "id"), out var stepId) && Text(step, "text") is { } text)
                    {
                        steps.Add(new TaskStep(stepId, text, step.TryGetProperty("done", out var flag) && flag.ValueKind == JsonValueKind.True));
                    }
                }
            }

            DateTimeOffset? doneAt = DateTimeOffset.TryParse(Text(payload, "doneAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
            return new TaskItem(id, title, kind, Guid.TryParse(Text(payload, "subject"), out var subject) ? subject : null, due, ParseTime(Text(payload, "time")), steps, doneAt, Text(payload, "note"));
        }

        public static DateOnly? ParseDay(string? text) =>
            DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 2000 and <= 2100 ? day : null;

        public static TimeOnly? ParseTime(string? text) => TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

        private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>Days and weeks of the tasks. A day is a calendar day of the school's zone; the week starts on Monday.</summary>
    public static class TaskDates
    {
        public static DateOnly Today(DateTimeOffset now, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        /// <summary>The Monday of the week shown as "this week": the one of <paramref name="today"/>, and from Saturday on the next one.</summary>
        public static DateOnly WeekStart(DateOnly today)
        {
            var fromMonday = ((int)today.DayOfWeek + 6) % 7;
            return fromMonday >= 5 ? today.AddDays(7 - fromMonday) : today.AddDays(-fromMonday);
        }

        /// <summary>The first day after next week: what is due from here on is "later".</summary>
        public static DateOnly Later(DateOnly today) => WeekStart(today).AddDays(14);
    }
}
