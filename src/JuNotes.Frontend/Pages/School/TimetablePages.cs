using Base.Service;
using Base.Ui;
using JuNotes.Backend.School;
using JuNotes.Frontend.Service.School;

namespace JuNotes.Frontend.Pages.School
{
    /// <summary>
    /// The settings page "Stundenplan" of the person: where to find the code and the field to paste it, or, once connected, since when, the last fetch, "Jetzt holen" and "Trennen". The text of the code is never
    /// written back into the page. Works without script (PAGE-01).
    /// </summary>
    [Budget(Calls = 2, Trips = 3)]
    [Page(Address, Perm.Read, MaxBody = 8192)]
    internal sealed class TimetablePage(ReadTimetable read, ConnectTimetable connect, FetchTimetable fetch) : Page
    {
        public const string Address = "/settings/timetable";

        private TimetableState _state = new(false);

        public override async ValueTask Load(PageContext c)
        {
            var result = await c.Run(read, new None());
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _state = result.Value;
        }

        public override async ValueTask<PageResult> Post(PageContext c, FormData form)
        {
            var byHand = form.Get("action") == "fetch";
            var done = byHand ? await c.Run(fetch, new None()) : await c.Run(connect, new ConnectInput(form.Get("code")));
            if (done.Ok) return PageResult.Redirect(Address, byHand ? "school.fetched" : "school.connected_hint");

            // what a fetch ran into is stored and said on the page; "too soon" is stored nowhere, so it is said at the form
            if (byHand && done.Error!.Code != "untis.too_soon") return PageResult.Redirect(Address);

            var result = await c.Run(read, new None());   // the answer is the page as this post leaves it (Render runs no Load)
            if (!result.Ok) return PageResult.Fail(result.Error!);
            _state = result.Value;
            return PageResult.Again(done.Error!);
        }

        public override void Define(PageBody page)
        {
            page.Title("school.title").Back("/settings");
            // above the cards, so it has the page's room around it
            if (_state is { Connected: true, Problem: { } problem })
            {
                var words = new T("school.problem." + problem);
                page.Add(UntisProblems.IsFinal(problem) ? Notice.Danger(words) : Notice.Warn(words));
            }

            var broken = UntisProblems.IsFinal(_state.Problem);
            if (_state.Connected && !broken)
            {
                page.Add(new PanelRow((3, Status()), (2, new Card("school.about", new Muted("school.about_when"), new Muted("school.about_private")))));
                return;
            }

            if (_state.Connected) page.Add(Status());
            var find = new Card("school.find", new TextSteps(new T("school.step1"), new T("school.step2"), new T("school.step3")));
            var paste = new Card(_state.Connected ? "school.connect_again" : "school.connect",
                new Form(Address,
                    new FormControl("code", "school.code", Form, ControlKind.Multiline, 2000).NoEcho().Raw().Required().Hint("school.code_hint"),
                    new El(Tag.Div, new Button("school.connect_button") { IconName = Ic.Key, Name = "action", Value = "connect" }).Class("form-actions"))
                { Id = "connect" });
            page.Add(new PanelRow((2, find), (3, paste)));
        }

        private Card Status()
        {
            var facts = new List<(string, IComponent)> { ("school.school", new Text(_state.School ?? "")) };
            if (_state.ConnectedAt is { } since) facts.Add(("school.since", new Stamp(since)));
            facts.Add(("school.last", _state.LastSuccess is { } last ? new Stamp(last) : new T("school.never")));
            if (_state.NextTry is { } next) facts.Add(("school.next", new Stamp(next)));

            var drop = new LinkButton(Address + "/disconnect", "school.disconnect", ButtonKind.QuietDanger) { IconName = Ic.Trash, Dialog = true };
            var shown = new Facts([.. facts]);
            return UntisProblems.IsFinal(_state.Problem)
                ? new Card("school.connected", shown, new El(Tag.Div, drop).Class("form-actions"))
                // the facts stand in the form, which gives the buttons their room
                : new Card("school.connected", new Form(Address, shown,
                    new El(Tag.Div, new Button("school.fetch") { IconName = Ic.Refresh, Name = "action", Value = "fetch" }, drop).Class("form-actions")) { Id = "fetch" });
        }

        // a moment in the person's zone, in the family's words ("today 06:31")
        private sealed class Stamp(DateTimeOffset at) : IComponent
        {
            public void Write(ref Html h) => h.Text(h.StampText(at));
        }
    }

    /// <summary>The short question before the connection goes: the key and the lessons with it.</summary>
    [Budget(Calls = 2, Trips = 3)]
    [Page(TimetablePage.Address + "/disconnect", Perm.Read, MaxBody = 4096)]
    internal sealed class TimetableDisconnectPage(DisconnectTimetable disconnect) : Page
    {
        public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

        public override async ValueTask<PageResult> Post(PageContext c, FormData form)
        {
            var done = await c.Run(disconnect, new None());
            return done.Ok ? PageResult.Redirect(TimetablePage.Address, "school.disconnected") : PageResult.Fail(done.Error!);
        }

        public override void Define(PageBody page) =>
            page.Title("school.disconnect_title").AddDialog(new ConfirmDialog("school.disconnect_title", [new Muted("school.disconnect_text")], "school.disconnect",
                TimetablePage.Address + "/disconnect", TimetablePage.Address));
    }
}
