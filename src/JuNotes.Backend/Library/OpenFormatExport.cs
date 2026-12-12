using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using JuNotes.Backend.Assets;

namespace JuNotes.Backend.Library
{
    // All notebooks of a person, or one, as a ZIP anybody can read without this app (PLAN-1.0 F2, docs/OPEN-FORMAT.md): one JSON per notebook, one SVG per page and the
    // files (scans, PDFs, photos, templates) next to them. Only what belongs to the person: the reader of a person is the only way to her notes. The files are the ones her
    // notebooks name, taken through her own path, so a notebook that names the file of somebody else exports nothing of it.
    public sealed class ExportTooLargeException : Exception
    {
        public ExportTooLargeException()
            : base("The export is larger than the limit.")
        {
        }
    }

    public sealed partial class OpenFormatExport(Libraries libraries, AssetService assets)
    {
        public const string Format = "school-notes-export";
        public const int Version = 1;

        private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

        // The name of the ZIP for a download: "school-notes-<date>.zip" or "<title>.zip".
        public static string FileName(string? title, DateTimeOffset now) => (title is null ? $"school-notes-{now:yyyy-MM-dd}" : Slug(title)) + ".zip";

        // The most one ZIP may hold: a family installation has a few gigabytes of files at most, and a download of more than this is a mistake or an abuse, not a backup
        // (backups are the administration's). The check is made after every file, so the ZIP can pass the limit by one file at most.
        public const long MaxBytes = 2L * 1024 * 1024 * 1024;

        public Task<bool> WriteAsync(Stream output, Guid person, Guid? only, CancellationToken ct) => WriteAsync(output, person, only, MaxBytes, ct);

        // Throws ExportTooLargeException when the ZIP grows over maxBytes; the caller throws the half-written file away.
        public async Task<bool> WriteAsync(Stream output, Guid person, Guid? only, long maxBytes, CancellationToken ct)
        {
            var reader = libraries.Of(person);
            var folders = (await reader.SubjectsAsync(ct)).ToDictionary(folder => folder.Id);
            var notebooks = await reader.NotebooksAsync(ct);
            if (only is { } id)
            {
                notebooks = notebooks.Where(notebook => notebook.Id == id).ToList();
                if (notebooks.Count == 0)
                {
                    return false;
                }
            }

            using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            var listed = new List<object>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var notebook in notebooks)
            {
                var folder = Slug(notebook.Title) + "-" + notebook.Id.ToString("N")[..8];
                while (!used.Add(folder))
                {
                    folder += "-x";
                }

                var path = $"notebooks/{folder}";
                listed.Add(new { id = notebook.Id, title = notebook.Title, path });
                await WriteNotebookAsync(archive, reader, assets, folders, notebook, path, person, output, maxBytes, ct);
            }

            Add(archive, "manifest.json", JsonSerializer.Serialize(new { format = Format, version = Version, app = "School Notes", exportedAt = DateTimeOffset.UtcNow, notebooks = listed }, Pretty));
            Add(archive, "README.txt", Readme);
            return true;
        }

        private static async Task WriteNotebookAsync(ZipArchive archive, LibraryReader reader, AssetService assets, Dictionary<Guid, SubjectInfo> folders, NotebookInfo notebook, string path, Guid person, Stream output, long maxBytes, CancellationToken ct)
        {
            var files = new Dictionary<Guid, string>();
            var pages = new List<object>();
            var number = 0;
            foreach (var page in await reader.PagesAsync(notebook.Id, ct))
            {
                number++;
                var strokes = await reader.StrokesAsync(page.Id, ct);
                var objects = await reader.ObjectsAsync(page.Id, ct);
                var (width, height) = PageRenderer.SizeOf(notebook.Type, page.PageSize ?? notebook.PageSize, page.Landscape ?? notebook.Landscape);
                // a page with paper of her own, a scan or a PDF page has no printed ruling
                var template = page.ContentType == "drawing" && page.PaperAssetId is null ? page.Template ?? notebook.Template : "blank";
                var svgName = $"pages/{number:0000}.svg";
                foreach (var asset in new[] { page.AssetId, page.PaperAssetId }.Concat(objects.Select(item => item.AssetId)).OfType<Guid>())
                {
                    await EnsureFileAsync(archive, assets, files, asset, path, person, output, maxBytes, ct);
                }

                // The picture under the strokes: a scan, or the picture the page was given as paper. A PDF cannot be an <image> in a browser, so a PDF page has none here (OPEN-FORMAT.md).
                var backdrop = page.PaperAssetId is { } paper ? (page.PaperIsPdf ? null : NameOf(files, paper)) : page.ContentType == "scan" && page.AssetId is { } scan ? NameOf(files, scan) : null;
                backdrop = backdrop is not null && (backdrop.EndsWith(".jpg", StringComparison.Ordinal) || backdrop.EndsWith(".png", StringComparison.Ordinal)) ? backdrop : null;
                Add(archive, $"{path}/{svgName}", PageRenderer.Svg(notebook.Type, template, strokes, objects, "../files/", page.PageSize ?? notebook.PageSize, page.Landscape ?? notebook.Landscape, id => NameOf(files, id), backdrop));
                pages.Add(new
                {
                    id = page.Id,
                    number,
                    template = page.Template,
                    width,
                    height,
                    heading = page.Heading,
                    printedText = page.PrintedText,
                    solution = page.Solution,
                    additions = page.Additions.Count == 0 ? null : page.Additions,
                    content = new { type = page.ContentType, file = FileOf(files, page.AssetId), pageIndex = page.ContentType == "pdf" ? page.PdfPageIndex : (int?)null },
                    paper = page.PaperAssetId is null ? null : new { file = FileOf(files, page.PaperAssetId), type = page.PaperIsPdf ? "pdf" : "image", pageIndex = page.PaperPageIndex },
                    svg = svgName,
                });
            }

            if (notebook.Cover?.AssetId is { } cover)
            {
                await EnsureFileAsync(archive, assets, files, cover, path, person, output, maxBytes, ct);
            }

            Add(archive, $"{path}/notebook.json", JsonSerializer.Serialize(new
            {
                format = Format,
                version = Version,
                id = notebook.Id,
                title = notebook.Title,
                type = notebook.Type,
                template = notebook.Template,
                pageSize = notebook.PageSize,
                landscape = notebook.Landscape ? true : (bool?)null,
                createdAt = notebook.CreatedAt,
                folder = FolderPath(folders, notebook.SubjectId),
                cover = notebook.Cover is null ? null : new { style = notebook.Cover.Style, colorA = notebook.Cover.ColorA, colorB = notebook.Cover.ColorB, emoji = notebook.Cover.Emoji, template = notebook.Cover.Template, title = notebook.Cover.Title, file = FileOf(files, notebook.Cover.AssetId) },
                pages,
            }, Pretty));
        }

