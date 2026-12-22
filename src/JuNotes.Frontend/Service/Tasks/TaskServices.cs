using Base.Core;
using Base.Service;
using Base.Web.Settings;
using JuNotes.Backend.Library;
using JuNotes.Backend.Tasks;

namespace JuNotes.Frontend.Service.Tasks
{
    /// <summary>The views of the page /tasks, as the address names them.</summary>
    internal static class TaskViews
    {
        public const string List = "list", Week = "week", Subjects = "subjects", ByDate = "date", BySubject = "subject";

        /// <summary>The key of the person's choice in the settings of the person.</summary>
        public const string Setting = "notes.tasks_view";
    }

    public sealed record TaskPageQuery(string? View, string? By);

    public sealed record TaskPageData(string View, string By, IReadOnlyList<TaskItem> Tasks, IReadOnlyList<SubjectInfo> Folders, DateOnly Today);

    /// <summary>
    /// The page's tasks, the person's own, with their subjects, and the view: what the address says, else what the person chose last (kept in their settings). Execute, because it keeps the choice and reads through the old
    /// readers of the app with their own connections (PERF-02: the page declares its budget).
    /// </summary>
    [NoTool("the page's read; the tool is list_tasks")]
    internal sealed class ReadTaskPage(Libraries libraries, SettingsStore settings, TaskPlans plans) : Service<TaskPageQuery, TaskPageData>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<TaskPageData>> Run(Call<TaskPageQuery> c)
        {
            var kept = (await settings.GetAllAsync(c.UserId, c.Ct)).GetValueOrDefault(TaskViews.Setting)?.Trim('"').Split(':') ?? [];
            var view = c.In.View is TaskViews.List or TaskViews.Week or TaskViews.Subjects ? c.In.View : null;
            var by = c.In.By is TaskViews.ByDate or TaskViews.BySubject ? c.In.By : null;
            var keptView = kept.Length == 2 && kept[0] is TaskViews.Week or TaskViews.Subjects ? kept[0] : TaskViews.List;
            var keptBy = kept.Length == 2 && kept[1] == TaskViews.BySubject ? TaskViews.BySubject : TaskViews.ByDate;
            var shown = (View: view ?? keptView, By: by ?? keptBy);
            if (shown != (keptView, keptBy))
            {
                await settings.SetAsync(c.UserId, TaskViews.Setting, "\"" + shown.View + ":" + shown.By + "\"", c.Ct);
            }

            var reader = libraries.Of(c.UserId);
            return new TaskPageData(shown.View, shown.By, await reader.TasksAsync(c.Ct), await reader.SubjectsAsync(c.Ct), plans.Today);
        }
    }

    public sealed record TaskRef(Guid? Id);

    public sealed record TaskForm(TaskItem? Task, IReadOnlyList<SubjectInfo> Folders, IReadOnlyDictionary<Guid, DateOnly> NextLessons, IReadOnlyList<TimeOnly> LessonStarts, DateOnly Today);

    /// <summary>One task of the person (or none, for a new one) with what its page and its dialog offer. Somebody else's is not found.</summary>
    [NoTool("the page's read; the tool is read_task")]
    internal sealed class ReadTaskForm(Libraries libraries, TaskPlans plans) : Service<TaskRef, TaskForm>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<TaskForm>> Run(Call<TaskRef> c)
        {
            var reader = libraries.Of(c.UserId);
            TaskItem? task = null;
            if (c.In.Id is { } id)
            {
                task = (await reader.TasksAsync(c.Ct)).FirstOrDefault(item => item.Id == id);
                if (task is null)
                {
                    return Error.NotFound();
                }
            }

            var folders = await reader.SubjectsAsync(c.Ct);
            return new TaskForm(task, folders, await plans.NextLessonsAsync(c.Caller, folders, c.Ct), await plans.LessonStartsAsync(c.Caller, c.Ct), plans.Today);
        }
    }

    [NoTool("the dialog of the page; the tools are create_task and update_task")]
    internal sealed class SaveTaskForm(Libraries libraries, TaskPlans plans) : Service<TaskDraft, Guid>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write);

        protected override Error? Validate(TaskDraft input) => TaskWrites.Check(input);

        protected override async ValueTask<Result<Guid>> Run(Call<TaskDraft> c)
        {
            var saved = await TaskWrites.WriteAsync(c.Tx, c.Caller, c.In, libraries, plans, c.Ct);
            return saved.Ok ? saved.Value.Id : saved.Error!;
        }
    }

    public sealed record DoneChange(Guid Id, bool Done);

    [NoTool("the tick of the page; the tool is tick_task")]
    internal sealed class SetTaskDone(TaskPlans plans) : Service<DoneChange, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write);

        protected override async ValueTask<Result<None>> Run(Call<DoneChange> c) =>
            await TaskWrites.TickAsync(c.Tx, c.UserId, c.In.Id, c.In.Done, plans.Now, c.Ct) is null ? Error.NotFound() : new None();
    }

    public sealed record StepChange(Guid Id, Guid Step, bool Done);

    [NoTool("the tick of the page; the tool is tick_step")]
    internal sealed class SetStepDone : Service<StepChange, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write);

        protected override async ValueTask<Result<None>> Run(Call<StepChange> c) =>
            await TaskWrites.TickStepAsync(c.Tx, c.UserId, c.In.Id, c.In.Step, c.In.Done, c.Ct) is null ? Error.NotFound() : new None();
    }

    [NoTool("the delete of the page; the tool is delete_task")]
    internal sealed class RemoveTask : Service<Guid, None>
    {
        public override ServiceInfo Info => new(Op.Write, Perm.Write) { Danger = Danger.Dangerous };

        protected override async ValueTask<Result<None>> Run(Call<Guid> c)
        {
            await TaskWrites.LockAsync(c.Tx, c.Ct);
            return await TaskWrites.SetDeletedAsync(c.Tx, c.UserId, c.In, true, c.Ct) ? new None() : Error.NotFound();
        }
    }
}
