using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Ai;
using JuNotes.Backend.Backup;
using JuNotes.Backend.School;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Api
{
    public sealed record ProfileRequest(string? SystemPrompt, string? Difficulty, string? Tone, bool? Enabled, string? Model, string? Effort);

    public sealed record BackupDto(DateTimeOffset At, string Kind, long Bytes, long? AssetBytes);

    // The administration, for the pages in the toolkit of the base: what the old Razor pages did, as JSON, behind the role admin (declared here, checked in the guard of the base).
    // Nothing school-specific by name and no secret leaves here: The AI settings are the base pages (/settings/connections, /settings/ai).
    internal static class AdminApi
    {
        public static void MapAdminApi(this IEndpointRouteBuilder app)
        {
            var admin = app.MapGroup(WebApi.Prefix + "/admin").RequireRole("admin");

            admin.MapGet("/overview", async (HttpContext ctx, OwnerDirectory owners, HealthService health, BackupService backups, SchoolImportService school, TimeProvider time) =>
            {
                var ct = ctx.RequestAborted;
                var last = backups.Latest();
                return Results.Ok(new
                {
                    databaseReady = await health.IsReadyAsync(ct),
                    claimFailed = owners.ClaimFailed,
                    backup = last is null ? null : new { at = last.At, bytes = last.Bytes },
                    backupOverdue = BackupSchedule.IsOverdue(last?.At, time.GetUtcNow()),
                    school = school.Status,
                });
            });

            admin.MapPost("/school/import", async (HttpContext ctx, SchoolImportService school) => Results.Ok(await school.ImportAsync(ctx.RequestAborted)));

            admin.MapGet("/profiles", async (HttpContext ctx, AiProfileStore store) => Results.Ok(new
            {
                profiles = await store.ListAsync(ctx.RequestAborted),
                difficulties = AiDefaults.Difficulties,
                tones = AiDefaults.Tones,
                efforts = HubAi.Efforts,
            }));

            admin.MapPut("/profiles/{key}", async (string key, ProfileRequest body, HttpContext ctx, AiProfileStore store) =>
            {
                if (await store.GetAsync(key, ctx.RequestAborted) is not { } current)
                {
                    return Error.NotFound().ToHttp();
                }

                var saved = await store.UpdateAsync(current with { SystemPrompt = body.SystemPrompt ?? string.Empty, Difficulty = body.Difficulty ?? string.Empty, Tone = body.Tone ?? string.Empty, Enabled = body.Enabled ?? false, Model = body.Model, Effort = body.Effort }, ctx.RequestAborted);
                return saved ? Results.NoContent() : Error.Invalid("profile.invalid", "The instruction must not be empty, difficulty, tone and effort must be from the list and the model may only have letters, digits and . _ : / - .").ToHttp();
            });

            admin.MapPost("/profiles/{key}/reset", async (string key, HttpContext ctx, AiProfileStore store) =>
                await store.ResetAsync(key, ctx.RequestAborted) ? Results.NoContent() : Error.NotFound().ToHttp());

            admin.MapGet("/backups", async (HttpContext ctx, BackupService backups) =>
            {
                var options = backups.Options;
                var files = BackupFiles.List(options.Directory).Select(file => new BackupDto(file.At, file.Kind.ToString(), file.Bytes,
                    File.Exists(BackupFiles.AssetsArchiveFor(file.Path)) ? new FileInfo(BackupFiles.AssetsArchiveFor(file.Path)).Length : null)).ToList();
                var mirror = await backups.MirrorAsync(ctx.RequestAborted);
                var keyState = options.KeyFile is not { } key || !File.Exists(key) ? "none" : mirror is { IsActive: true, Encrypts: true } ? "with-copies" : "nowhere";
                return Results.Ok(new
                {
                    hour = options.Hour,
                    keep = options.Keep,
                    files,
                    destinations = mirror?.Names ?? [],
                    encrypts = mirror?.Encrypts ?? false,
                    results = (mirror?.Last ?? []).Select(result => new { result.Destination, result.Ok, result.Error }),
                    keyState,
                });
            });

            admin.MapPost("/backups/run", async (HttpContext ctx, BackupService backups) =>
            {
                try
                {
                    var file = await backups.RunAsync(BackupKind.Manual, ctx.RequestAborted);
                    return Results.Ok(new BackupDto(file.At, file.Kind.ToString(), file.Bytes, null));
                }
                catch (BackupFailedException error)
                {
                    return Error.Conflict("backup.failed", error.Message).ToHttp();
                }
            });
        }
    }
}
