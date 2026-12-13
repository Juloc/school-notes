using System.Collections.Concurrent;
using System.Text;
using Base.Core;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Files
{
    // The files a signed-in person fetches (BASE-MOVE.md, slice 4), all through FileAnswer (the session and notes.read first, the headers last). Every reader here gets the person and
    // answers only what is theirs or shared to them; whatever is somebody else's, not shared or not there is the same Error.NotFound (DATA-03). The addresses are plain GETs.
    internal static class FileEndpoints
    {
        public const string Prefix = "/files";

        // What MapFileAnswers maps, as the endpoint list test names it (EndpointListTests accounts for exactly these).
        public static readonly IReadOnlyList<string> Routes =
        [
            "GET " + Prefix + "/assets/{id:guid}",
            "GET " + Prefix + "/pages/{id:guid}",
            "GET " + Prefix + "/notebooks/{id:guid}/cover",
            "GET " + Prefix + "/notebooks/{id:guid}/face",
            "GET " + Prefix + "/notebooks/{id:guid}/export",
            "GET " + Prefix + "/export",
        ];

        // One export per person at a time (a ZIP of a whole library costs a temporary file and a lot of reading); a second while the first runs is refused. Another person is not held up.
        internal static readonly ConcurrentDictionary<Guid, bool> Exporting = new();

        public static void MapFileAnswers(this IEndpointRouteBuilder app)
        {
            app.MapFile(Prefix + "/assets/{id:guid}", Perm.Read, Claimed(AssetAsync));
            app.MapFile(Prefix + "/pages/{id:guid}", Perm.Read, Claimed(PageAsync));
            app.MapFile(Prefix + "/notebooks/{id:guid}/cover", Perm.Read, Claimed(CoverAsync));
            app.MapFile(Prefix + "/notebooks/{id:guid}/face", Perm.Read, Claimed(FaceAsync));
            app.MapFile(Prefix + "/notebooks/{id:guid}/export", Perm.Read, Claimed(NotebookExportAsync));
            app.MapFile(Prefix + "/export", Perm.Read, Claimed(ExportAllAsync));
        }

        // The first request after the first account may be one of these: the old rows and files are given to their owner first (as the old web paths did).
        private static Func<FileCall, ValueTask<Result<FileBody>>> Claimed(Func<FileCall, ValueTask<Result<FileBody>>> read) => async call =>
        {
            await call.Get<OwnerDirectory>().EnsureClaimedAsync(call.Ct);
            return await read(call);
        };

        // A file of a page: the person's own, or one that occurs in a notebook shared with them (its cover, the scan or PDF of a page, a picture, a sticker, a recording) AND belongs to
        // the person who shares it (a notebook can name any id, also that of somebody else's file). Anything else is a 404.
        private static async ValueTask<Result<FileBody>> AssetAsync(FileCall call)
        {
            var id = call.Id();
            var assets = call.Get<AssetService>();
            var file = await assets.OpenAsync(id, call.UserId, call.Ct);
            if (file is null)
            {
                var shares = call.Get<ShareStore>();
                foreach (var share in await shares.ForRecipientAsync(call.UserId, call.Ct))
                {
                    if (await shares.AssetInNotebookAsync(share.OwnerId, share.NotebookId, id, call.Ct) && await assets.OpenAsync(id, share.OwnerId, call.Ct) is { } shared)
                    {
                        file = shared;
                        break;
                    }
                }
            }

            return Answer(file, "asset-" + id.ToString("N"), ranges: true);
        }

        // The page as one picture. Her own page, or a page of a notebook shared with her (found through the share; the page must lie in the shared notebook).
        private static async ValueTask<Result<FileBody>> PageAsync(FileCall call)
        {
            var id = call.Id();
            var libraries = call.Get<Libraries>();
            var (owner, page, notebook) = await FindPageAsync(call, libraries, id);
            if (page is null || notebook is null || notebook.Locked)
            {
                return Error.NotFound();
            }

            var reader = libraries.Of(owner);
            var assets = call.Get<AssetService>();
            var markup = await PagePicture.EmbedAsync(await PagePicture.RenderAsync(reader, page, notebook, call.Ct), async (asset, budget, ct) =>
            {
                // the file is opened for the owner of the notebook: a notebook that names the file of somebody else gets a grey box
                if (await assets.OpenAsync(asset, owner, ct) is not { } file)
                {
                    return null;
                }

                await using (file.Stream)
                {
                    if (!file.Stream.CanSeek || file.Stream.Length > budget)
                    {
                        return null;
                    }

                    var bytes = new byte[file.Stream.Length];
                    await file.Stream.ReadExactlyAsync(bytes, ct);
                    return (bytes, file.ContentType);
                }
            }, call.Ct);
            return new FileBody(new MemoryStream(PagePicture.Bytes(markup)), "image/svg+xml", "page-" + id.ToString("N"));
        }

        private static async Task<(Guid Owner, PageInfo? Page, NotebookInfo? Notebook)> FindPageAsync(FileCall call, Libraries libraries, Guid id)
        {
            var mine = libraries.Of(call.UserId);
            if (await mine.PageAsync(id, call.Ct) is { } own && await mine.NotebookAsync(own.NotebookId, call.Ct) is { } ownNotebook)
            {
                return (call.UserId, own, ownNotebook);
            }

            // the page is looked up through the share of the notebook it lies in
            if (await call.Get<ShareStore>().FindForPageAsync(call.UserId, id, call.Ct) is { } share)
            {
                var reader = libraries.Of(share.OwnerId);
                if (await reader.PageAsync(id, call.Ct) is { } page && page.NotebookId == share.NotebookId && await reader.NotebookAsync(share.NotebookId, call.Ct) is { Locked: false } notebook)
                {
                    return (share.OwnerId, page, notebook);
                }
            }

            return (Guid.Empty, null, null);
        }

        // Her own notebook or one shared with her: its owner and the notebook, or nothing (the same 404 for both). A locked notebook (Face ID on the iPad) has no picture on the web.
        private static async Task<(Guid Owner, NotebookInfo? Notebook)> FindCoverNotebookAsync(FileCall call, Guid id)
        {
            var libraries = call.Get<Libraries>();
            var owner = call.UserId;
            var notebook = await libraries.Of(owner).NotebookAsync(id, call.Ct);
            if (notebook is null && await call.Get<ShareStore>().FindAsync(call.UserId, id, call.Ct) is { } share)
            {
                owner = share.OwnerId;
                notebook = await libraries.Of(owner).NotebookAsync(id, call.Ct);
            }

            return (owner, notebook is { Locked: false } ? notebook : null);
        }

        // The front of a notebook's cover: her picture, or the SVG of CoverArt (a notebook without a designed cover is a 404, the page draws its first page). Her own notebook or one shared with her, never a locked one.
        private static async ValueTask<Result<FileBody>> CoverAsync(FileCall call)
        {
            var id = call.Id();
            var (owner, notebook) = await FindCoverNotebookAsync(call, id);
            if (notebook?.Cover is not { } cover)
            {
                return Error.NotFound();
            }

            // a cover of her own picture is the picture; every other cover (a template, a colour, a gradient) is drawn as a self-contained SVG (strict CSP of an SVG answer)
            if (cover.Style == "image" && cover.AssetId is { } asset && await call.Get<AssetService>().OpenAsync(asset, owner, call.Ct) is { } file)
            {
                // a cover is a picture: a PDF named as a cover is no cover
                return file.ContentType is ("image/png" or "image/jpeg") ? Answer(file, "cover-" + id.ToString("N"), ranges: false) : Discard(file);
            }

            var svg = CoverArt.Svg(cover, "#8e8e93", notebook.Title);
            return new FileBody(new MemoryStream(Encoding.UTF8.GetBytes(svg)), "image/svg+xml", "cover-" + id.ToString("N"));
        }

        // The face of a notebook as the library shows it on its shelf: her picture when the cover is one, else the cover drawn by CoverArt.Svg. Own or shared, else 404.
        private static async ValueTask<Result<FileBody>> FaceAsync(FileCall call)
        {
            var id = call.Id();
            var (owner, notebook) = await FindCoverNotebookAsync(call, id);
            if (notebook is null)
            {
                return Error.NotFound();
            }

            if (notebook.Cover is { Style: "image", AssetId: { } asset } && await call.Get<AssetService>().OpenAsync(asset, owner, call.Ct) is { } file)
            {
                if (file.ContentType is ("image/png" or "image/jpeg"))
                {
                    return Answer(file, "cover-" + id.ToString("N"), ranges: false);
                }

                file.Stream.Dispose();
            }

            return new FileBody(new MemoryStream(Encoding.UTF8.GetBytes(CoverArt.Svg(notebook.Cover, "#8e8e93", notebook.Title))), "image/svg+xml", "cover-" + id.ToString("N"));
        }

        private static ValueTask<Result<FileBody>> ExportAllAsync(FileCall call) => WriteExportAsync(call, null, OpenFormatExport.FileName(null, call.Get<TimeProvider>().GetUtcNow()));

        // Only her own notebook (somebody else's, or a shared one, is a 404).
        private static async ValueTask<Result<FileBody>> NotebookExportAsync(FileCall call)
        {
            var id = call.Id();
            return await call.Get<Libraries>().Of(call.UserId).NotebookAsync(id, call.Ct) is { } notebook
                ? await WriteExportAsync(call, id, OpenFormatExport.FileName(notebook.Title, call.Get<TimeProvider>().GetUtcNow()))
                : Error.NotFound();
        }

        // The ZIP is written to a temporary file first (the writer of ZIP files works synchronously, which the server does not allow on the answer), then sent; the file is gone as soon as it is closed.
        // The person's place (one export at a time) is given back when the answer is done.
        private static async ValueTask<Result<FileBody>> WriteExportAsync(FileCall call, Guid? only, string name)
        {
            var person = call.UserId;
            if (!Exporting.TryAdd(person, true))
            {
                return new Error(ErrorKind.TooMany, "export.running", "An export is already running. Wait until it is done.", RetryAfter: 30);
            }

            var temporary = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            var handed = false;
            try
            {
                if (!await call.Get<OpenFormatExport>().WriteAsync(temporary, person, only, call.Ct))
                {
                    return Error.NotFound();
                }

                temporary.Position = 0;
                handed = true;
                return new FileBody(temporary, "application/zip", name, attachment: true, release: () => Exporting.TryRemove(person, out _));
            }
            catch (ExportTooLargeException)
            {
                return new Error(ErrorKind.TooLarge, "export.too_large", "The export is larger than 2 GB. Download single notebooks.");
            }
            finally
            {
                if (!handed)
                {
                    await temporary.DisposeAsync();
                    Exporting.TryRemove(person, out _);
                }
            }
        }

        // A file the assets opened: only a type of the allow list leaves; anything else (a file whose first bytes say nothing known) is closed and is a 404.
        private static Result<FileBody> Answer((Stream Stream, string ContentType)? file, string name, bool ranges)
        {
            if (file is not { } found)
            {
                return Error.NotFound();
            }

            if (!FileAnswer.Types.ContainsKey(found.ContentType))
            {
                return Discard(found);
            }

            return new FileBody(found.Stream, found.ContentType, name, ranges: ranges);
        }

        private static Result<FileBody> Discard((Stream Stream, string ContentType) file)
        {
            file.Stream.Dispose();
            return Error.NotFound();
        }
    }
}
