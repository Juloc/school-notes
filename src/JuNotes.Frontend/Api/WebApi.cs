using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Api
{
    public sealed record FolderDto(Guid Id, string Name, string Color, string Symbol, int Sort, Guid? ParentId, bool IsSubject);

    public sealed record NotebookDto(Guid Id, Guid? FolderId, string Title, string Type, string Template, DateTimeOffset? CreatedAt, CoverInfo? Cover);

    public sealed record NotebookDetail(NotebookDto Notebook, int PageCount);

    public sealed record PageDto(Guid Id, Guid NotebookId, string Sort, string ContentType, Guid? AssetId, int PdfPageIndex, string? Heading, string? PrintedText, string? Solution, IReadOnlyList<string> Additions, Guid? PaperAssetId = null, string? PaperType = null);

    public sealed record PageView(PageDto Page, string NotebookType, string Svg, double Width, double Height);

    public sealed record ResetRequest(DateTimeOffset? At);

    public sealed record AiSwitchBody(bool? Enabled);

    public sealed record SearchResult(IReadOnlyList<FolderDto> Folders, IReadOnlyList<NotebookDto> Notebooks, IReadOnlyList<PageHit>? Pages = null);

    // The reading side of the web app, for the pages in the toolkit of the base. Every path is behind the session (the guard of the base) and answers only what belongs to the
    // person who asks; somebody else's notebook, page or file is a 404 like one that does not exist. Lists come page by page (LIST-01). The instance token is never read here.
    internal static class WebApi
    {
        public const string Prefix = "/api/web/v1";

        public static void MapWebApi(this IEndpointRouteBuilder app)
        {
            var api = app.MapGroup(Prefix);
            // The first request after the first account may be one of these (nobody has used the old pages or the app yet): the old rows are given to their owner first.
            api.AddEndpointFilter(async (invocation, next) =>
            {
                await invocation.HttpContext.RequestServices.GetRequiredService<OwnerDirectory>().EnsureClaimedAsync(invocation.HttpContext.RequestAborted);
                return await next(invocation);
            });

            api.MapGet("/folders", async (int? limit, string? cursor, HttpContext ctx, Libraries libraries) =>
                Paged((await Mine(ctx, libraries).SubjectsAsync(ctx.RequestAborted)).Select(Folder).ToList(), limit, cursor, folder => folder.Id));

            api.MapGet("/notebooks", async (string? folder, int? limit, string? cursor, HttpContext ctx, Libraries libraries) =>
            {
                var all = await Mine(ctx, libraries).NotebooksAsync(ctx.RequestAborted);
                var shown = folder switch
                {
                    null or "" => all,
                    "root" => all.Where(notebook => notebook.SubjectId is null).ToList(),
                    _ when Guid.TryParse(folder, out var id) => all.Where(notebook => notebook.SubjectId == id).ToList(),
                    _ => [],
                };
                return Paged(shown.Select(Notebook).ToList(), limit, cursor, notebook => notebook.Id);
            });

            api.MapGet("/notebooks/{id:guid}", async (Guid id, HttpContext ctx, Libraries libraries) =>
            {
                var mine = Mine(ctx, libraries);
                return await mine.NotebookAsync(id, ctx.RequestAborted) is { } notebook
                    ? Results.Ok(new NotebookDetail(Notebook(notebook), (await mine.PagesAsync(id, ctx.RequestAborted)).Count))
                    : Error.NotFound().ToHttp();
            });

            api.MapGet("/notebooks/{id:guid}/pages", async (Guid id, int? limit, string? cursor, HttpContext ctx, Libraries libraries) =>
            {
                var mine = Mine(ctx, libraries);
                return await mine.NotebookAsync(id, ctx.RequestAborted) is null
                    ? Error.NotFound().ToHttp()
                    : Paged((await mine.PagesAsync(id, ctx.RequestAborted)).Select(Page).ToList(), limit, cursor, page => page.Id);
            });

            // The switch for all AI functions of this person (PLAN-1.0 D3).
            api.MapGet("/me/ai", async (HttpContext ctx, Base.Web.Settings.SettingsStore settings) => Results.Ok(new { enabled = (await settings.GetAllAsync(ctx.Person().UserId, ctx.RequestAborted)).TryGetValue(Base.Web.HubAi.EnabledKey, out var on) && on == "true" }));
            api.MapPut("/me/ai", async (AiSwitchBody body, HttpContext ctx, Base.Web.Settings.SettingsStore settings, Base.Accounts.AuditStore audit) =>
            {
                if (body.Enabled is not { } enabled)
                {
                    return Error.Invalid("ai.value", "Send enabled as true or false.").ToHttp();
                }

                await settings.SetAsync(ctx.Person().UserId, Base.Web.HubAi.EnabledKey, enabled ? "true" : "false", ctx.RequestAborted);
                await audit.AddAsync(ctx.Person().UserName, enabled ? "ai.switched_on" : "ai.switched_off", ctx.ClientIp(), null, ctx.RequestAborted);
                return Results.Ok(new { enabled });
            });

            api.MapWriteApi();

            // The open format (PLAN-1.0 F2): all notebooks of this person, or one, as a ZIP anybody can read; only her own (somebody else's notebook is a 404).
            api.MapGet("/export", async (HttpContext ctx, OpenFormatExport export, TimeProvider time) => await Download(ctx, export, null, OpenFormatExport.FileName(null, time.GetUtcNow())));
            api.MapGet("/notebooks/{id:guid}/export", async (Guid id, HttpContext ctx, OpenFormatExport export, Libraries libraries) =>
                await Mine(ctx, libraries).NotebookAsync(id, ctx.RequestAborted) is { } notebook
                    ? await Download(ctx, export, id, OpenFormatExport.FileName(notebook.Title, DateTimeOffset.UtcNow))
                    : Error.NotFound().ToHttp());

            // Resetting a notebook to an earlier state (PLAN-1.0 A6): the moments to choose from, and the reset itself. Only the owner's own notebook; a shared one is not reset
            // by its reader.
            api.MapGet("/notebooks/{id:guid}/history", async (Guid id, HttpContext ctx, NotebookHistory history) =>
                await history.MomentsAsync(id, ctx.Person().UserId, ctx.RequestAborted) is { } moments ? Results.Ok(new { moments }) : Error.NotFound().ToHttp());

            api.MapPost("/notebooks/{id:guid}/reset", async (Guid id, ResetRequest body, HttpContext ctx, NotebookHistory history, Base.Accounts.AuditStore audit) =>
            {
                if (body.At is not { } at)
                {
                    return Error.Invalid("reset.at", "Name the moment to go back to.").ToHttp();
                }

                var (result, refusal) = await history.ResetAsync(id, ctx.Person().UserId, at, ctx.RequestAborted);
                if (result is null)
                {
                    return refusal == ResetRefusal.NotFound ? Error.NotFound().ToHttp() : Error.Conflict("reset.out_of_range", "Only the last thirty days, and not before the notebook existed.").ToHttp();
                }

                await audit.AddAsync(ctx.Person().UserName, "notebook.reset", ctx.ClientIp(), $"notebook {id} to {at:u}: {result.Restored} restored, {result.Removed} removed", ctx.RequestAborted);
                return Results.Ok(result);
            });

            // The page as it is drawn: the paper, her objects and her strokes as one picture, as the old web view drew it. The scan or PDF a page may stand on is a file of its own.
            api.MapGet("/pages/{id:guid}", async (Guid id, HttpContext ctx, Libraries libraries) =>
            {
                var mine = Mine(ctx, libraries);
                if (await mine.PageAsync(id, ctx.RequestAborted) is not { } page || await mine.NotebookAsync(page.NotebookId, ctx.RequestAborted) is not { } notebook)
                {
                    return Error.NotFound().ToHttp();
                }

                return Results.Ok(await ViewAsync(mine, page, notebook, Prefix + "/assets/", ctx.RequestAborted));
            });

            api.MapGet("/assets/{id:guid}", async (Guid id, HttpContext ctx, AssetService assets) =>
            {
                if (await assets.OpenAsync(id, ctx.Person().UserId, ctx.RequestAborted) is not { } file)
                {
                    return Error.NotFound().ToHttp();
                }

                ctx.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.Stream(file.Stream, file.ContentType, enableRangeProcessing: true);
            });

            api.MapGet("/grades", async (string? folder, int? limit, string? cursor, HttpContext ctx, Libraries libraries) =>
            {
                var all = await Mine(ctx, libraries).GradesAsync(ctx.RequestAborted);
                return Paged((Guid.TryParse(folder, out var id) ? all.Where(grade => grade.SubjectId == id).ToList() : all), limit, cursor, grade => grade.Id);
            });

            api.MapGet("/cards", async (string? folder, int? limit, string? cursor, HttpContext ctx, Libraries libraries) =>
            {
                var all = await Mine(ctx, libraries).CardsAsync(ctx.RequestAborted);
                return Paged((Guid.TryParse(folder, out var id) ? all.Where(card => card.SubjectId == id).ToList() : all), limit, cursor, card => card.Id);
            });

            // Names of folders and notebooks, and the handwriting the iPad recognised and synced with its pages (PLAN-1.0 G1). A person asks at most 120 times a minute.
            api.MapGet("/search", async (string? q, HttpContext ctx, Libraries libraries, HandwritingSearch handwriting, RateLimit limit) =>
            {
                if (!limit.Allow("web-search", ctx.Person().UserId.ToString(), 120, out var wait))
                {
                    return Error.TooMany(wait).ToHttp();
                }

                var term = (q ?? string.Empty).Trim();
                if (term.Length is 0 or > 100)
                {
                    return Results.Ok(new SearchResult([], [], []));
                }

                var mine = Mine(ctx, libraries);
                bool Has(string text) => text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
                var folders = (await mine.SubjectsAsync(ctx.RequestAborted)).Where(folder => Has(folder.Name)).Take(30).Select(Folder).ToList();
                var notebooks = (await mine.NotebooksAsync(ctx.RequestAborted)).Where(notebook => Has(notebook.Title)).Take(30).Select(Notebook).ToList();
                // the handwriting the iPad read (PLAN-1.0 G1): her own pages and those of notebooks shared with her
                var pages = await handwriting.SearchAsync(ctx.Person().UserId, term, ctx.RequestAborted);
                return Results.Ok(new SearchResult(folders, notebooks, pages));
            });
        }

        // The page as it is drawn. Only what the renderer writes gets out: the picture goes through the allow list before it leaves the server. The prefix says where the
        // files on the page are fetched from (the own files or, for a shared notebook, the shared ones).
        internal static async Task<PageView> ViewAsync(LibraryReader reader, PageInfo page, NotebookInfo notebook, string assetPrefix, CancellationToken ct)
        {
            // a page with a template of her own (a picture or a PDF as paper) has no printed ruling
            var template = page.ContentType == "drawing" && page.PaperAssetId is null ? page.Template ?? notebook.Template : "blank";
            var svg = SvgAllowList.Clean(PageRenderer.Svg(notebook.Type, template, await reader.StrokesAsync(page.Id, ct), await reader.ObjectsAsync(page.Id, ct), assetPrefix, page.PageSize ?? notebook.PageSize, page.Landscape ?? notebook.Landscape));
            var (width, height) = PageRenderer.SizeOf(notebook.Type, page.PageSize ?? notebook.PageSize, page.Landscape ?? notebook.Landscape);
            return new PageView(Page(page), notebook.Type, svg, width, height);
        }

        private static LibraryReader Mine(HttpContext ctx, Libraries libraries) => libraries.Of(ctx.Person().UserId);

        private static FolderDto Folder(SubjectInfo folder) => new(folder.Id, folder.Name, folder.Color, folder.Symbol, folder.Sort, folder.ParentId, folder.IsSubject);

        internal static NotebookDto Notebook(NotebookInfo notebook) => new(notebook.Id, notebook.SubjectId, notebook.Title, notebook.Type, notebook.Template, notebook.CreatedAt, notebook.Cover);

        // Writes the ZIP straight into the answer, a file at a time, so a big library is not held in memory.
        // One export per person at a time (a ZIP of a whole library costs a temporary file and a lot of reading); a second one while the first runs is refused. Another person is
        // not held up by it.
        internal static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> Exporting = new();

        private static async Task<IResult> Download(HttpContext ctx, OpenFormatExport export, Guid? only, string fileName)
        {
            var person = ctx.Person().UserId;
            if (!Exporting.TryAdd(person, true))
            {
                return Results.Problem("Es läuft schon ein Export. Warte, bis er fertig ist.", statusCode: 429);
            }

            try
            {
                return await DownloadAsync(ctx, export, person, only, fileName);
            }
            finally
            {
                Exporting.TryRemove(person, out _);
            }
        }

        private static async Task<IResult> DownloadAsync(HttpContext ctx, OpenFormatExport export, Guid person, Guid? only, string fileName)
        {
            // The ZIP is written to a temporary file first (the writer of ZIP files works synchronously, which the server does not allow on the answer), then sent; the file
            // is gone as soon as it is closed.
            await using var temporary = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            try
            {
                if (!await export.WriteAsync(temporary, person, only, ctx.RequestAborted))
                {
                    return Error.NotFound().ToHttp();
                }
            }
            catch (ExportTooLargeException)
            {
                return Results.Problem("Der Export ist zu groß für einen Download (über 2 GB). Lade einzelne Hefte herunter.", statusCode: 413);
            }

            temporary.Position = 0;
            ctx.Response.ContentType = "application/zip";
            ctx.Response.ContentLength = temporary.Length;
            ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
            await temporary.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
            return Results.Empty;
        }

        internal static PageDto Page(PageInfo page) => new(page.Id, page.NotebookId, page.Sort, page.ContentType, page.AssetId, page.PdfPageIndex, page.Heading, page.PrintedText, page.Solution, page.Additions, page.PaperAssetId, page.PaperAssetId is null ? null : page.PaperIsPdf ? "pdf" : "image");

        // Page by page, the cursor being the id of the last row given. A cursor that is not ours, or whose row is gone since the last page, is an error (cursor.stale) and
        // not a start from the beginning: the page asks again from the top and drops what it has seen twice.
        internal static IResult Paged<T>(IReadOnlyList<T> all, int? limit, string? cursor, Func<T, Guid> idOf)
        {
            var request = PageRequest.From(limit, cursor);
            var start = 0;
            if (!string.IsNullOrEmpty(cursor))
            {
                var index = request.Cursor is not null && Cursor.TryDecode(request.Cursor, out var last) ? all.ToList().FindIndex(item => idOf(item) == last) : -1;
                if (index < 0)
                {
                    return Error.Invalid("cursor.stale", "The list changed since the last page; start again from the top.").ToHttp();
                }

                start = index + 1;
            }

            return Results.Ok(Page<T>.From(all.Skip(start).Take(request.Limit + 1).ToList(), request.Limit, item => Cursor.Encode(idOf(item))));
        }
    }
}
