using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using JuNotes.Backend.Tasks;

namespace JuNotes.Frontend.Service.Tasks
{
    /// <summary>A step as it was written: <c>Index</c> is its place in the stored task (so it keeps its id and whether it is done), null for a new one.</summary>
    public sealed record DraftStep(int? Index, string Text);

    /// <summary>A task as a person writes it; <c>Id</c> null is a new one. <c>Due</c> (yyyy-MM-dd) left empty is the next lesson of the subject, else in a week; <c>Time</c> (HH:mm) may be empty.</summary>
    public sealed record TaskDraft(Guid? Id, string Title, string Kind, Guid? Subject, string? Due, string? Time, IReadOnlyList<DraftStep> Steps, string? Note);

    /// <summary>
    /// The writes of the tasks, the one place where a task row changes: every statement names the owner (DATA-03), a row of somebody else is not found. A task is a row of <c>entities</c> with the kind <c>task</c>, so it has a history
    /// and a place in the order of changes; the lock is the one of the sync (a higher seq is committed later). The pages and the tools share this.
    /// </summary>
    internal static class TaskWrites
    {
        public static Error NotChanged() => Error.Invalid("task.unchanged", "Nothing to change: the task already is like this.");

        public static Error? Check(TaskDraft draft)
        {
            var check = new Validator();
            check.Text("title", draft.Title, TaskItem.MaxTitle);
            check.OneOf("kind", draft.Kind, TaskKinds.All);
            check.OptionalText("note", draft.Note, TaskItem.MaxNote, multiline: true);
            if (!string.IsNullOrEmpty(draft.Due) && TaskItem.ParseDay(draft.Due) is null)
            {
                check.Fail("due", Validator.NotValid);
            }

            if (!string.IsNullOrEmpty(draft.Time) && TaskItem.ParseTime(draft.Time) is null)
            {
                check.Fail("time", Validator.NotValid);
            }

            if (draft.Steps.Count > TaskItem.MaxSteps)
            {
                check.Fail("steps", Validator.OutOfRange);
            }

            foreach (var step in draft.Steps)
            {
                check.Text("steps", step.Text, TaskItem.MaxStep);
            }

            return check.Error;
        }

        /// <summary>The steps of a draft over the stored ones: a kept step keeps its id and its tick, its words are the new ones.</summary>
        public static IReadOnlyList<TaskStep> Steps(IReadOnlyList<TaskStep> stored, IReadOnlyList<DraftStep> written) =>
            [.. written.Select(step => step.Index is { } at && at >= 0 && at < stored.Count ? stored[at] with { Text = step.Text.Trim() } : new TaskStep(Ids.New(), step.Text.Trim(), false))];

        public static async Task LockAsync(SqlTx tx, CancellationToken ct) => await tx.ExecAsync("select pg_advisory_xact_lock($1)", ct, SyncService.PushLock);

        /// <summary>The person's task; with <paramref name="deleted"/> a deleted one.</summary>
        public static async Task<TaskItem?> FindAsync(SqlTx tx, Guid owner, Guid id, CancellationToken ct, bool deleted = false)
        {
            var rows = await tx.QueryAsync("select payload::text from entities where kind = 'task' and id = $1 and owner_id = $2 and deleted = $3 and payload is not null",
                row => TaskItem.Read(id, JsonElement.Parse(row.GetString(0))), ct, id, owner, deleted);
            return rows.Count == 0 ? null : rows[0];
        }

        /// <summary>The person's task whose steps hold this step.</summary>
        public static async Task<TaskItem?> FindByStepAsync(SqlTx tx, Guid owner, Guid step, CancellationToken ct)
        {
            var rows = await tx.QueryAsync("select id, payload::text from entities where kind = 'task' and owner_id = $1 and not deleted and payload->'steps' @> jsonb_build_array(jsonb_build_object('id', $2::text))",
                row => TaskItem.Read(row.GetGuid(0), JsonElement.Parse(row.GetString(1))), ct, owner, step.ToString("D"));
            return rows.Count == 0 ? null : rows[0];
        }

        public static async Task InsertAsync(SqlTx tx, Guid owner, TaskItem task, CancellationToken ct) =>
            await tx.ExecAsync("insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_by) values ('task', $1, null, $2::jsonb, false, nextval('change_seq'), $3, $3)", ct, task.Id, task.ToJson(), owner);

