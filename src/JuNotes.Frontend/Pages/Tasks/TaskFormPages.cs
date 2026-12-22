using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend.Service.Tasks;

namespace JuNotes.Frontend.Pages.Tasks
{
    /// <summary>The dialog of a task, the same for a new one and an existing one: title, subject, kind, day with the time beside it, steps, note; "Löschen" apart at the left.</summary>
    internal abstract class TaskDialogPage(ReadTaskForm read, SaveTaskForm save, TaskPlans plans, TextCatalog texts) : Page
    {
        private static readonly LineColumn[] StepColumns = [new("text", "task.step", MaxLength: TaskItem.MaxStep, Wide: true)];

        private TaskForm? _form;
        private TaskWords? _words;
        private Guid? _subject;

        protected virtual Guid? IdOf(PageContext c) => null;

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new TaskRef(IdOf(c)));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _form = result.Value;
            _subject = _form.Task?.Subject ?? c.QueryGuid("subject");
            _words = new TaskWords(new StartWords(texts.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), plans.Now, plans.Zone), _form.Today);
        }

        public override async ValueTask<PageResult> Post(PageContext c, FormData form)
        {
            var id = IdOf(c);
            var steps = LineEditor.Read(form, "step_", StepColumns, TaskItem.MaxSteps)
                .Select(line => new DraftStep(id is null ? null : line.Index, line.Values[0])).Where(step => step.Text.Length > 0).ToList();
            var draft = new TaskDraft(id, form.Get("title"), form.Get("kind"), Guid.TryParse(form.Get("subject"), out var subject) ? subject : null, form.Get("due"), form.Get("time"), steps, form.Get("note"));
            var saved = await c.Run(save, draft);
            if (!saved.Ok)
            {
                return PageResult.Again(saved.Error!);
            }

            return PageResult.Redirect(id is null ? "/tasks" : "/tasks/" + saved.Value.ToString("D"), "task.saved");
        }

        public override void Define(PageBody page)
        {
            var (data, words) = (_form!, _words!);
            var task = data.Task;
            var action = task is null ? "/tasks/new" : "/tasks/" + task.Id.ToString("D") + "/edit";
            var close = task is null ? "/tasks" : "/tasks/" + task.Id.ToString("D");

            var subjects = data.Folders.Where(folder => folder.IsSubject || folder.Id == task?.Subject).OrderBy(folder => folder.Sort).ThenBy(folder => folder.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Choice[] subjectChoices = [new("", "task.no_subject"), .. subjects.Select(folder => new Choice(folder.Id.ToString("D"), "", Text: folder.Name))];
            Choice[] kinds = [.. TaskKinds.All.Select(kind => new Choice(kind, "task.kind." + kind))];

            var times = new SortedSet<TimeOnly>(data.LessonStarts);
            for (var minutes = 7 * 60; minutes <= 20 * 60; minutes += 15)
            {
                times.Add(new TimeOnly(minutes / 60, minutes % 60));
            }

            if (task?.Time is { } own)
            {
                times.Add(own);
            }

            Choice[] timeChoices = [new("", "task.no_time"), .. times.Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)).Select(time => new Choice(time, "", Text: time))];

            var subjectField = new FormSelect("subject", "task.subject", Form, subjectChoices, _subject?.ToString("D") ?? "") { Dropdown = true };
            var due = new FormControl("due", "task.due", Form, ControlKind.Date, start: task?.Due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "").Placeholder("task.due_auto");
            var time = new FormSelect("time", "task.time", Form, timeChoices, task?.Time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "") { Search = true };

            // what an empty day means, said for the chosen subject (no script: the kit shows the block of the chosen option; at most 15 subjects with a lesson to come)
            var next = subjects.Where(folder => data.NextLessons.ContainsKey(folder.Id)).Take(15).ToList();
            var hints = next.Select(folder => (IComponent)new ShownWhen(Form, "subject", [folder.Id.ToString("D")],
                new El(Tag.P, new Say("task.due_next", ("date", words.Day(data.NextLessons[folder.Id])), ("subject", folder.Name))).Class("muted"))).ToList();
            var week = new El(Tag.P, new Say("task.due_week", ("date", words.Day(data.Today.AddDays(TaskPlans.Fallback))))).Class("muted");
            hints.Add(next.Count == 0 ? week : new ShownWhen(Form, "subject", [.. next.Select(folder => folder.Id.ToString("D"))], week) { Not = true });

            var rows = (task?.Steps ?? []).Select(step => new[] { step.Text }).ToList();
            var dialog = new FormDialog<TaskForm>(task is null ? "task.new" : "task.edit", action, close, data, _ =>
            [
                new FormControl("title", "task.what", Form, maxLength: TaskItem.MaxTitle, start: task?.Title ?? "").Required().Autofocus(),
                subjectField,
                new FormSegmented("kind", "task.kind", Form, kinds, task?.Kind ?? TaskKinds.Homework),
                new FieldPair(due, time),
                .. hints,
                new El(Tag.Span, new T("task.steps")).Class("field-label"),
                new LineEditor("step_", "task.steps", Form, StepColumns, rows, TaskItem.MaxSteps) { Spares = 1 },
                new FormControl("note", "task.note", Form, ControlKind.Multiline, TaskItem.MaxNote, task?.Note ?? ""),
            ])
            {
                SubmitKey = task is null ? "task.create" : "common.save",
                Start = task is null ? [] : [new LinkButton("/tasks/" + task.Id.ToString("D") + "/delete", "task.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash }],
            };
            page.Title(task is null ? "task.new" : "task.edit").AddDialog(dialog);
        }
    }

    // Budget: a read through the app's old readers (their own connections) and, on a post, one write.
    [Page("/tasks/new", Perm.Write)]
    [Budget(Calls = 2, Trips = 4, Kb = 100)]
    internal sealed class TaskNewPage(ReadTaskForm read, SaveTaskForm save, TaskPlans plans, TextCatalog texts) : TaskDialogPage(read, save, plans, texts);

    // Budget: as the dialog of a new task.
    [Page("/tasks/{id:guid}/edit", Perm.Write)]
    [Budget(Calls = 2, Trips = 4, Kb = 100)]
    internal sealed class TaskEditPage(ReadTaskForm read, SaveTaskForm save, TaskPlans plans, TextCatalog texts) : TaskDialogPage(read, save, plans, texts)
    {
        protected override Guid? IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;
    }

    /// <summary>The question before a task is deleted.</summary>
    // Budget: as the dialog of a task.
    [Page("/tasks/{id:guid}/delete", Perm.Write, MaxBody = 4096)]
    [Budget(Calls = 2, Trips = 4, Kb = 100)]
    internal sealed class TaskDeletePage(ReadTaskForm read, RemoveTask remove) : Page
    {
        private TaskForm? _form;

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new TaskRef(c.RouteGuid("id") ?? Guid.Empty));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _form = result.Value;
        }

        public override async ValueTask<PageResult> Post(PageContext c, FormData form)
        {
            var done = await c.Run(remove, c.RouteGuid("id") ?? Guid.Empty);
            return done.Ok ? PageResult.Redirect("/tasks", "task.deleted") : PageResult.Fail(done.Error!);
        }

        public override void Define(PageBody page)
        {
            var task = _form!.Task!;
            var address = "/tasks/" + task.Id.ToString("D");
            page.Title("task.delete_title").AddDialog(new ConfirmDialog("task.delete_title",
                [new Muted(new El(Tag.Strong, new Text(task.Title))), new Muted("task.delete_text")], "task.delete", address + "/delete", address));
        }
    }
}
