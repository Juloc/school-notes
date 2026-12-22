using JuNotes.Backend.Tasks;
using System.Globalization;
using System.Text.Json;
using Npgsql;

namespace JuNotes.Backend.Library
{
    // A folder: kind "subject" on the wire. It lies in ParentId, and only a subject (IsSubject) takes marks and cards.
    public sealed record SubjectInfo(Guid Id, string Name, string Color, string Symbol, int Sort, Guid? ParentId = null, bool IsSubject = true, bool Sensitive = false);

    // The front of a notebook as she designed it: a colour, a gradient, her picture or one of the twelve templates (Template, tinted by ColorA), with an emoji on it; Title is how the notebook's name sits on it (label, big, small, none).
    public sealed record CoverInfo(string Style, string ColorA, string ColorB, Guid? AssetId, string? Emoji, string? Template = null, string? Title = null, string? Pattern = null, string? Symbol = null);

    public sealed record NotebookInfo(Guid Id, Guid? SubjectId, string Title, string Type, string Template, DateTimeOffset? CreatedAt, CoverInfo? Cover = null, string? PageSize = null, bool Landscape = false, bool Locked = false, bool Sensitive = false, bool Favorite = false, IReadOnlyList<string>? Tags = null);

    // Something she put on a page besides handwriting: a text box, photo, sticker, tape or recording. Positions are in page points.
    public sealed record ObjectInfo(Guid Id, string Type, double X, double Y, double Width, double Height, double Rotation, string? Text, Guid? AssetId, string? Color, double FontSize, int Z);

    // The kinds of content a page can have: her own drawing, a scanned sheet or a page of an imported PDF.
    public sealed record PageInfo(
        Guid Id,
        Guid NotebookId,
        string Sort,
        string? Template,
        string ContentType,
        Guid? AssetId,
        int PdfPageIndex,
        string? Heading,
        string? PrintedText,
        string? Solution,
        IReadOnlyList<string> Additions,
        string? PageSize = null,
        bool? Landscape = null,
        Guid? PaperAssetId = null,
        bool PaperIsPdf = false,
        int PaperPageIndex = 0,
        string? RecognizedText = null,
        bool Bookmarked = false,
        string? BookmarkTitle = null);

    // A mark and a card as the iPad syncs them, for lists in the web: no average is computed here (the rules of the school year live on the iPad).
    public sealed record GradeInfo(Guid Id, Guid SubjectId, double Value, string Category, double? Weight, DateTimeOffset? Date, string Title);

    public sealed record CardInfo(Guid Id, Guid SubjectId, string Front, string Back, Guid? FrontAssetId = null, Guid? BackAssetId = null, DateTimeOffset? Due = null);

    // One point of a stroke: its place (a control point of the curve), the size of the nib there (none in a stroke saved without sizes) and what else decides how it looks.
    public readonly record struct Nib(double X, double Y, double? Width = null, double Pressure = 1, double Opacity = 1, double? Height = null, double Azimuth = 0, double Secondary = 1)
    {
        public static implicit operator Nib((double X, double Y) place) => new(place.X, place.Y);
    }

    // `Ink` names PencilKit's ink where the stroke says it, `Alpha` how solid its colour is.
    public sealed record StrokeInfo(Guid Id, string Tool, string Color, double Width, IReadOnlyList<Nib> Points, string? Ink = null, double Alpha = 1);

    // Reads what the iPad synced, for the web view. Everything it hands out is what is not in the trash and not deleted.
    public sealed class LibraryReader
    {
        private readonly NpgsqlDataSource dataSource;
        private readonly Guid? owner;

        // Without a person this reads everything; only the tests and Libraries (which always names a person) make one, so no route of the server can hold a reader of everybody's notes.
        internal LibraryReader(NpgsqlDataSource dataSource, Guid? owner = null)
        {
            this.dataSource = dataSource;
            this.owner = owner;
        }

