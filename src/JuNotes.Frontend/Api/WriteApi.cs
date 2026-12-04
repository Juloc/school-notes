using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;

namespace JuNotes.Frontend.Api
{
    public sealed record PointIn(double X, double Y, double? T);

    public sealed record StrokeIn(string? Tool, string? Color, double? Width, List<PointIn?>? Points);

    public sealed record StrokesIn(List<StrokeIn?>? Strokes, List<Guid>? Restore = null);

    public sealed record IdsIn(List<Guid>? Ids);

    // Writing in the browser (PLAN-1.0 G2): strokes of the person's own pages, and of pages in a notebook shared with her for writing (PLAN-1.0 H2), in the format of the
    // app, through the same sync as the iPad's. The writing goes through
    // SyncService with the person as the owner, so the rules of the sync (only own rows, only under own pages) hold here as they do for a device. Strokes are only added or
    // deleted, as everywhere. Mouse, finger and pen without pressure and tilt; the page is a drawing, a scan or an imported PDF page, all of which she may write on.
    internal static class WriteApi
    {
        public const int MaxStrokesPerRequest = 100;
        public const int MaxPointsPerStroke = 4000;
        public const int MaxPointsPerRequest = 12000;
        public const int MaxRestorePerRequest = 20;
        public const double MaxCoordinate = 6000;

        // 4000 points are about 150 KB as the browser writes them (x, y and t with two decimals); room for three such strokes and the chunks of a restore.
        public const long MaxBodyBytes = 512 * 1024;
        private const int WritesPerMinute = 600;

        // The page and the person: her own page, or a page of a notebook shared with her for writing, in a notebook that is not in the trash and not a whiteboard (the web does not
        // write on a whiteboard, as the button says). The reader returned is the one of the page's owner.
        private static async Task<(IResult? Refused, LibraryReader? Owner)> RefuseAsync(Guid id, HttpContext ctx, Libraries libraries, ShareStore shares, RateLimit limit, bool writing)
        {
            var person = ctx.Person();
            if (writing && !limit.Allow("web-write", person.UserId.ToString(), WritesPerMinute, out var wait))
            {
                return (Error.TooMany(wait).ToHttp(), null);
            }

            if (await WritableAsync(ctx, id, libraries, shares) is not { } owner
                || await owner.PageAsync(id, ctx.RequestAborted) is not { } page || await owner.NotebookAsync(page.NotebookId, ctx.RequestAborted) is not { } notebook)
            {
                return (Error.NotFound().ToHttp(), null);
            }

            return writing && notebook.Type == "whiteboard" ? (Error.Invalid("write.board", "The web does not write on a whiteboard.").ToHttp(), null) : (null, owner);
        }

