using Base.Core;
using Base.Service;
using Base.Ui;

namespace JuNotes.Frontend.Devices;

/// <summary>
/// The person's own devices (name, last seen) and the way to connect an iPad by typing a code. The button "Make a code" is the confirmation of the step (AUTH-15, decision 465: the form names the purpose); the answer to the post shows
/// the code ONCE, with the server address, and is never cached; nothing keeps it for a later request (it is no redirect and no cookie). Only the person's own devices exist here (every statement of the store names the owner, DATA-03).
/// Removing a device or all of them goes through a question page with a button that names the action (DIALOG-01).
/// </summary>
[Budget(Calls = 3, Trips = 3)]
[Page(Address, Perm.Read, MaxBody = 4096)]
internal sealed class DevicesPage(ListDevices list, MakePairingCode make) : Page
{
    public const string Address = "/devices";

    private DeviceRow[] _devices = [];
    private NewPairingCode? _made;
    private string _origin = "";

    // "last seen 11.12.2026 21:50" or "never seen".
    private sealed class Seen(DeviceRow device) : IComponent
    {
        public void Write(ref Html h)
        {
            if (device.LastSeen is { } at) h.T("dev.last_seen", "when", h.When(at));
            else h.T("dev.never");
        }
    }

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(list, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _devices = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var made = await c.Run(make, default);
        if (!made.Ok) return PageResult.Again(made.Error!);
        _made = made.Value;
        _origin = c.Origin;
        // the answer is the page as this post leaves it (Render runs no Load): the list is read here too
        var result = await c.Run(list, default);
        if (!result.Ok) return PageResult.Fail(result.Error!);
        _devices = result.Value;
        c.Request.HttpContext.Response.Headers.CacheControl = "no-store";
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("dev.title").Sub("dev.intro").Layout("narrow stack");
        if (_made is { } made)
        {
            page.Add(new Card("dev.code_title",
                new Notice("warn", new T("dev.once")),
                new Muted("dev.code_steps"),
                new El(Tag.P, new T("dev.server"), new Text(" ")).Class("muted"),
                new El(Tag.Div, new CopyText(_origin, "dev.copy")).Class("line"),
                new El(Tag.P, new T("dev.code"), new Text(" ")).Class("muted"),
                new El(Tag.Div, new CopyText(Format(made.Code), "dev.copy")).Class("line"),
                new Muted(new SayAt("dev.valid_until", "when", made.ExpiresAt)),
                new Muted("pairing.replaces")));
        }

        if (_devices.Length == 0)
        {
            page.Add(new Card(null, new EmptyState(Ic.Phone, "dev.none", "dev.none_text")));
        }
        else
        {
            page.Add(new Card("dev.list", new RowList(_devices.Select(d => (IComponent)new ListRow(new Lead(Ic.Phone), new Text(d.Name), new Seen(d),
                new PostButton("", "dev.remove") { ConfirmHref = $"{Address}/{d.Id}/remove", IconName = Ic.Trash })))) { Flush = true });
        }

        page.Add(new Card("dev.connect",
            new Muted("dev.connect_text"),
            new Form(Address, new El(Tag.Div, new Button("dev.make") { IconName = Ic.Key }).Class("form-actions")) { Confirms = MakePairingCode.Purpose }));

        if (_devices.Length > 0) page.Add(new DeleteRow(Address + "/remove-all", "dev.remove_all", "dev.remove_all_sub"));
    }

    // ABCDE-FGHIJ, as the app shows it (the app takes the dash out again).
    internal static string Format(string code) => code.Length == Admin.DeviceStore.CodeLength ? code[..5] + "-" + code[5..] : code;
}

/// <summary>The question before one device is removed: its key stops at once and the iPad has to be connected again. Another person's device is a 404, like one that does not exist.</summary>
[Budget(Calls = 3, Trips = 3)]
[Page(DevicesPage.Address + "/{id:guid}/remove", Perm.Read, MaxBody = 4096)]
internal sealed class DeviceRemovePage(ListDevices list, RemoveDevice remove) : Page
{
    private DeviceRow? _device;

    private static Guid IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var all = await c.Run(list, default);
        if (!all.Ok) { c.Fail(all.Error!); return; }
        var id = IdOf(c);
        _device = all.Value.FirstOrDefault(d => d.Id == id);
        if (_device is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(remove, IdOf(c));
        // another person's device or one that is gone: a 404, the same for both, and nothing is changed
        return done.Ok ? PageResult.Redirect(DevicesPage.Address, "dev.removed") : PageResult.Fail(done.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("dev.remove_title").AddDialog(new ConfirmDialog("dev.remove_title",
            [new Muted(new El(Tag.Strong, new Text(_device?.Name ?? ""))), new Muted("dev.remove_text")],
            "dev.remove", $"{DevicesPage.Address}/{_device?.Id}/remove", DevicesPage.Address));
}

/// <summary>The question before every device of the person is removed (a lost iPad; also after a changed password, which device keys survive on purpose).</summary>
[Budget(Calls = 3, Trips = 3)]
[Page(DevicesPage.Address + "/remove-all", Perm.Read, MaxBody = 4096)]
internal sealed class DevicesRemoveAllPage(RemoveAllDevices removeAll) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(removeAll, default);
        return done.Ok ? PageResult.Redirect(DevicesPage.Address, "dev.removed_all") : PageResult.Fail(done.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("dev.remove_all_title").AddDialog(new ConfirmDialog("dev.remove_all_title", [new Muted("dev.remove_all_text")], "dev.remove_all", DevicesPage.Address + "/remove-all", DevicesPage.Address));
}
