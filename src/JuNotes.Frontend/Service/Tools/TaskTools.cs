using System.Globalization;
using System.Text.Json.Nodes;
using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;
using JuNotes.Frontend.Service.Tasks;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>Which tasks: open ones, or with <c>Done</c> the done ones too; only one <c>Subject</c> or <c>Kind</c>; only due between <c>From</c> and <c>To</c>. <c>After</c> is the <c>next</c> of the previous answer.</summary>
    public sealed record TaskListFilter(bool Done = false, Guid? Subject = null, string? Kind = null, DateOnly? From = null, DateOnly? To = null, int? Limit = null, string? After = null);

    /// <summary>A task in a list. One under a folder marked as holding data about children carries only id, title and the flag.</summary>
    public sealed record ToolTask(Guid Id, string Title, bool ChildrenData, string? Kind, Guid? SubjectId, string? Subject, DateOnly? Due, string? Time, int? StepsDone, int? Steps, bool? Done);

    public sealed record ToolTasks(IReadOnlyList<ToolTask> Items, string? Next, int Total);

    public sealed record TaskId(Guid Id);

    public sealed record ToolStep(Guid Id, string Text, bool Done);

    public sealed record ToolTaskView(ToolTask Task, IReadOnlyList<ToolStep>? Steps, string? Note);

    /// <summary>What the tools say of a task: never more than the id and the title of one under a folder that holds data about children.</summary>
    internal static class TaskShape
    {
        public static ToolTask Of(TaskItem task, IReadOnlyList<SubjectInfo> folders)
        {
            if (LibraryAccess.SensitiveFolder(folders, task.Subject))
            {
                return new ToolTask(task.Id, task.Title, true, null, null, null, null, null, null, null, null);
            }

            var subject = folders.FirstOrDefault(folder => folder.Id == task.Subject);
            return new ToolTask(task.Id, task.Title, false, task.Kind, subject?.Id, subject?.Name, task.Due, task.Time?.ToString("HH:mm", CultureInfo.InvariantCulture), task.StepsDone, task.Steps.Count, task.Done);
        }

        /// <summary>The fields of a task for the page "what my AI did".</summary>
        public static JsonObject Record(TaskItem task) => (JsonObject)JsonNode.Parse(task.ToJson())!;
    }

    [Tool(Main = true)]
    internal sealed class ListTasks(Libraries libraries, AiSwitch ai) : Service<TaskListFilter, ToolTasks>
    {
        public const int Standard = 30, Most = 100;

        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolTasks>> Run(Call<TaskListFilter> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            if (ToolRules.ReadCursor(c.In.After, out var after) is { } bad)
            {
                return bad;
            }

            var reader = libraries.Of(c.UserId);
            var folders = await reader.SubjectsAsync(c.Ct);
            // a task of children's data never matches a filter by what it holds: that would tell its content
            var filtered = c.In.Subject is not null || c.In.Kind is not null || c.In.From is not null || c.In.To is not null;
            var rows = (await reader.TasksAsync(c.Ct))
                .Where(task => c.In.Done || !task.Done)
                .Where(task => !filtered || !LibraryAccess.SensitiveFolder(folders, task.Subject))
                .Where(task => (c.In.Subject is null || task.Subject == c.In.Subject) && (c.In.Kind is null || task.Kind == c.In.Kind) && (c.In.From is null || task.Due >= c.In.From) && (c.In.To is null || task.Due <= c.In.To))
                .OrderBy(task => task.Due).ThenBy(task => task.Time).ThenBy(task => task.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(task => task.Id).ToList();
            var start = after is { } last && rows.FindIndex(task => task.Id == last) is var index and >= 0 ? index + 1 : 0;
            var size = ToolRules.Limit(c.In.Limit, Standard, Most);
            var shown = rows.Skip(start).Take(size).ToList();
            return new ToolTasks([.. shown.Select(task => TaskShape.Of(task, folders))], start + size < rows.Count ? Cursor.Encode(shown[^1].Id) : null, rows.Count);
        }
    }

    [Tool]
    internal sealed class ReadTask(Libraries libraries, AiSwitch ai) : Service<TaskId, ToolTaskView>
    {
        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolTaskView>> Run(Call<TaskId> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            var reader = libraries.Of(c.UserId);
            if ((await reader.TasksAsync(c.Ct)).FirstOrDefault(item => item.Id == c.In.Id) is not { } task)
            {
                return Error.NotFound();
            }

            var shape = TaskShape.Of(task, await reader.SubjectsAsync(c.Ct));
            return shape.ChildrenData ? new ToolTaskView(shape, null, null) : new ToolTaskView(shape, [.. task.Steps.Select(step => new ToolStep(step.Id, step.Text, step.Done))], task.Note);
        }
    }

    /// <summary>A new task. Without <c>Due</c> it is due at the next lesson of the subject, else in a week. <c>Steps</c> are the texts of its steps.</summary>
    public sealed record NewTask(string Title, string? Kind = null, Guid? Subject = null, DateOnly? Due = null, string? Time = null, IReadOnlyList<string>? Steps = null, string? Note = null);

    public sealed record TaskSaved(Guid Id, DateOnly Due, bool Done);

    [Tool(Main = true)]
    internal sealed class CreateTask(Libraries libraries, TaskPlans plans, AiSwitch ai) : Service<NewTask, TaskSaved>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { Undo = typeof(UndoCreateTask), GoesOut = false };

        private static TaskDraft Draft(NewTask input) => new(null, input.Title, input.Kind ?? TaskKinds.Homework, input.Subject, input.Due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), input.Time,
            [.. (input.Steps ?? []).Select(text => new DraftStep(null, text))], input.Note);

        protected override Error? Validate(NewTask input) => TaskWrites.Check(Draft(input));

        protected override async ValueTask<Result<TaskSaved>> Run(Call<NewTask> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            var saved = await TaskWrites.WriteAsync(c.Tx, c.Caller, Draft(c.In), libraries, plans, c.Ct);
            if (!saved.Ok)
            {
                return saved.Error!;
            }

            var task = saved.Value;
            if (c.Recording)
            {
                c.Changed("create", "task", task.Id.ToString("D"), null, TaskShape.Record(task));
            }

            return new TaskSaved(task.Id, task.Due, task.Done);
        }
    }

    /// <summary>What to change of a task; what is left out stays. An empty <c>Subject</c> (all zeros) takes the subject away, an empty <c>Time</c> the time, an empty <c>Note</c> the note. <c>Steps</c> replaces them; a step with the same text stays ticked.</summary>
    public sealed record TaskChange(Guid Id, string? Title = null, string? Kind = null, Guid? Subject = null, DateOnly? Due = null, string? Time = null, IReadOnlyList<string>? Steps = null, string? Note = null);

    [Tool]
    internal sealed class UpdateTask(Libraries libraries, TaskPlans plans, AiSwitch ai) : Service<TaskChange, TaskSaved>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { Undo = typeof(UndoUpdateTask), GoesOut = false };

        protected override async ValueTask<Result<TaskSaved>> Run(Call<TaskChange> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            await TaskWrites.LockAsync(c.Tx, c.Ct);
            if (await TaskWrites.FindAsync(c.Tx, c.UserId, c.In.Id, c.Ct) is not { } before)
            {
                return Error.NotFound();
            }

            var left = before.Steps.Select((step, at) => (step, at)).ToList();
            var steps = c.In.Steps is null
                ? before.Steps.Select((step, at) => new DraftStep(at, step.Text)).ToList()
                : c.In.Steps.Select(text =>
                {
                    var found = left.FindIndex(item => item.step.Text == text.Trim());
                    if (found < 0)
                    {
                        return new DraftStep(null, text);
                    }

                    var at = left[found].at;
                    left.RemoveAt(found);
                    return new DraftStep(at, text);
                }).ToList();
            var draft = new TaskDraft(before.Id, c.In.Title ?? before.Title, c.In.Kind ?? before.Kind,
                c.In.Subject is { } subject ? subject == Guid.Empty ? null : subject : before.Subject,
                (c.In.Due ?? before.Due).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                c.In.Time ?? before.Time?.ToString("HH:mm", CultureInfo.InvariantCulture), steps, c.In.Note ?? before.Note);
            if (TaskWrites.Check(draft) is { } wrong)
            {
                return wrong;
            }

            var saved = await TaskWrites.WriteAsync(c.Tx, c.Caller, draft, libraries, plans, c.Ct);
            if (!saved.Ok)
            {
                return saved.Error!;
            }

            var task = saved.Value;
            if (task.ToJson() == before.ToJson())
            {
                return TaskWrites.NotChanged();
            }

            if (c.Recording)
            {
                c.Changed("update", "task", task.Id.ToString("D"), TaskShape.Record(before), TaskShape.Record(task));
            }

            return new TaskSaved(task.Id, task.Due, task.Done);
        }
    }

    public sealed record TaskTick(Guid Id, bool Done = true);

    [Tool(Main = true)]
    internal sealed class TickTask(TaskPlans plans, AiSwitch ai) : Service<TaskTick, TaskSaved>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { Undo = typeof(UndoTickTask), GoesOut = false };

        protected override async ValueTask<Result<TaskSaved>> Run(Call<TaskTick> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            var changed = await TaskWrites.TickAsync(c.Tx, c.UserId, c.In.Id, c.In.Done, plans.Now, c.Ct);
            if (changed is not true || await TaskWrites.FindAsync(c.Tx, c.UserId, c.In.Id, c.Ct) is not { } task)
            {
                return changed is null ? Error.NotFound() : TaskWrites.NotChanged();
            }

            if (c.Recording)
            {
                c.Changed("update", "task", task.Id.ToString("D"), new JsonObject { ["done"] = !task.Done }, new JsonObject { ["done"] = task.Done });
            }

            return new TaskSaved(task.Id, task.Due, task.Done);
        }
    }

    public sealed record StepTick(Guid Id, Guid Step, bool Done = true);

    /// <summary><c>Id</c> is the step (what the history names, so it can be undone), <c>Task</c> its task.</summary>
    public sealed record StepSaved(Guid Id, Guid Task, bool Done);

    [Tool]
    internal sealed class TickStep(AiSwitch ai) : Service<StepTick, StepSaved>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { Undo = typeof(UndoTickStep), GoesOut = false };

        protected override async ValueTask<Result<StepSaved>> Run(Call<StepTick> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            var changed = await TaskWrites.TickStepAsync(c.Tx, c.UserId, c.In.Id, c.In.Step, c.In.Done, c.Ct);
            if (changed is not true)
            {
                return changed is null ? Error.NotFound() : TaskWrites.NotChanged();
            }

            if (c.Recording)
            {
                c.Changed("update", "task", c.In.Id.ToString("D"), new JsonObject { ["step"] = c.In.Step.ToString("D"), ["done"] = !c.In.Done }, new JsonObject { ["step"] = c.In.Step.ToString("D"), ["done"] = c.In.Done });
            }

            return new StepSaved(c.In.Step, c.In.Id, c.In.Done);
        }
    }

    /// <summary>Deletes a task. It asks every time (dangerous); the row is kept and the person can restore it from "what my AI did".</summary>
    [Tool]
    internal sealed class DeleteTask(AiSwitch ai) : Service<TaskId, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { Danger = Danger.Dangerous, Restore = typeof(RestoreTask), GoesOut = false };

        protected override async ValueTask<Result<None>> Run(Call<TaskId> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            await TaskWrites.LockAsync(c.Tx, c.Ct);
            if (await TaskWrites.FindAsync(c.Tx, c.UserId, c.In.Id, c.Ct) is not { } task || !await TaskWrites.SetDeletedAsync(c.Tx, c.UserId, task.Id, true, c.Ct))
            {
                return Error.NotFound();
            }

            c.Archive("task", task.Id.ToString("D"), TaskShape.Record(task));
            return new None();
        }
    }

    [NoTool("an AI never restores for itself (TOOL-06)")]
    internal sealed class RestoreTask : Service<AiArchived, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write);

        protected override async ValueTask<Result<None>> Run(Call<AiArchived> c)
        {
            await TaskWrites.LockAsync(c.Tx, c.Ct);
            return Guid.TryParse(c.In.Id, out var id) && await TaskWrites.SetDeletedAsync(c.Tx, c.UserId, id, false, c.Ct) ? new None() : Error.NotFound();
        }
    }

    [Tool]
    internal sealed class UndoCreateTask(AiSwitch ai) : Service<Guid, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { GoesOut = false };

        protected override async ValueTask<Result<None>> Run(Call<Guid> c)
        {
            // the person's own press on "Undo" is not an AI's call: the switch keeps the AI out, not the person
            if (c.Recording && await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            await TaskWrites.LockAsync(c.Tx, c.Ct);
            return await TaskWrites.SetDeletedAsync(c.Tx, c.UserId, c.In, true, c.Ct) ? new None() : TaskWrites.NotChanged();
        }
    }

    [Tool]
    internal sealed class UndoUpdateTask(AiSwitch ai) : Service<Guid, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { GoesOut = false };

        protected override async ValueTask<Result<None>> Run(Call<Guid> c)
        {
            if (c.Recording && await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            await TaskWrites.LockAsync(c.Tx, c.Ct);
            if (await TaskWrites.PreviousAsync(c.Tx, c.UserId, c.In, c.Ct) is not { } before)
            {
                return TaskWrites.NotChanged();
            }

            return await TaskWrites.SaveAsync(c.Tx, c.UserId, before, c.Ct) ? new None() : TaskWrites.NotChanged();
        }
    }

    [Tool]
    internal sealed class UndoTickTask(TaskPlans plans, AiSwitch ai) : Service<Guid, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { GoesOut = false };

        protected override async ValueTask<Result<None>> Run(Call<Guid> c)
        {
            if (c.Recording && await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            await TaskWrites.LockAsync(c.Tx, c.Ct);
            if (await TaskWrites.FindAsync(c.Tx, c.UserId, c.In, c.Ct) is not { } task)
            {
                return Error.NotFound();
            }

            await TaskWrites.TickAsync(c.Tx, c.UserId, task.Id, !task.Done, plans.Now, c.Ct);
            return new None();
        }
    }

    [Tool]
    internal sealed class UndoTickStep(AiSwitch ai) : Service<Guid, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { GoesOut = false };

        protected override async ValueTask<Result<None>> Run(Call<Guid> c)
        {
            if (c.Recording && await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            await TaskWrites.LockAsync(c.Tx, c.Ct);
            if (await TaskWrites.FindByStepAsync(c.Tx, c.UserId, c.In, c.Ct) is not { } task)
            {
                return Error.NotFound();
            }

            await TaskWrites.TickStepAsync(c.Tx, c.UserId, task.Id, c.In, !task.Steps.First(step => step.Id == c.In).Done, c.Ct);
            return new None();
        }
    }
}
