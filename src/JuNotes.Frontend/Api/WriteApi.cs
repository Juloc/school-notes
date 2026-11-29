using System.Text.Json;
using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;

namespace JuNotes.Frontend.Api
{
    public sealed record PointIn(double X, double Y, double? T);

    public sealed record StrokeIn(string? Tool, string? Color, double? Width, List<PointIn>? Points);

    public sealed record StrokesIn(List<StrokeIn>? Strokes);

    public sealed record IdsIn(List<Guid>? Ids);

    // Writing in the browser (PLAN-1.0 G2): strokes of the person's own pages, in the format of the app, through the same sync as the iPad's. The writing goes through
    // SyncService with the person as the owner, so the rules of the sync (only own rows, only under own pages) hold here as they do for a device. Strokes are only added or
    // deleted, as everywhere. Mouse, finger and pen without pressure and tilt; the page is a drawing, a scan or an imported PDF page, all of which she may write on.
    internal static class WriteApi
    {
        public const int MaxStrokesPerRequest = 100;
        public const int MaxPointsPerStroke = 4000;
        public const double MaxCoordinate = 6000;

        public static void MapWriteApi(this RouteGroupBuilder api)
        {
            // every stroke of one of her own pages, for the eraser and for drawing the page anew while she writes
            api.MapGet("/pages/{id:guid}/strokes", async (Guid id, HttpContext ctx, Libraries libraries) =>
            {
                var mine = libraries.Of(ctx.Person().UserId);
                return await mine.PageAsync(id, ctx.RequestAborted) is null
                    ? Error.NotFound().ToHttp()
                    : Results.Ok(new { strokes = (await mine.StrokesAsync(id, ctx.RequestAborted)).Select(stroke => new { id = stroke.Id, tool = stroke.Tool, color = stroke.Color, width = stroke.Width, points = stroke.Points.Select(point => new { x = point.X, y = point.Y }) }) });
            });

            api.MapPost("/pages/{id:guid}/strokes", async (Guid id, StrokesIn body, HttpContext ctx, Libraries libraries, SyncService sync, ISecurityLog log) =>
            {
                if (body.Strokes is not { Count: > 0 and <= MaxStrokesPerRequest } strokes || strokes.Any(stroke => !Valid(stroke)))
                {
                    return Error.Invalid("write.invalid", "Strokes must be a list of up to 100, each with a tool, a colour, a width and 2 to 4000 points.").ToHttp();
                }

                var person = ctx.Person();
                if (await libraries.Of(person.UserId).PageAsync(id, ctx.RequestAborted) is null)
                {
                    return Error.NotFound().ToHttp();
                }

                var ids = new List<Guid>();
                var changes = new List<SyncChange>();
                foreach (var stroke in strokes)
                {
                    var stroked = Guid.NewGuid();
                    ids.Add(stroked);
                    changes.Add(new SyncChange(EntityKinds.Stroke, stroked, id, Payload(stroke), false));
                }

                var answer = await sync.PushAsync(new PushRequest(changes), new SyncOwner(person.UserId, person.UserName, "Browser"), log, ctx.RequestAborted);
                return answer.Accepted == changes.Count ? Results.Ok(new { ids }) : Error.NotFound().ToHttp();
            });

            // takes strokes away (an undo, the eraser): only strokes of this page and of this person
            api.MapPost("/pages/{id:guid}/strokes/remove", async (Guid id, IdsIn body, HttpContext ctx, Libraries libraries, SyncService sync, ISecurityLog log) =>
            {
                if (body.Ids is not { Count: > 0 and <= 500 } wanted)
                {
                    return Error.Invalid("write.invalid", "Name up to 500 strokes.").ToHttp();
                }

                var person = ctx.Person();
                var mine = libraries.Of(person.UserId);
                if (await mine.PageAsync(id, ctx.RequestAborted) is null)
                {
                    return Error.NotFound().ToHttp();
                }

                var onPage = (await mine.StrokesAsync(id, ctx.RequestAborted)).Select(stroke => stroke.Id).ToHashSet();
                var removing = wanted.Distinct().Where(onPage.Contains).Select(stroke => new SyncChange(EntityKinds.Stroke, stroke, id, null, true)).ToList();
                if (removing.Count > 0)
                {
                    await sync.PushAsync(new PushRequest(removing), new SyncOwner(person.UserId, person.UserName, "Browser"), log, ctx.RequestAborted);
                }

                return Results.Ok(new { removed = removing.Count });
            });
        }

        private static bool Valid(StrokeIn stroke) =>
            stroke.Tool is "pen" or "marker" or "pencil"
            && stroke.Color is { Length: 7 } color && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit)
            && stroke.Width is { } width && double.IsFinite(width) && width is >= 0.5 and <= 60
            && stroke.Points is { Count: >= 2 and <= MaxPointsPerStroke } points
            && points.All(point => double.IsFinite(point.X) && double.IsFinite(point.Y) && Math.Abs(point.X) <= MaxCoordinate && Math.Abs(point.Y) <= MaxCoordinate && (point.T is null || (double.IsFinite(point.T.Value) && point.T is >= 0 and <= 3600)));

        // The stroke as the app writes it: every point with the pressure and angles of a pen that has none.
        private static JsonElement Payload(StrokeIn stroke)
        {
            var points = stroke.Points!.Select((point, index) => new
            {
                x = Math.Round(point.X, 2),
                y = Math.Round(point.Y, 2),
                pressure = 1.0,
                altitude = Math.PI / 2,
                azimuth = 0.0,
                roll = 0.0,
                time = point.T ?? index * 0.01,
            });
            return JsonSerializer.SerializeToElement(new { tool = stroke.Tool, color = stroke.Color!.ToLowerInvariant(), width = stroke.Width, points });
        }
    }
}
