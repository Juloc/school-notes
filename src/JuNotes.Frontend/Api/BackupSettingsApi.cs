using Base.Accounts;
using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Backup;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Api
{
    public sealed record BackupSettingsRequest(string? Code, string? NasPath, string? Passphrase, string? DriveClientId, string? DriveClientSecret);

    public sealed record SecondFactorRequest(string? Code);

    // The settings page of the backups (PLAN-1.0 A7, role admin). Changing where copies go, the passphrase or the Google account needs a fresh code of the administrator's own
    // second factor: whoever holds only a stolen session cannot send the backups somewhere else. Secrets go in, never out.
    internal static class BackupSettingsApi
    {
        // Outside /api/web/v1 on purpose: everything there needs a session (AdminApiTests), and this one is public.
        public const string CallbackPath = "/api/backup-drive/callback";

        public static void MapBackupSettingsApi(this IEndpointRouteBuilder app)
        {
            var admin = app.MapGroup(WebApi.Prefix + "/admin/backups").RequireRole("admin");

            admin.MapGet("/settings", async (HttpContext ctx, BackupSettings settings) =>
            {
                var view = await settings.ViewAsync(ctx.RequestAborted);
                return Results.Ok(new
                {
                    nas = new { path = view.NasPath, source = view.NasSource },
                    passphrase = new { set = view.PassphraseSet, source = view.PassphraseSource, minLength = BackupSettings.MinPassphrase },
                    drive = new { clientId = view.DriveClientId, secretSet = view.DriveSecretSet, connected = view.DriveConnected, source = view.DriveSource, redirectUri = RedirectUri(ctx) },
                    // Why no copy goes to the NAS or Drive (no passphrase, or one that cannot be read), or null.
                    held = view.CopiesHeld,
                    results = view.Results.Select(result => new { destination = result.Destination, ok = result.Ok, error = result.Error, at = result.At }),
                });
            });

            admin.MapPut("/settings", async (BackupSettingsRequest body, HttpContext ctx, BackupSettings settings, FreshSecondFactor factor, AuditStore audit) =>
            {
                if (await factor.CheckAsync(ctx, body.Code) is { } refused)
                {
                    return refused.ToHttp();
                }

                // There is no way to take the passphrase away: copies never leave without one (owner's rule of 29.11.2026); a new one replaces it.
                var (code, changed) = await settings.SaveAsync(body.NasPath, body.Passphrase, body.DriveClientId, body.DriveClientSecret, ctx.RequestAborted);
                if (code is not null)
                {
                    return Error.Invalid(code, code switch
                    {
                        "backup.nas_missing" => "The NAS folder must be a full path to a folder that exists on the server.",
                        "backup.nas_own" => "The NAS folder must not be the server's own folder of backups or files.",
                        _ => $"The passphrase needs at least {BackupSettings.MinPassphrase} characters.",
                    }).ToHttp();
                }

                // Which parts changed, never the values.
                if (changed.Count > 0)
                {
                    await audit.AddAsync(ctx.Person().UserName, "backup.settings_changed", ctx.ClientIp(), string.Join(", ", changed), ctx.RequestAborted);
                }

                return Results.NoContent();
            });

            // Starts the sign-in at Google: the page sends the browser to the address it gets back.
            admin.MapPost("/drive/connect", async (SecondFactorRequest body, HttpContext ctx, BackupSettings settings, FreshSecondFactor factor, DriveSignIns flows, GoogleDriveAuth google) =>
            {
                if (await settings.ClientAsync(ctx.RequestAborted) is not { } client)
                {
                    return Error.Conflict("backup.drive_client", "Enter the client id and secret of your Google app first.").ToHttp();
                }

                if (await factor.CheckAsync(ctx, body.Code) is { } refused)
                {
                    return refused.ToHttp();
                }

                var (state, flow) = flows.Start(RedirectUri(ctx), ctx.Person().UserName);
                ctx.Response.Cookies.Append(DriveSignIns.Cookie, state, new CookieOptions
                {
                    HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = CallbackPath, MaxAge = DriveSignIns.Lifetime, IsEssential = true,
                });
                return Results.Ok(new { url = google.AuthorizeUrl(client.ClientId, flow.RedirectUri, state, flow.Verifier) });
            });

            admin.MapDelete("/drive", async (HttpContext ctx, BackupSettings settings, GoogleDriveAuth google, AuditStore audit) =>
            {
                if (await settings.DisconnectDriveAsync(ctx.RequestAborted) is { Length: > 0 } token)
                {
                    await google.RevokeAsync(token, ctx.RequestAborted);
                }

                await audit.AddAsync(ctx.Person().UserName, "backup.drive_disconnected", ctx.ClientIp(), null, ctx.RequestAborted);
                return Results.NoContent();
            });

            // Google's way back. Public (Google's redirect is a navigation from another site and does not carry the strict session cookie): it does something only with the
            // state of a sign-in an administrator started here, in the same browser (the Lax cookie), within ten minutes, once. It answers with a page that leads back to the
            // administration, so that page is opened from this site and gets the session again.
            app.MapGet(CallbackPath, async (string? code, string? state, string? error, HttpContext ctx, BackupSettings settings, DriveSignIns flows, GoogleDriveAuth google, AuditStore audit) =>
            {
                var flow = flows.Take(state, ctx.Request.Cookies[DriveSignIns.Cookie]);
                ctx.Response.Cookies.Delete(DriveSignIns.Cookie, new CookieOptions { Secure = ctx.Request.IsHttps, Path = CallbackPath, SameSite = SameSiteMode.Lax, HttpOnly = true });
                if (flow is null || string.IsNullOrEmpty(code) || error is not null || await settings.ClientAsync(ctx.RequestAborted) is not { } client)
                {
                    return Back("failed");
                }

                try
                {
                    var refresh = await google.RefreshTokenAsync(client.ClientId, client.ClientSecret, flow.RedirectUri, code, flow.Verifier, ctx.RequestAborted);
                    var folder = await google.CreateFolderAsync(client.ClientId, client.ClientSecret, refresh, ctx.RequestAborted);
                    await settings.ConnectDriveAsync(refresh, folder, ctx.RequestAborted);
                }
                // Google not answering in time is a failure like any other (the client gives up after 30 seconds); only the browser going away is not.
                catch (Exception failure) when (failure is IOException or HttpRequestException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException
                    || (failure is OperationCanceledException && !ctx.RequestAborted.IsCancellationRequested))
                {
                    await audit.AddAsync(flow.UserName, "backup.drive_connect_failed", ctx.ClientIp(), failure.GetType().Name, ctx.RequestAborted);
                    return Back("failed");
                }

                await audit.AddAsync(flow.UserName, "backup.drive_connected", ctx.ClientIp(), null, ctx.RequestAborted);
                return Back("connected");
            });
        }

        // Where Google sends the browser back: this server's own address as the browser sees it (behind a trusted proxy, its forwarded scheme and host).
        private static string RedirectUri(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}{CallbackPath}";

        // A page without script (the policy of the base allows none inline) that goes on to the administration at once.
        private static IResult Back(string outcome) => Results.Content(
            $"""<!doctype html><html lang="de"><head><meta charset="utf-8"><meta http-equiv="refresh" content="0;url=/#/admin/backups/drive/{outcome}"><title>Notes</title></head><body><p><a href="/#/admin/backups/drive/{outcome}">Weiter zur Verwaltung</a></p></body></html>""",
            "text/html; charset=utf-8");
    }
}
