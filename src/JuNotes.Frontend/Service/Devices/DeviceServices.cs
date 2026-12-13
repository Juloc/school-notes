using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Service;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Devices;

// The devices of the person who is signed in and the ways to connect an iPad (slice 6, BASE-MOVE.md), as services of the base. Every one works on the person's OWN devices only (the caller's
// UserId goes into every statement of DeviceStore): another person's device is a NotFound like one that does not exist. All of them are Op.Execute because DeviceStore (the one store the
// /api/v1 door uses too) owns its connections; nothing of it is a tool (a device key is the person's own business, never the AI's). Nothing here ever returns a token or a hash.

/// <summary>A device of the person as the page shows it: name and times, never an address, a token or a hash.</summary>
public sealed record DeviceRow(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset? LastSeen);

/// <summary>A pairing code, shown once. <see cref="Code"/> is the plain code (it is stored only as a hash).</summary>
public sealed record NewPairingCode(string Code, DateTimeOffset ExpiresAt);

/// <summary>The challenge of the app that opened its sign-in window (PKCE, S256: base64url of a SHA-256, 43 characters).</summary>
public sealed record AppPairingInput(string? Challenge);

/// <summary>The shapes of what the app's sign-in window sends. The app makes a state of 32 letters and digits and a challenge of 43 base64url characters; anything else is refused before it goes anywhere.</summary>
public static partial class AppLoginShapes
{
    [GeneratedRegex("^[A-Za-z0-9_-]{43}\\z")]
    private static partial Regex ChallengeShape();

    [GeneratedRegex("^[A-Za-z0-9_-]{16,128}\\z")]
    private static partial Regex StateShape();

    public static bool IsChallenge(string? value) => value is not null && ChallengeShape().IsMatch(value);

    public static bool IsState(string? value) => value is not null && StateShape().IsMatch(value);
}

/// <summary>The person's own devices that still work, newest first.</summary>
[NoTool("A device key is the person's own business; the AI does not list or manage it.")]
public sealed class ListDevices(DeviceStore store) : Service<None, DeviceRow[]>
{
    public override ServiceInfo Info => new(Op.Execute, Perm.Read);

    protected override async ValueTask<Result<DeviceRow[]>> Run(Call<None> c)
    {
        var list = await store.ListAsync(c.UserId, c.Ct);
        return list.Select(d => new DeviceRow(d.Id, d.Name, d.CreatedAt, d.LastSeen)).ToArray();
    }
}

/// <summary>
/// A one-time code to type into the iPad (ten minutes, once; a new one replaces the old). It hands out the way to a key that reaches beyond the app, so it declares a step-up (AUTH-15): the button of the form
/// that posts to it is the confirmation (decision 465), nothing more is asked.
/// </summary>
[NoTool("A pairing code hands out a device key; never the AI.")]
public sealed class MakePairingCode(DeviceStore store, AuditStore audit) : Service<None, NewPairingCode>
{
    public const string Purpose = "pairing.code";

    public override ServiceInfo Info => new(Op.Execute, Perm.Read) { StepUp = Purpose, Secret = true };

    protected override async ValueTask<Result<NewPairingCode>> Run(Call<None> c)
    {
        var (code, expires) = await store.NewCodeAsync(c.UserId, c.Ct);
        await audit.AddAsync(c.Caller.Name, "pairing.code_made", c.Client.Ip, null, c.Ct);
        return new NewPairingCode(code, expires);
    }
}

/// <summary>
/// The code for the iPad app's own sign-in window, bound to the app's challenge: only the app that holds the secret behind the challenge can redeem it at <c>/api/v1/pair</c> (PKCE), so whoever catches the code on its way back
/// cannot use it. Like <see cref="MakePairingCode"/> it declares a step-up and the button of the page's form is the confirmation.
/// </summary>
[NoTool("A pairing code hands out a device key; never the AI.")]
public sealed class MakeAppPairingCode(DeviceStore store, AuditStore audit) : Service<AppPairingInput, NewPairingCode>
{
    public const string Purpose = "pairing.app";

    public override ServiceInfo Info => new(Op.Execute, Perm.Read) { StepUp = Purpose, Secret = true };

    protected override Error? Validate(AppPairingInput input) =>
        AppLoginShapes.IsChallenge(input.Challenge) ? null : Error.Invalid("pairing.no_challenge", "Open this page from the app.");

    protected override async ValueTask<Result<NewPairingCode>> Run(Call<AppPairingInput> c)
    {
        var (code, expires) = await store.NewCodeAsync(c.UserId, c.Ct, c.In.Challenge);
        await audit.AddAsync(c.Caller.Name, "pairing.code_made", c.Client.Ip, "sign-in window of the app", c.Ct);
        return new NewPairingCode(code, expires);
    }
}

/// <summary>Removes one device of the person: its key stops at once. A device of somebody else, or one that is not there, is NotFound.</summary>
[NoTool("Removing a device is the person's own step, on a page with a question first.")]
public sealed class RemoveDevice(DeviceStore store, AuditStore audit) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, Perm.Read) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await store.RemoveAsync(c.UserId, c.In, c.Ct) is not { } name)
        {
            return Error.NotFound();
        }

        await audit.AddAsync(c.Caller.Name, "device.removed", c.Client.Ip, "device " + name, c.Ct);
        return default(None);
    }
}

/// <summary>Removes every device of the person (the remedy for a lost iPad, and for a changed password: device keys survive those on purpose). How many there were.</summary>
[NoTool("Removing all devices is the person's own step, on a page with a question first.")]
public sealed class RemoveAllDevices(DeviceStore store, AuditStore audit) : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Execute, Perm.Read) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<int>> Run(Call<None> c)
    {
        var removed = (await store.RevokeAllAsync(c.UserId, c.Ct))?.Revoked ?? 0;
        await audit.AddAsync(c.Caller.Name, "device.removed_all", c.Client.Ip, $"{removed} device(s)", c.Ct);
        return removed;
    }
}
