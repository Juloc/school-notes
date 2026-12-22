using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Base.Accounts;
using Base.Web.Auth;
using JuNotes.Backend.Ai;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Backup;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.School;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;
using JuNotes.Integrations.Codex;
using JuNotes.Integrations.Paperless;

namespace JuNotes.Frontend.Api
{
    // /api/v1 is the contract with the iPad app and an own door of the base (SEC-07, declared in BaseAppOptions.Doors): the guard of the base asks neither for its header
    // nor for an origin, never reads a session cookie there and sets no identity, and lets a request through only when the check below says yes. The check is the
    // instance token, and the token opens nothing else; a session opens nothing here. Only /status is open.
    public static class V1Door
    {
        // Moved here from WebApi.cs, which is not compiled until slice 6 (BASE-MOVE.md).
        public sealed record ResetRequest(DateTimeOffset? At);

        public const string Prefix = "/api/v1";

        // The largest body of a request at this door: what Kestrel allowed before (a scan or a PDF is at most 20 MB, a batch of changes less).
        public const long MaxBodyBytes = 30_000_000;

        private const string OwnerKey = "notes.token-owner";

        // The check of the door. Only /status (the exact path) is open, and POST /api/v1/pair (below). Everything else needs a token, and a right token gets through unless its address is locked (TokenBrake.IsLocked);
        // wrong ones are counted per address (TokenBrake). A device token (nt1_...) is looked for first and stands for its person; otherwise the instance token is checked,
        // which stands for the person written down once (OwnerDirectory). If the token has no person any more the door says 401.
        public static async ValueTask<bool> CheckAsync(HttpContext context)
        {
            if (context.Request.Path.Equals(Prefix + "/status", StringComparison.OrdinalIgnoreCase) || IsPairRequest(context.Request))
            {
                return true;
            }

            var services = context.RequestServices;
            var address = context.ClientIp();
            var header = context.Request.Headers.Authorization.ToString();
            if (header.StartsWith(DeviceBearer, StringComparison.Ordinal))
            {
                // A device token. One that is unknown, removed or of a blocked person falls through to the old check, which it fails: counted like any wrong token.
                var device = await services.GetRequiredService<DeviceStore>().FindAsync(header[BearerPrefix.Length..], address, context.RequestAborted);
                if (device is not null)
                {
                    context.Items[OwnerKey] = await services.GetRequiredService<OwnerDirectory>().ForDeviceAsync(device, context.RequestAborted);
                    return true;
                }
            }

            // An address that sent more than ten wrong tokens in a minute is refused for the rest of that minute, before the token is compared (the answer is the guard's 401),
            // so a right token from it is not let in either. A device token above is not affected, and another address is not.
            var brake = services.GetRequiredService<TokenBrake>();
            if (brake.IsLocked(address))
            {
                return false;
            }

            // The instance token is looked at next: a right one gets through unless its address is locked (above). Only wrong ones are counted (and, past ten a minute from one address, written to the log once an hour).
            var access = services.GetRequiredService<SyncAccess>();
            if (!access.IsConfigured || !access.IsAuthorized(header))
            {
                brake.Failed(address);
                return false;
            }

            // The right shared token, but the administrator has switched it off: 401, and not counted as a wrong token (it is not one). Devices with their own token are not affected.
            var sharedToken = services.GetRequiredService<SharedToken>();
            if (await sharedToken.IsOffAsync(context.RequestAborted))
            {
                sharedToken.Refused(address);
                return false;
            }

            var owner = await services.GetRequiredService<OwnerDirectory>().TokenOwnerAsync(context.RequestAborted);
            if (owner.State == TokenState.Refused)
            {
                return false;
            }

            // Counted only once the token was let in: an iPad that keeps knocking for a blocked person has not "used" it.
            await sharedToken.SeenAsync(address, context.RequestAborted);

            context.Items[OwnerKey] = owner;
            return true;
        }