        /// <summary>Stores the task over the person's row; false when nothing differs.</summary>
        public static async Task<bool> SaveAsync(SqlTx tx, Guid owner, TaskItem task, CancellationToken ct) =>
            await tx.ExecAsync("update entities set payload = $3::jsonb, seq = nextval('change_seq'), changed_by = $2 where kind = 'task' and id = $1 and owner_id = $2 and not deleted and payload is distinct from $3::jsonb",
                ct, task.Id, owner, task.ToJson()) > 0;

        /// <summary>Deletes the person's task, or brings it back; false when there is no such row. The row keeps its content.</summary>
        public static async Task<bool> SetDeletedAsync(SqlTx tx, Guid owner, Guid id, bool deleted, CancellationToken ct) =>
            await tx.ExecAsync("update entities set deleted = $3, seq = nextval('change_seq'), changed_by = $2 where kind = 'task' and id = $1 and owner_id = $2 and deleted <> $3", ct, id, owner, deleted) > 0;

        /// <summary>The task as it stood before its last change (from the history); null without one.</summary>
        public static async Task<TaskItem?> PreviousAsync(SqlTx tx, Guid owner, Guid id, CancellationToken ct)
        {
            var rows = await tx.QueryAsync("select payload::text from entity_history where kind = 'task' and entity_id = $1 and owner_id = $2 and not deleted and payload is not null order by id desc limit 1",
                row => TaskItem.Read(id, JsonElement.Parse(row.GetString(0))), ct, id, owner);
            return rows.Count == 0 ? null : rows[0];
        }

        /// <summary>Stores a written task: a new one, or over the person's own. The subject has to be a folder of the person (or the one the task already has).</summary>
        public static async Task<Result<TaskItem>> WriteAsync(SqlTx tx, Caller caller, TaskDraft draft, Libraries libraries, TaskPlans plans, CancellationToken ct)
        {
            await LockAsync(tx, ct);
            var stored = draft.Id is { } id ? await FindAsync(tx, caller.UserId, id, ct) : null;
            if (draft.Id is not null && stored is null)
            {
                return Error.NotFound();
            }

            var folders = await libraries.Of(caller.UserId).SubjectsAsync(ct);
            if (draft.Subject is { } subject && subject != stored?.Subject && folders.All(folder => folder.Id != subject))
            {
                return new Error(ErrorKind.Invalid, "invalid", "That subject is not one of yours.", new Dictionary<string, string> { ["subject"] = Validator.NotValid });
            }

            var due = TaskItem.ParseDay(draft.Due) ?? await plans.DefaultDueAsync(caller, draft.Subject, folders, ct);
            var task = new TaskItem(stored?.Id ?? Ids.New(), draft.Title.Trim(), draft.Kind, draft.Subject, due, TaskItem.ParseTime(draft.Time), Steps(stored?.Steps ?? [], draft.Steps), stored?.DoneAt,
                string.IsNullOrWhiteSpace(draft.Note) ? null : draft.Note.Trim().ReplaceLineEndings("\n"));
            if (stored is null)
            {
                await InsertAsync(tx, caller.UserId, task, ct);
            }
            else
            {
                await SaveAsync(tx, caller.UserId, task, ct);
            }

            return task;
        }

        /// <summary>Ticks a task off, or opens it again. The answer says whether that changed anything; null: no such task.</summary>
        public static async Task<bool?> TickAsync(SqlTx tx, Guid owner, Guid id, bool done, DateTimeOffset now, CancellationToken ct)
        {
            await LockAsync(tx, ct);
            if (await FindAsync(tx, owner, id, ct) is not { } task)
            {
                return null;
            }

            return task.Done != done && await SaveAsync(tx, owner, task with { DoneAt = done ? now : null }, ct);
        }

        /// <summary>Ticks a step of a task; null: no such task or step.</summary>
        public static async Task<bool?> TickStepAsync(SqlTx tx, Guid owner, Guid id, Guid step, bool done, CancellationToken ct)
        {
            await LockAsync(tx, ct);
            if (await FindAsync(tx, owner, id, ct) is not { } task || task.Steps.All(item => item.Id != step))
            {
                return null;
            }

            return await SaveAsync(tx, owner, task with { Steps = [.. task.Steps.Select(item => item.Id == step ? item with { Done = done } : item)] }, ct);
        }
    }
}
