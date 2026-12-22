using Base.Core;
using Base.Service;
using Base.Ui;
using JuNotes.Frontend.Service.Tasks;

namespace JuNotes.Frontend.Pages.Tasks
{
    /// <summary>One task: its row with the tick, its steps to tick off, its note and its subject; "Ändern" opens the dialog. Only the person's own (anything else is not found).</summary>
    // Budget: one service call; it is an Execute service (it goes through the app's old readers, which open their own connections), so PERF-02 asks the page to say so.
    [Page("/tasks/{id:guid}", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]
    internal sealed class TaskPage(ReadTaskForm read, TaskPlans plans, TextCatalog texts) : Page
    {
        private TaskForm? _form;
        private TaskWords? _words;

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new TaskRef(c.RouteGuid("id") ?? Guid.Empty));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _form = result.Value;
            _words = new TaskWords(new StartWords(texts.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage), plans.Now, plans.Zone), _form.Today);
        }

        public override void Define(PageBody page)
        {
            var (task, words) = (_form!.Task!, _words!);
            var address = "/tasks/" + task.Id.ToString("D");
            page.TitleOf(task.Title).Back("/tasks");
            page.Add(new TaskDialogScripts());
            page.Add(new ActionBar(null, null, new LinkButton(address + "/edit", "task.change", ButtonKind.Primary) { IconName = Ic.Edit, Dialog = true }) { InHeadWide = true });

            // the task and its steps at the left, the note and the subject beside them on a wide screen
            var main = new List<IComponent> { new Card(null, new RowList(new TaskRow(task, words, _form.Folders, address))) { Flush = true } };
            if (task.Steps.Count > 0)
            {
                main.Add(new Card(null,
                    new El(Tag.H2, new Text(words.Steps(task))).Class("ct"),
                    new RowList([.. task.Steps.Select(step => (IComponent)new StepRow(task.Id, step))])));
            }

            var side = new List<IComponent>();
            if (task.Note is { } note)
            {
                side.Add(new Card("task.note", [.. note.Split('\n').Where(line => line.Length > 0).Select(line => (IComponent)new El(Tag.P, new Text(line)))]));
            }

            if (_form.Folders.FirstOrDefault(folder => folder.Id == task.Subject) is { } subject)
            {
                side.Add(new Card(null, new RowList(new ListRow(new Lead(Ic.Book, "f"), new Text(subject.Name), new T("task.to_subject")) { Href = "/subjects/" + subject.Id.ToString("D") })) { Flush = true });
            }

            var left = new El(Tag.Div, [.. main]).Class("stack");
            page.Add(side.Count == 0 ? left : new PanelRow((3, left), (2, new El(Tag.Div, [.. side]).Class("stack"))));
        }
    }

    /// <summary>Ticks a task off or opens it again, and leads back to where the tick was pressed, with an Undo.</summary>
    [Page("/tasks/{id:guid}/tick", Perm.Write, PostOnly = true, MaxBody = 4096)]
    internal sealed class TaskTickPage(SetTaskDone set) : Page
    {
        public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

        public override async ValueTask<PageResult> Post(PageContext c, FormData form)
        {
            var id = c.RouteGuid("id") ?? Guid.Empty;
            // the button posts what is wanted as a field; the Undo of the hint has no fields and says it in the address
            var wanted = form.Get(TickButton.Field) is { Length: > 0 } posted ? posted == "true" : c.Query(TickButton.Field) == "true";
            var from = form.Get("back") is { Length: > 0 } field ? field : c.Query("back");
            var back = from is not null && RequestChecks.IsLocalPath(from) && (from == "/" || from.StartsWith("/tasks", StringComparison.Ordinal)) ? from : "/tasks";
            var done = await c.Run(set, new DoneChange(id, wanted));
            if (!done.Ok)
            {
                return PageResult.Fail(done.Error!);
            }

            var undo = "/tasks/" + id.ToString("D") + "/tick?done=" + (wanted ? "false" : "true") + "&back=" + Uri.EscapeDataString(back);
            return PageResult.Redirect(back, wanted ? "task.ticked" : "task.reopened", action: new HintAction(undo, "task.undo", Post: true));
        }

        public override void Define(PageBody page) => page.Title("task.title");
    }

    /// <summary>Ticks a step of a task.</summary>
    [Page("/tasks/{id:guid}/step", Perm.Write, PostOnly = true, MaxBody = 4096)]
    internal sealed class TaskStepPage(SetStepDone set) : Page
    {
        public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

        public override async ValueTask<PageResult> Post(PageContext c, FormData form)
        {
            var id = c.RouteGuid("id") ?? Guid.Empty;
            var step = Guid.TryParse(form.Get("step"), out var parsed) ? parsed : Guid.Empty;
            var done = await c.Run(set, new StepChange(id, step, TickButton.Wanted(form)));
            return done.Ok ? PageResult.Redirect("/tasks/" + id.ToString("D")) : PageResult.Fail(done.Error!);
        }

        public override void Define(PageBody page) => page.Title("task.title");
    }
}