        private const string BearerPrefix = "Bearer ";
        private const string DeviceBearer = BearerPrefix + DeviceStore.TokenPrefix;

        // The one exception of the door besides /status: exactly this path (no prefix, no trailing slash, no other spelling) and only POST. The endpoint refuses what is left to refuse.
        private static bool IsPairRequest(HttpRequest request) => HttpMethods.IsPost(request.Method) && string.Equals(request.Path.Value, PairPath, StringComparison.Ordinal);

        public const string PairPath = Prefix + "/pair";

        private static TokenOwner OwnerOf(HttpContext context) => (TokenOwner)context.Items[OwnerKey]!;

        // The person for a sync or file request: null while no account exists (as it was); the door has already refused a token without a person.
        private static Guid? PersonId(HttpContext context) => OwnerOf(context).Person?.Id;

        // The answers are written as they always were: the options of the framework (camel case, its own escaping) with the nulls kept. The base leaves the nulls
        // out of its own answers, and the app, which has never heard of that, would no longer find them.
        private static JsonSerializerOptions _options = new(JsonSerializerDefaults.Web);

        private static IResult Json<T>(T value) => Results.Json(value, _options);

        public static void MapV1(this WebApplication app)
        {
            _options = new JsonSerializerOptions(app.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
            Map(app);
        }

        // The AI of the installation (one account, one daily limit, the sandbox question not settled), the school feed (one for everybody) and the Paperless archive (the
        // administrator's) are held once for the whole installation. A device of an ordinary member does not get at them; the shared token and the administrators do.
        private static async ValueTask<object?> OnlyWhatIsHeldForEverybody(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
            => invocation.HttpContext.Items[OwnerKey] is TokenOwner { Privileged: true }
                ? await next(invocation)
                : Results.Problem("Diese Funktion ist für dein Konto noch nicht freigegeben.", statusCode: 403);

        private sealed record AiSwitchRequest(bool? Enabled);

        // Off for this person: no AI at all, whatever else would allow it.
        private static async ValueTask<object?> AiMustBeOn(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
        {
            var context = invocation.HttpContext;
            if (PersonId(context) is { } person && !await context.RequestServices.GetRequiredService<AiSwitch>().IsOnAsync(person, context.RequestAborted))
            {
                return Results.Problem("Die KI ist für dein Konto ausgeschaltet. Du kannst sie unter Einstellungen wieder einschalten.", statusCode: 403);
            }

            return await next(invocation);
        }

        // verifier (additive): the secret of the app, for a code from its sign-in window.
        private sealed record PairRequest(string? Code, string? DeviceName, string? Verifier = null);

        private const int PairBodyLimit = 2048;

        // Pairing (ARCHITECTURE 10.1): the person has a one-time code from their settings and gives it with the name of the device; the answer is the device token, once.
        // This is the only path of the door that answers without a token, so every refusal looks the same (401 with one body): a code that never was, one that ran out, one
        // already used, a request over http, a body that is not ours. After three wrong codes from an address even a right one is refused for the rest of the minute (429).
        private static async Task<IResult> PairAsync(HttpContext context, DeviceStore devices, TokenBrake brake, AuditStore audit, CancellationToken ct)
        {
            var address = context.ClientIp();
            if (brake.PairWait(address) is > 0 and var wait)
            {
                context.Response.Headers.RetryAfter = wait.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Problem("Too many wrong codes. Try again in a minute.", statusCode: 429);
            }

            // Not over https: refused before the code is looked at, so a code that was sent in the clear stays unspent (and nobody has learned anything about it).
            if (!ArrivedSecurely(context))
            {
                return PairRefused();
            }

            var request = await ReadPairRequestAsync(context.Request, ct);
            var paired = request is null ? null : await devices.RedeemAsync(request.Code, request.DeviceName, address, ct, request.Verifier);
            if (paired is null)
            {
                brake.PairFailed(address);
                return PairRefused();
            }

            await audit.AddAsync(paired.PersonName, "device.paired", address, "device " + DeviceStore.CleanName(request!.DeviceName), ct);
            // personId (additive): the app keeps it, so it does not mix the notebooks of two people on one iPad.
            return Json(new { token = paired.Token, deviceId = paired.DeviceId, personName = paired.PersonName, personId = paired.PersonId, api = 1 });
        }

        private static IResult PairRefused() => Results.Problem("The code is not valid or has expired.", statusCode: 401);

        // https as the server sees it (the base believes X-Forwarded-Proto only from its trusted proxies), or the machine itself under the name localhost (development and tests).
        private static bool ArrivedSecurely(HttpContext context) =>
            context.Request.IsHttps
            || (string.Equals(context.Request.Host.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                && (context.Connection.RemoteIpAddress is null || System.Net.IPAddress.IsLoopback(context.Connection.RemoteIpAddress)));

        // At most 2 KB, read here and not through the binding of the framework: this path is open, and the door allows 30 MB for the others.
        private static async Task<PairRequest?> ReadPairRequestAsync(HttpRequest request, CancellationToken ct)
        {
            if (request.ContentLength is > PairBodyLimit)
            {
                return null;
            }

            var buffer = new byte[PairBodyLimit + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(total), ct)) > 0)
            {
                total += read;
            }

            if (total > PairBodyLimit)
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<PairRequest>(buffer.AsSpan(0, total), _options);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static void Map(IEndpointRouteBuilder endpoints)
        {
            // pairing (additive): this server pairs devices (POST /api/v1/pair, and the sign-in window of the app at /app-login); an older app ignores the field.
            endpoints.MapGet("/api/v1/status", () => Json(new { name = "JuNotes", version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0", api = 1, pairing = true }));

            endpoints.MapPost(PairPath, PairAsync);

            var secured = endpoints.MapGroup("/api/v1");
            // Giving the old rows to their owner did not work (logged, tried again at the next start): no sync on rows nobody owns.
            secured.AddEndpointFilter(async (invocation, next) => invocation.HttpContext.Items[OwnerKey] is TokenOwner { State: TokenState.Pending }
                ? Results.Problem("The server is not ready: the notes are not assigned yet. Try again later.", statusCode: 503)
                : await next(invocation));
            // The app's "Abmelden": the device removes itself, with its own token (additive). The shared token is not a device and cannot sign out: 409.
            secured.MapDelete("/device", async (HttpContext context, DeviceStore devices, AuditStore audit, CancellationToken ct) =>
            {
                var header = context.Request.Headers.Authorization.ToString();
                if (!header.StartsWith(DeviceBearer, StringComparison.Ordinal))
                {
                    return Results.Problem("Only a device with a key of its own can sign out.", statusCode: 409);
                }

                if (await devices.SignOutAsync(header[BearerPrefix.Length..], ct) is not { } removed)
                {
                    return Results.NotFound();
                }

                await audit.AddAsync(removed.Person, "device.signed_out", context.ClientIp(), "device " + removed.Device, ct);
                return Results.NoContent();
            });

            var sync = secured.MapGroup("/sync");
            sync.MapPost("/push", async (PushRequest request, HttpContext context, SyncService service, ISecurityLog log, CancellationToken ct) =>
            {
                try
                {
                    return Json(await service.PushAsync(request, OwnerOf(context).Person, log, ct));
                }
                catch (SyncValidationException error)
                {
                    return Results.Problem(error.Message, statusCode: 400);
                }
            });
            sync.MapGet("/info", (BackupService backup, TimeProvider time) => Json(new { serverTime = time.GetUtcNow(), lastBackupAt = backup.Latest()?.At }));
            sync.MapGet("/pull", async (long? since, int? limit, HttpContext context, SyncService service, CancellationToken ct) => Json(await service.PullAsync(since ?? 0, limit ?? SyncService.MaxChanges, PersonId(context), ct)));

            // Resetting a notebook to an earlier state (PLAN-1.0 A6), additive: for the device's own person only, a notebook of somebody else is a 404 like none.
            var notebookApi = secured.MapGroup("/notebooks");
            notebookApi.MapGet("/{id:guid}/history", async (Guid id, HttpContext context, NotebookHistory history, CancellationToken ct) =>
                await history.MomentsAsync(id, PersonId(context), ct) is { } moments ? Json(new { moments }) : Results.NotFound());
            notebookApi.MapPost("/{id:guid}/reset", async (Guid id, ResetRequest body, HttpContext context, NotebookHistory history, AuditStore audit, CancellationToken ct) =>
            {
                if (body.At is not { } at)
                {
                    return Results.Problem("Name the moment to go back to.", statusCode: 400);
                }

                var (result, refusal) = await history.ResetAsync(id, PersonId(context), at, ct);
                if (result is null)
                {
                    return refusal == ResetRefusal.NotFound ? Results.NotFound() : Results.Problem("Only the last thirty days, and not before the notebook existed.", statusCode: 409);
                }

                await audit.AddAsync(OwnerOf(context).Person?.Name ?? "app", "notebook.reset", context.ClientIp(), $"notebook {id} to {at:u}: {result.Restored} restored, {result.Removed} removed", ct);
                return Json(result);
            });

            var schoolApi = secured.MapGroup("/school").AddEndpointFilter(OnlyWhatIsHeldForEverybody);
            schoolApi.MapGet("/status", (SchoolImportService import) => Json(import.Status));
            schoolApi.MapGet("/news", async (int? limit, SchoolStore store, CancellationToken ct) => Json(await store.NewsAsync(limit ?? 20, ct)));

            // The timetable is each person's own (also a member's device): the events of the token's person only, never another's.
            secured.MapGroup("/school").MapGet("/calendar", async (DateTimeOffset? from, DateTimeOffset? to, HttpContext context, SchoolStore store, TimeProvider time, CancellationToken ct) =>
            {
                var start = from ?? time.GetUtcNow().AddDays(-1);
                var end = to ?? start.AddDays(14);
                return end <= start || end - start > TimeSpan.FromDays(366)
                    ? Results.Problem("The range must be positive and at most a year.", statusCode: 400)
                    : Json(await store.EventsAsync(PersonId(context), start, end, ct));
            });

            var assetApi = secured.MapGroup("/assets");
            assetApi.MapPut("/{id:guid}", async (Guid id, HttpRequest request, HttpContext context, AssetService assets, CancellationToken ct) =>
            {
                try
                {
                    // A file of somebody else is left alone and the answer is the same as for a stored one.
                    await assets.SaveAsync(id, request.Body, PersonId(context), ct);
                    return Results.NoContent();
                }
                catch (AssetException error)
                {
                    return Results.Problem(error.Message, statusCode: error.StatusCode);
                }
            });
            // Her own files, and the files that occur in a notebook shared with her (PLAN-1.0 H1): the share is asked at every request, the file has to be the sharer's.
            assetApi.MapMethods("/{id:guid}", ["HEAD"], async (Guid id, HttpContext context, AssetService assets, ShareStore shares, CancellationToken ct) =>
            {
                var person = PersonId(context);
                if (await assets.ExistsAsync(id, person, ct))
                {
                    return Results.Ok();
                }

                return person is { } who && await shares.OwnerOfSharedAssetAsync(who, id, ct) is { } sharer && await assets.ExistsAsync(id, sharer, ct) ? Results.Ok() : Results.NotFound();
            });
            assetApi.MapGet("/{id:guid}", async (Guid id, HttpContext context, AssetService assets, ShareStore shares, CancellationToken ct) =>
            {
                var person = PersonId(context);
                var file = await assets.OpenAsync(id, person, ct);
                if (file is null && person is { } who && await shares.OwnerOfSharedAssetAsync(who, id, ct) is { } sharer)
                {
                    file = await assets.OpenAsync(id, sharer, ct);
                }

                return file is { } found ? Results.Stream(found.Stream, found.ContentType, enableRangeProcessing: true) : Results.NotFound();
            });

            // The switch for all AI functions of the person (PLAN-1.0 D3), additive: the app reads and sets its own person's.
            secured.MapGet("/me/ai", async (HttpContext context, AiSwitch ai, CancellationToken ct) =>
                Json(new { enabled = PersonId(context) is not { } person || await ai.IsOnAsync(person, ct) }));
            secured.MapPut("/me/ai", async (AiSwitchRequest body, HttpContext context, AiSwitch ai, AuditStore audit, CancellationToken ct) =>
            {
                if (PersonId(context) is not { } person || body.Enabled is not { } enabled)
                {
                    return Results.Problem("There is no person to set it for, or no value.", statusCode: 409);
                }

                await ai.SetAsync(person, enabled, ct);
                await audit.AddAsync(OwnerOf(context).Person?.Name ?? "app", enabled ? "ai.switched_on" : "ai.switched_off", context.ClientIp(), null, ct);
                return Json(new { enabled });
            });

            var aiApi = secured.MapGroup("/ai").AddEndpointFilter(OnlyWhatIsHeldForEverybody).AddEndpointFilter(AiMustBeOn);
            aiApi.MapGet("/profiles", async (AiProfileStore store, CancellationToken ct) => Json((await store.ListAsync(ct)).Select(profile => new { profile.Key, profile.Name, profile.Enabled })));
            aiApi.MapPost("/{task}", async (string task, AiRequest request, HttpContext context, LearningService learning, CancellationToken ct) =>
            {
                try
                {
                    return Json(await learning.RunAsync(task, request, PersonId(context), ct));
                }
                catch (AiRequestException error)
                {
                    return Results.Problem(error.Message, statusCode: 400);
                }
                catch (AiRefusedException error)
                {
                    return Results.Problem(error.Message, statusCode: error.StatusCode);
                }
                catch (CodexUnavailableException)
                {
                    return Results.Problem("Die KI ist auf dem Server noch nicht eingerichtet.", statusCode: 503);
                }
                catch (CodexFailedException error)
                {
                    return Results.Problem(error.Message, statusCode: 502);
                }
            });

            var exportApi = secured.MapGroup("/export").AddEndpointFilter(OnlyWhatIsHeldForEverybody);
            exportApi.MapGet("/status", (PaperlessOptions paperless) => Json(new { paperless = paperless.IsConfigured }));
            // The finished PDF of a notebook goes to Paperless as an archive copy: the body is the PDF, the title and tags come in the query.
            exportApi.MapPost("/paperless", async (HttpRequest request, string title, string? tags, PaperlessOptions options, PaperlessClient paperless, CancellationToken ct) =>
            {
                if (!options.IsConfigured)
                {
                    return Results.Problem("Paperless ist auf dem Server nicht eingerichtet.", statusCode: 503);
                }

                if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
                {
                    return Results.Problem("Der Titel fehlt oder ist zu lang.", statusCode: 400);
                }

                using var buffer = new MemoryStream();
                var chunk = new byte[64 * 1024];
                int read;
                while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > AssetService.MaxBytes)
                    {
                        return Results.Problem("Die Datei ist größer als 20 MB.", statusCode: 413);
                    }
                }

                var pdf = buffer.ToArray();
                if (AssetService.SniffContentType(pdf.AsSpan(0, Math.Min(pdf.Length, 16))) != "application/pdf")
                {
                    return Results.Problem("Das ist keine PDF-Datei.", statusCode: 415);
                }

                try
                {
                    var names = (tags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(10).ToList();
                    return Results.Accepted(value: new { task = await paperless.UploadAsync(pdf, title.Trim(), DateTimeOffset.UtcNow, names, ct) });
                }
                catch (PaperlessException error)
                {
                    return Results.Problem(error.Message, statusCode: 502);
                }
            });
        }
    }
}
