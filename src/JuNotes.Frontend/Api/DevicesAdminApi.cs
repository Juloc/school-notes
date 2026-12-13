using Base.Accounts;
using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Backup;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Api
{
    public sealed record SharedTokenRequest(string? Code);

    public sealed record PersonDevicesDto(Guid Id, string Name, string State, int Devices, bool AiEnabled);

    public sealed record PurgeRequest(long? Rows, long? Files);

    public sealed record NotesCountDto(IReadOnlyDictionary<string, long> Rows, long LiveRows, long DeletedRows, long Files, long Devices, long Shares);

    // The administration of devices (role admin): how many devices each person has, taking them all back, and the switch of the shared token. The administrator never sees a token,
    // a name of a device or an address of one here. Switching the shared token off or on needs a fresh code of the administrator's own second factor.
    internal static class DevicesAdminApi
    {
        public static void MapDevicesAdminApi(this IEndpointRouteBuilder app)
        {
            var admin = app.MapGroup(WebApi.Prefix + "/admin").RequireRole("admin");

            admin.MapGet("/devices", async (HttpContext ctx, DeviceStore devices, Npgsql.NpgsqlDataSource data) =>
            {
                // off = no ai.enabled = true (the switch of the base, HubAi.EnabledKey)
                var on = new HashSet<Guid>();
                await using (var command = data.CreateCommand("select user_id from user_settings where key = $1 and value = 'true'::jsonb"))
                {
                    command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = HubAi.EnabledKey });
                    await using var reader = await command.ExecuteReaderAsync(ctx.RequestAborted);
                    while (await reader.ReadAsync(ctx.RequestAborted))
                    {
                        on.Add(reader.GetGuid(0));
                    }
                }
                return Results.Ok(new { people = (await devices.CountsAsync(ctx.RequestAborted)).Select(person => new PersonDevicesDto(person.Id, person.Name, person.State, person.Devices, on.Contains(person.Id))).ToList() });
            });

            // All devices of a person at once: they get 401 with the next request. Nothing is asked (it only takes keys away); the page asks before.
            admin.MapPost("/people/{id:guid}/devices/revoke", async (Guid id, HttpContext ctx, DeviceStore devices, AuditStore audit) =>
            {
                if (await devices.RevokeAllAsync(id, ctx.RequestAborted) is not var (revoked, name))
                {
                    return Error.NotFound().ToHttp();
                }

                await audit.AddAsync(ctx.Person().UserName, "device.revoked_by_admin", ctx.ClientIp(), $"{revoked} device(s) of {name}", ctx.RequestAborted);
                return Results.Ok(new { revoked });
            });

            // What a person has here, before her notes are deleted for good (ARCHITECTURE 10.3, PLAN-1.0 A5). Counts only, never a title or a content.
            admin.MapGet("/people/{id:guid}/notes", async (Guid id, HttpContext ctx, DeviceStore devices, PersonNotes notes) =>
                await devices.NameOfAsync(id, ctx.RequestAborted) is null ? Error.NotFound().ToHttp() : Results.Ok(Dto(await notes.CountAsync(id, ctx.RequestAborted))));

            // Deletes all notes of a person for good, so the administration of the base can delete her afterwards. The page asks twice, the second time with the numbers, and
            // sends them: if they are no longer the numbers, nothing happens (409). A backup by hand comes first; if it fails, nothing is deleted. Not one's own notes.
            admin.MapPost("/people/{id:guid}/notes/purge", async (Guid id, PurgeRequest body, HttpContext ctx, DeviceStore devices, PersonNotes notes, BackupService backups, AuditStore audit) =>
            {
                var ct = ctx.RequestAborted;
                if (await devices.NameOfAsync(id, ct) is not { } name)
                {
                    return Error.NotFound().ToHttp();
                }

                if (id == ctx.Person().UserId)
                {
                    return Error.Conflict("person.self", "Your own notes are not deleted here.").ToHttp();
                }

                if (body.Rows is not { } rows || body.Files is not { } files)
                {
                    return Error.Invalid("person.confirm", "Send the numbers you confirmed.").ToHttp();
                }

                try
                {
                    await backups.RunAsync(BackupKind.Manual, ct);
                }
                catch (BackupFailedException)
                {
                    return Error.Conflict("backup.failed", "The backup before deleting failed; nothing was deleted.").ToHttp();
                }

                if (await notes.PurgeAsync(id, rows, files, ct) is not { } deleted)
                {
                    return Error.Conflict("person.changed", "The notes of this person changed since you looked; nothing was deleted. Look at the numbers again.").ToHttp();
                }

                await audit.AddAsync(ctx.Person().UserName, "person.notes_deleted", ctx.ClientIp(), $"of {name}: {deleted.LiveRows} row(s), {deleted.DeletedRows} deleted row(s), {deleted.Files} file(s), {deleted.Devices} device(s), {deleted.Shares} share(s)", ct);
                return Results.Ok(Dto(deleted));
            });

            admin.MapGet("/shared-token", async (HttpContext ctx, SharedToken token, SyncAccess access, DeviceStore devices, OwnerDirectory owners) => Results.Ok(await Describe(token, access, devices, owners, ctx.RequestAborted)));

            admin.MapPost("/shared-token/off", async (SharedTokenRequest body, HttpContext ctx, SharedToken token, SyncAccess access, DeviceStore devices, OwnerDirectory owners, FreshSecondFactor factor, AuditStore audit) =>
            {
                // The shared token stands for one person (the pinned one). Without a device of that person seen with a key of its own, switching it off would shut that person's
                // iPad out; a device of somebody else says nothing about it. Asked before the code, so the code is not spent on something that cannot happen.
                if (await devices.SeenRecentlyAsync(await owners.PinnedAsync(ctx.RequestAborted), ctx.RequestAborted) == 0)
                {
                    return Error.Conflict("sharedtoken.no_device", "The person the shared token stands for has no device with a key of its own seen in the last 30 days; switching it off would shut that iPad out.").ToHttp();
                }

                if (await factor.CheckAsync(ctx, body.Code) is { } refused)
                {
                    return refused.ToHttp();
                }

                var state = await token.StateAsync(ctx.RequestAborted);
                await token.SetOffAsync(true, ctx.RequestAborted);
                await audit.AddAsync(ctx.Person().UserName, "sharedtoken.off", ctx.ClientIp(), $"{state.RecentAddresses} address(es) had used it in the last 30 days", ctx.RequestAborted);
                return Results.Ok(await Describe(token, access, devices, owners, ctx.RequestAborted));
            });

            // Back on only while the environment still carries the token: a token that is not there cannot be switched on.
            admin.MapPost("/shared-token/on", async (SharedTokenRequest body, HttpContext ctx, SharedToken token, SyncAccess access, DeviceStore devices, OwnerDirectory owners, FreshSecondFactor factor, AuditStore audit) =>
            {
                if (!access.IsConfigured)
                {
                    return Error.Conflict("sharedtoken.not_configured", "The server has no shared token in its environment any more, so it cannot be switched on.").ToHttp();
                }

                if (await factor.CheckAsync(ctx, body.Code) is { } refused)
                {
                    return refused.ToHttp();
                }

                await token.SetOffAsync(false, ctx.RequestAborted);
                await audit.AddAsync(ctx.Person().UserName, "sharedtoken.on", ctx.ClientIp(), null, ctx.RequestAborted);
                return Results.Ok(await Describe(token, access, devices, owners, ctx.RequestAborted));
            });
        }

        // devicesSeen: the devices of the person the shared token stands for (all devices while nobody is pinned), so the page and the switch agree.
        private static async Task<object> Describe(SharedToken token, SyncAccess access, DeviceStore devices, OwnerDirectory owners, CancellationToken ct)
        {
            var state = await token.StateAsync(ct);
            return new { configured = access.IsConfigured, enabled = !await token.IsOffAsync(ct), recentAddresses = state.RecentAddresses, lastUse = state.LastUse, devicesSeen = await devices.SeenRecentlyAsync(await owners.PinnedAsync(ct), ct) };
        }

        private static NotesCountDto Dto(NotesCount count) => new(count.Rows, count.LiveRows, count.DeletedRows, count.Files, count.Devices, count.Shares);
    }
}