        public async Task<IReadOnlyList<SubjectInfo>> SubjectsAsync(CancellationToken ct)
        {
            var result = new List<SubjectInfo>();
            foreach (var (id, parent, payload) in await ReadAsync("subject", null, ct))
            {
                var isSubject = !payload.TryGetProperty("isSubject", out var flag) || flag.ValueKind != JsonValueKind.False;
                result.Add(new SubjectInfo(id, Text(payload, "name") ?? "Fach", Text(payload, "color") ?? "#8e8e93", Text(payload, "symbol") ?? "book", Number(payload, "sort"), parent, isSubject, IsTrue(payload, "sensitive")));
            }

            return result.OrderBy(subject => subject.Sort).ThenBy(subject => subject.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public Task<IReadOnlyList<NotebookInfo>> NotebooksAsync(CancellationToken ct) => NotebooksAsync(null, ct);

        private async Task<IReadOnlyList<NotebookInfo>> NotebooksAsync(Guid? only, CancellationToken ct)
        {
            var result = new List<NotebookInfo>();
            foreach (var (id, parent, payload) in await ReadAsync("notebook", null, ct, only))
            {
                if (IsTrashed(payload))
                {
                    continue;
                }

                CoverInfo? cover = null;
                if (payload.TryGetProperty("cover", out var node) && node.ValueKind == JsonValueKind.Object)
                {
                    // a cover without a colour keeps no colour here: the one who draws it takes the folder's colour (CoverArt, the same fallback as the iPad)
                    var colorA = Text(node, "colorA") ?? string.Empty;
                    cover = new CoverInfo(Text(node, "style") ?? "gradient", colorA, Text(node, "colorB") ?? colorA, Guid.TryParse(Text(node, "assetID"), out var picture) ? picture : null, Text(node, "emoji"), Text(node, "template"), Text(node, "title"), Text(node, "pattern"), Text(node, "symbol"));
                }

                result.Add(new NotebookInfo(id, parent, Text(payload, "title") ?? "Heft", Text(payload, "type") ?? "pages", Text(payload, "template") ?? "ruled", Date(payload, "createdAt"), cover, Text(payload, "pageSize"), payload.TryGetProperty("landscape", out var turned) && turned.ValueKind == JsonValueKind.True, IsLocked(payload), IsTrue(payload, "sensitive"), IsTrue(payload, "favorite"), Strings(payload, "tags")));
            }

            return result.OrderBy(notebook => notebook.CreatedAt).ThenBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public async Task<NotebookInfo?> NotebookAsync(Guid id, CancellationToken ct) => (await NotebooksAsync(id, ct)).FirstOrDefault(notebook => notebook.Id == id);

        public async Task<IReadOnlyList<PageInfo>> PagesAsync(Guid notebookId, CancellationToken ct)
        {
            var result = new List<PageInfo>();
            foreach (var (id, parent, payload) in await ReadAsync("page", notebookId, ct))
            {
                if (!IsTrashed(payload))
                {
                    result.Add(ToPage(id, parent ?? notebookId, payload));
                }
            }

            // Equal keys can come from two devices; the id makes the order the same everywhere.
            return result.OrderBy(page => page.Sort, StringComparer.Ordinal).ThenBy(page => page.Id).ToList();
        }

        // One page of this reader's person, or nothing (also when it belongs to somebody else, or is in the trash).
        public async Task<PageInfo?> PageAsync(Guid id, CancellationToken ct)
        {
            foreach (var (found, parent, payload) in await ReadAsync("page", null, ct, id))
            {
                if (found == id && parent is { } notebook && !IsTrashed(payload))
                {
                    return ToPage(found, notebook, payload);
                }
            }

            return null;
        }

        private static PageInfo ToPage(Guid id, Guid notebookId, JsonElement payload)
        {
            var content = payload.TryGetProperty("content", out var node) && node.ValueKind == JsonValueKind.Object ? node : default;
            var paper = payload.TryGetProperty("paper", out var paperNode) && paperNode.ValueKind == JsonValueKind.Object ? paperNode : default;
            var additions = payload.TryGetProperty("additions", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(item => item.GetString()).OfType<string>().ToList() : [];
            return new PageInfo(id, notebookId, Text(payload, "sort") ?? "", Text(payload, "template"), content.ValueKind == JsonValueKind.Object ? Text(content, "type") ?? "drawing" : "drawing",
                content.ValueKind == JsonValueKind.Object && Guid.TryParse(Text(content, "assetID"), out var asset) ? asset : null, content.ValueKind == JsonValueKind.Object ? Number(content, "pageIndex") : 0,
                Text(payload, "heading"), Text(payload, "printedText"), Text(payload, "solution"), additions,
                Text(payload, "pageSize"), payload.TryGetProperty("landscape", out var turned) && turned.ValueKind is JsonValueKind.True or JsonValueKind.False ? turned.ValueKind == JsonValueKind.True : null,
                paper.ValueKind == JsonValueKind.Object && Guid.TryParse(Text(paper, "assetID"), out var paperAsset) ? paperAsset : null, paper.ValueKind == JsonValueKind.Object && paper.TryGetProperty("isPDF", out var isPdf) && isPdf.ValueKind == JsonValueKind.True, paper.ValueKind == JsonValueKind.Object ? Number(paper, "pageIndex") : 0,
                Text(payload, "recognizedText"), IsTrue(payload, "bookmarked"), Text(payload, "bookmarkTitle"));
        }

        public async Task<IReadOnlyList<GradeInfo>> GradesAsync(CancellationToken ct)
        {
            var result = new List<GradeInfo>();
            foreach (var (id, parent, payload) in await ReadAsync("grade", null, ct))
            {
                if (parent is { } subject && payload.TryGetProperty("value", out var value) && value.TryGetDouble(out var number))
                {
                    result.Add(new GradeInfo(id, subject, number, Text(payload, "category") ?? "other", payload.TryGetProperty("weight", out var weight) && weight.TryGetDouble(out var w) ? w : null, Date(payload, "date"), Text(payload, "title") ?? string.Empty));
                }
            }

            return result.OrderByDescending(grade => grade.Date).ThenBy(grade => grade.Id).ToList();
        }

        public async Task<IReadOnlyList<CardInfo>> CardsAsync(CancellationToken ct)
        {
            var result = new List<CardInfo>();
            foreach (var (id, parent, payload) in await ReadAsync("card", null, ct))
            {
                if (parent is { } subject && Text(payload, "front") is { } front)
                {
                    result.Add(new CardInfo(id, subject, front, Text(payload, "back") ?? string.Empty, Guid.TryParse(Text(payload, "frontImageID"), out var frontImage) ? frontImage : null, Guid.TryParse(Text(payload, "backImageID"), out var backImage) ? backImage : null,
                        payload.TryGetProperty("schedule", out var schedule) && schedule.ValueKind == JsonValueKind.Object ? Date(schedule, "due") : null));
                }
            }

            return result.OrderBy(card => card.Front, StringComparer.CurrentCultureIgnoreCase).ThenBy(card => card.Id).ToList();
        }

        /// <summary>The person's tasks, not the deleted ones.</summary>
        public async Task<IReadOnlyList<TaskItem>> TasksAsync(CancellationToken ct) =>
            [.. (await ReadAsync("task", null, ct)).Select(row => TaskItem.Read(row.Item1, row.Item3)).OfType<TaskItem>()];

        public async Task<IReadOnlyList<ObjectInfo>> ObjectsAsync(Guid pageId, CancellationToken ct)
        {
            var result = new List<ObjectInfo>();
            foreach (var (id, _, payload) in await ReadAsync("object", pageId, ct))
            {
                var type = Text(payload, "type");
                // a cover strip (D2) and a link to a page (C4) are drawn too; an unknown kind of a later app is skipped
                if (type is not ("text" or "image" or "sticker" or "tape" or "audio" or "cover" or "link"))
                {
                    continue;
                }

                result.Add(new ObjectInfo(id, type, Real(payload, "x", 0), Real(payload, "y", 0), Real(payload, "width", 100), Real(payload, "height", 40), Real(payload, "rotation", 0),
                    Text(payload, "text"), Guid.TryParse(Text(payload, "assetID"), out var asset) ? asset : null, Text(payload, "color"), Real(payload, "fontSize", 16), (int)Real(payload, "z", 0)));
            }

            return result.OrderBy(item => item.Z).ThenBy(item => item.Id).ToList();
        }

        public async Task<IReadOnlyList<StrokeInfo>> StrokesAsync(Guid pageId, CancellationToken ct)
        {
            var result = new List<StrokeInfo>();
            foreach (var (id, _, payload) in await ReadAsync("stroke", pageId, ct))
            {
                var points = new List<Nib>();
                if (payload.TryGetProperty("points", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var point in list.EnumerateArray())
                    {
                        if (point.ValueKind == JsonValueKind.Object && point.TryGetProperty("x", out var x) && point.TryGetProperty("y", out var y)
                            && x.ValueKind == JsonValueKind.Number && y.ValueKind == JsonValueKind.Number && x.TryGetDouble(out var px) && y.TryGetDouble(out var py))
                        {
                            var size = Real(point, "width", -1);
                            var height = Real(point, "height", -1);
                            points.Add(new Nib(px, py, size >= 0 ? size : null, Real(point, "pressure", 1), Real(point, "opacity", 1), height >= 0 ? height : null, Real(point, "azimuth", 0), Real(point, "secondaryScale", 1)));
                        }
                    }
                }

                result.Add(new StrokeInfo(id, Text(payload, "tool") ?? "pen", Text(payload, "color") ?? "#000000", Real(payload, "width", 2), points, Text(payload, "ink"), Real(payload, "alpha", 1)));
            }

            return result;
        }

        // The stored payloads of strokes of this page that were deleted (an erase), by id, for writing them back exactly as they were. Only this person's, only under this page.
        public async Task<IReadOnlyList<(Guid Id, JsonElement Payload)>> DeletedStrokesAsync(Guid pageId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
        {
            var result = new List<(Guid, JsonElement)>();
            await using var command = dataSource.CreateCommand("select id, payload::text from entities where kind = 'stroke' and deleted and payload is not null and parent_id = $1 and owner_id = $2 and id = any($3)");
            command.Parameters.Add(new NpgsqlParameter { Value = pageId });
            command.Parameters.Add(new NpgsqlParameter { Value = owner ?? Guid.Empty });
            command.Parameters.Add(new NpgsqlParameter { Value = ids.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var payload = JsonElement.Parse(reader.GetString(1));
                if (payload.ValueKind == JsonValueKind.Object)
                {
                    result.Add((reader.GetGuid(0), payload));
                }
            }

            return result;
        }

        private async Task<List<(Guid Id, Guid? Parent, JsonElement Payload)>> ReadAsync(string kind, Guid? parent, CancellationToken ct, Guid? id = null)
        {
            var rows = new List<(Guid, Guid?, JsonElement)>();
            var sql = "select id, parent_id, payload::text from entities where kind = $1 and not deleted and payload is not null";
            var values = new List<object> { kind };
            if (parent is { } parentId)
            {
                values.Add(parentId);
                sql += " and parent_id = $" + values.Count;
            }

            if (owner is { } person)
            {
                values.Add(person);
                sql += " and owner_id = $" + values.Count;
            }

            if (id is { } only)
            {
                values.Add(only);
                sql += " and id = $" + values.Count;
            }

            await using var command = dataSource.CreateCommand(sql + " order by seq");
            foreach (var value in values)
            {
                command.Parameters.Add(new NpgsqlParameter { Value = value });
            }

            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                // A row whose payload is not an object (it should not have been taken, see SyncService.Validate) is left out, so it cannot break the lists of its owner.
                var payload = JsonElement.Parse(reader.GetString(2));
                if (payload.ValueKind == JsonValueKind.Object)
                {
                    rows.Add((reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1), payload));
                }
            }

            return rows;
        }

        // The Face ID lock of the iPad: the same reading as the handwriting search's ('true' as a boolean or as a text).
        private static bool IsLocked(JsonElement payload) => IsTrue(payload, "locked");

        // A flag of a row ('true' as a boolean or as a text), e.g. locked, sensitive ("holds data about children"), favorite, bookmarked.
        private static bool IsTrue(JsonElement payload, string name) => payload.TryGetProperty(name, out var flag) && (flag.ValueKind == JsonValueKind.True || (flag.ValueKind == JsonValueKind.String && flag.GetString() == "true"));

        private static List<string> Strings(JsonElement payload, string name) =>
            payload.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!).ToList() : [];

        private static bool IsTrashed(JsonElement payload) => payload.TryGetProperty("trashedAt", out var trashed) && trashed.ValueKind != JsonValueKind.Null;

        private static string? Text(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static double Real(JsonElement parent, string name, double fallback) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : fallback;

        private static int Number(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

        private static DateTimeOffset? Date(JsonElement parent, string name) => Text(parent, name) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    }
}

namespace JuNotes.Backend.Library
{
    // The only way to a reader that the server hands out: always for one person. There is no reader of everybody's notes to ask for, so a route that forgets to say whose notes
    // it reads does not compile.
    public sealed class Libraries(NpgsqlDataSource dataSource)
    {
        public LibraryReader Of(Guid person) => new(dataSource, person);
    }
}