        public static void MapWriteApi(this RouteGroupBuilder api)
        {
            // every stroke of one of her own pages, for the eraser and for drawing the page anew while she writes
            api.MapGet("/pages/{id:guid}/strokes", async (Guid id, HttpContext ctx, Libraries libraries, ShareStore shares) =>
            {
                var mine = await WritableAsync(ctx, id, libraries, shares);
                return mine is null
                    ? Error.NotFound().ToHttp()
                    : Results.Ok(new { strokes = (await mine.StrokesAsync(id, ctx.RequestAborted)).Select(stroke => new { id = stroke.Id, tool = stroke.Tool, color = stroke.Color, width = stroke.Width, points = stroke.Points.Select(point => new { x = point.X, y = point.Y }) }) });
            });

            // new strokes, or "restore": strokes of this page that were taken away, written back exactly as they were (pressure, tilt, time) under a new id. Only this person's, only this page's.
            api.MapPost("/pages/{id:guid}/strokes", async (Guid id, StrokesIn body, HttpContext ctx, Libraries libraries, ShareStore shares, SyncService sync, ISecurityLog log, RateLimit limit) =>
            {
                var strokes = body.Strokes ?? [];
                var restore = body.Restore?.Distinct().ToList() ?? [];
                if (strokes.Count + restore.Count is 0 || strokes.Count > MaxStrokesPerRequest || restore.Count > MaxRestorePerRequest
                    || strokes.Any(stroke => stroke is null || !Valid(stroke)) || strokes.Sum(stroke => stroke!.Points!.Count) > MaxPointsPerRequest)
                {
                    return Error.Invalid("write.invalid", "Strokes must be a list of up to 100, each with a tool, a colour, a width and 2 to 4000 points.").ToHttp();
                }

                var (refused, owner) = await RefuseAsync(id, ctx, libraries, shares, limit, true);
                if (refused is not null)
                {
                    return refused;
                }

                var person = ctx.Person();
                var ids = new List<Guid>();
                var changes = new List<SyncChange>();
                foreach (var stroke in strokes)
                {
                    var stroked = Guid.NewGuid();
                    ids.Add(stroked);
                    changes.Add(new SyncChange(EntityKinds.Stroke, stroked, id, Payload(stroked, stroke!), false));
                }

                var restored = new List<object>();
                if (restore.Count > 0)
                {
                    var live = (await owner!.StrokesAsync(id, ctx.RequestAborted)).Select(stroke => stroke.Id).ToHashSet();
                    foreach (var (old, payload) in await owner.DeletedStrokesAsync(id, restore, ctx.RequestAborted))
                    {
                        // the new id comes from the old one, so a retry (the answer was lost, the chunk was written) restores the same stroke and not a second one
                        var stroked = RestoredId(old);
                        restored.Add(new { from = old, id = stroked });
                        if (live.Contains(stroked))
                        {
                            continue;
                        }

                        var copy = JsonNode.Parse(payload.GetRawText())!.AsObject();
                        copy["id"] = stroked.ToString().ToUpperInvariant();
                        changes.Add(new SyncChange(EntityKinds.Stroke, stroked, id, JsonSerializer.SerializeToElement(copy), false));
                    }
                }

                if (changes.Count == 0)
                {
                    return Results.Ok(new { ids, restored });
                }

                var answer = await sync.PushAsync(new PushRequest(changes), new SyncOwner(person.UserId, person.UserName, "Browser"), log, ctx.RequestAborted);
                return answer.Accepted == changes.Count ? Results.Ok(new { ids, restored }) : Error.NotFound().ToHttp();
            }).WithMaxBody(MaxBodyBytes);

            // takes strokes away (an undo, the eraser): only strokes of this page that she may write on
            api.MapPost("/pages/{id:guid}/strokes/remove", async (Guid id, IdsIn body, HttpContext ctx, Libraries libraries, ShareStore shares, SyncService sync, ISecurityLog log, RateLimit limit) =>
            {
                if (body.Ids is not { Count: > 0 and <= 500 } wanted)
                {
                    return Error.Invalid("write.invalid", "Name up to 500 strokes.").ToHttp();
                }

                var (refused, mine) = await RefuseAsync(id, ctx, libraries, shares, limit, true);
                if (refused is not null)
                {
                    return refused;
                }

                var person = ctx.Person();
                var onPage = (await mine!.StrokesAsync(id, ctx.RequestAborted)).Select(stroke => stroke.Id).ToHashSet();
                var removing = wanted.Distinct().Where(onPage.Contains).Select(stroke => new SyncChange(EntityKinds.Stroke, stroke, id, null, true)).ToList();
                if (removing.Count > 0)
                {
                    await sync.PushAsync(new PushRequest(removing), new SyncOwner(person.UserId, person.UserName, "Browser"), log, ctx.RequestAborted);
                }

                return Results.Ok(new { removed = removing.Count });
            });
        }

        // The reader of the page's owner when this person may write on it: her own page, or a page of a notebook shared with her for writing (asked of the table each time).
        // The push itself goes as her and the sync checks the share again; this only decides the 404.
        private static async Task<LibraryReader?> WritableAsync(HttpContext ctx, Guid page, Libraries libraries, ShareStore shares)
        {
            var me = ctx.Person().UserId;
            var mine = libraries.Of(me);
            if (await mine.PageAsync(page, ctx.RequestAborted) is not null)
            {
                return mine;
            }

            if (await shares.FindForPageAsync(me, page, ctx.RequestAborted) is not { CanWrite: true } share)
            {
                return null;
            }

            // not into a notebook the owner deleted or put in the trash (the reader does not list those)
            var owner = libraries.Of(share.OwnerId);
            return await owner.PageAsync(page, ctx.RequestAborted) is { } found && found.NotebookId == share.NotebookId && await owner.NotebookAsync(share.NotebookId, ctx.RequestAborted) is not null ? owner : null;
        }

        // The id a restored stroke gets: the first 16 bytes of the SHA-256 of a label and the old id (the framework's hash; nothing hand-made).
        internal static Guid RestoredId(Guid old) => new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("restore:" + old.ToString("N")))[..16]);

        private static bool Valid(StrokeIn stroke) =>
            stroke.Tool is "pen" or "marker" or "pencil"
            && stroke.Color is { Length: 7 } color && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit)
            && stroke.Width is { } width && double.IsFinite(width) && width is >= 0.5 and <= 60
            && stroke.Points is { Count: >= 2 and <= MaxPointsPerStroke } points
            && points.All(point => point is not null && double.IsFinite(point.X) && double.IsFinite(point.Y) && Math.Abs(point.X) <= MaxCoordinate && Math.Abs(point.Y) <= MaxCoordinate && (point.T is null || (double.IsFinite(point.T.Value) && point.T is >= 0 and <= 3600)));

        // The stroke as the app writes it: every point with the pressure and angles of a pen that has none.
        private static JsonElement Payload(Guid id, StrokeIn stroke)
        {
            var points = stroke.Points!.Select((point, index) => new
            {
                x = Math.Round(point!.X, 2),
                y = Math.Round(point.Y, 2),
                pressure = 1.0,
                altitude = Math.PI / 2,
                azimuth = 0.0,
                roll = 0.0,
                time = point.T ?? index * 0.01,
            });
            return JsonSerializer.SerializeToElement(new { id = id.ToString().ToUpperInvariant(), tool = stroke.Tool, color = stroke.Color!.ToLowerInvariant(), width = stroke.Width, points });
        }
    }
}