        private static string? NameOf(Dictionary<Guid, string> files, Guid asset) => files.TryGetValue(asset, out var name) ? name : null;

        private static string? FileOf(Dictionary<Guid, string> files, Guid? asset) => asset is { } id && files.TryGetValue(id, out var name) ? "files/" + name : null;

        // A file the notebook names: taken through the path of this person (a file of somebody else is a file that is not there) and written once.
        private static async Task EnsureFileAsync(ZipArchive archive, AssetService assets, Dictionary<Guid, string> files, Guid asset, string path, Guid person, Stream output, long maxBytes, CancellationToken ct)
        {
            if (files.ContainsKey(asset) || await assets.OpenAsync(asset, person, ct) is not { } file)
            {
                return;
            }

            await using (file.Stream)
            {
                var name = asset.ToString("N") + file.ContentType switch { "image/jpeg" => ".jpg", "image/png" => ".png", "application/pdf" => ".pdf", _ => ".bin" };
                files[asset] = name;
                var entry = archive.CreateEntry($"{path}/files/{name}", CompressionLevel.NoCompression);
                await using var target = entry.Open();
                var buffer = new byte[81920];
                int read;
                while ((read = await file.Stream.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    if (output.Length > maxBytes)
                    {
                        throw new ExportTooLargeException();
                    }
                }
            }
        }

        private static string[] FolderPath(Dictionary<Guid, SubjectInfo> folders, Guid? start)
        {
            var path = new List<string>();
            var seen = new HashSet<Guid>();
            for (var current = start; current is { } id && folders.TryGetValue(id, out var folder) && seen.Add(id); current = folder.ParentId)
            {
                path.Insert(0, folder.Name);
            }

            return [.. path];
        }

        private static void Add(ZipArchive archive, string name, string text)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var target = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            target.Write(text);
        }

        // A name for a folder or a file: letters and digits, hyphens in between, nothing that could leave the folder.
        public static string Slug(string? title)
        {
            var plain = (title ?? string.Empty).ToLowerInvariant().Replace("ä", "ae", StringComparison.Ordinal).Replace("ö", "oe", StringComparison.Ordinal).Replace("ü", "ue", StringComparison.Ordinal).Replace("ß", "ss", StringComparison.Ordinal);
            var text = SlugPattern().Replace(new string(plain.Normalize(NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()), "-").Trim('-');
            return text.Length == 0 ? "heft" : text.Length > 40 ? text[..40].TrimEnd('-') : text;
        }

        [GeneratedRegex("[^a-z0-9]+")]
        private static partial Regex SlugPattern();

        private const string Readme = """
            School Notes: Export
            ====================

            This folder holds notebooks in a form that needs no program of ours.

            manifest.json                         which notebooks there are (and the version of this format)
            notebooks/<name>/notebook.json        one notebook: its pages, their paper and size, headings, texts
            notebooks/<name>/pages/0001.svg       one page as a picture (open it in a browser)
            notebooks/<name>/files/               the scans, PDFs and photos the pages use

            Positions are in page points (an A4 sheet is 595 by 842). Strokes are drawn into the
            SVG as paths. Details: the file OPEN-FORMAT.md of the project.
            """;
    }
}
