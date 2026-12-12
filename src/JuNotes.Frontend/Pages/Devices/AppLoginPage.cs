using System.Text.RegularExpressions;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace JuNotes.Frontend.Devices;

/// <summary>
/// The answer to the iPad app's sign-in window: the one address the page may send the person to, <c>junotes://paired?code=…&amp;state=…</c>. The scheme and the host are fixed here, the code must have the shape of a pairing code
/// and the state the shape the page checked (letters, digits, dash, underscore), so nothing else can get into the address.
/// STOPGAP for the base (C-14, BASE-MOVE.md "the iPad hand-back"): the kit writes only relative, http, https and mailto addresses and <c>PageResult.GoOn</c> only https, so the hand-back to the app's own scheme is built here.
/// </summary>
public static partial class AppHandBack
{
    public const string Scheme = "junotes", Host = "paired";

    [GeneratedRegex("^[A-Z2-7]{10}\\z")]
    private static partial Regex CodeShape();

    public static string Url(string code, string state)
    {
        if (!CodeShape().IsMatch(code) || !AppLoginShapes.IsState(state)) throw new ArgumentException("The hand-back takes a pairing code and a checked state.");
        return $"{Scheme}://{Host}?code={code}&state={state}";
    }
}

/// <summary>
/// The sign-in window of the iPad app (PKCE, S256): the app opens <c>/app-login?state=…&amp;challenge=…</c> in the system's web sign-in window; a person who is signed out first goes through the base's sign-in and comes back here
/// (the pipeline leads to <c>/sign-in?next=…</c>). The page says which app asks and has ONE button; the button is the confirmation of the step (AUTH-15, decision 465: the form names the purpose), so there is no second proof and no age rule for the session.
/// The press makes the pairing code bound to the challenge (<see cref="MakeAppPairingCode"/>) and the answer hands it to the app at the fixed address of <see cref="AppHandBack"/>: a <c>Refresh</c> header (a page answer that moves on by itself, as the kit's
/// own <c>GoOn</c> does, because a 303 from a form is refused by the content policy's form-action) and a link as the fallback. The code goes only into that answer, never into a log, a cookie or an address of this server; the answer is never cached.
/// The app redeems the code at <c>/api/v1/pair</c> with the secret behind the challenge; the code alone is worth nothing. Bad parameters give a plain refusal page, never a code.
/// </summary>
[Budget(Calls = 3, Trips = 3)]
[Page(Address, Perm.Read, MaxBody = 4096, BounceCrossSite = true, NeverFramed = true)]
internal sealed class AppLoginPage(MakeAppPairingCode make) : Page
{
    public const string Address = "/app-login";

    private static readonly Attr RawHref = Attr.Of("href");

    private string? _state, _challenge;
    private string _here = Address;
    private string _person = "";
    private string? _handBack;

    private bool Valid => _state is not null && _challenge is not null;

    // Each value must be given exactly once and have its shape; anything else is a refusal.
    private void Read(PageContext c)
    {
        _here = c.Here;
        var state = c.QueryOnce("state");
        var challenge = c.QueryOnce("challenge");
        _state = AppLoginShapes.IsState(state) ? state : null;
        _challenge = AppLoginShapes.IsChallenge(challenge) ? challenge : null;
    }

    public override ValueTask Load(PageContext c)
    {
        Read(c);
        _person = c.Caller?.Name ?? "";
        if (!Valid) c.Respond(StatusCodes.Status400BadRequest);
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        Read(c);
        if (!Valid) return PageResult.Render(StatusCodes.Status400BadRequest);
        var made = await c.Run(make, new AppPairingInput(_challenge));
        if (!made.Ok) return PageResult.Again(made.Error!);
        _handBack = AppHandBack.Url(made.Value.Code, _state!);
        var response = c.Request.HttpContext.Response;
        response.Headers.CacheControl = "no-store";
        response.Headers["Refresh"] = "0; url=" + _handBack;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("applogin.title").Layout("narrow stack");
        if (_handBack is { } url)
        {
            page.Add(new Card(null,
                new Notice("ok", new T("applogin.done_text")),
                new El(Tag.Div, new El(Tag.A, new Icon(Ic.Check), new T("applogin.back")).Class("btn").Class("primary").Set(RawHref, url)).Class("form-actions")));
            return;
        }

        if (!Valid)
        {
            page.Add(new Card(null, new Notice("warn", new T("applogin.bad"))));
            return;
        }

        page.Add(new Card(null,
            new Muted(new Say("applogin.ask", ("name", _person))),
            new Muted("pairing.replaces"),
            new ProblemNotice(Form.Problem),
            new Form(_here, new El(Tag.Div, new Button("applogin.connect") { IconName = Ic.Phone }).Class("form-actions")) { Confirms = MakeAppPairingCode.Purpose }));
    }
}
