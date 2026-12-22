using Base.Core;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>
    /// What to list: all notebooks the person can read, or only those in one <c>Folder</c> (and the folders below it), directly in one <c>Subject</c>, with a <c>Tag</c>, marked as favourite, or only the ones <c>Shared</c> with the person.
    /// <c>After</c> is the <c>next</c> of the previous page.
    /// </summary>
    public sealed record NotebookFilter(Guid? Folder = null, Guid? Subject = null, string? Tag = null, bool Favourite = false, bool Shared = false, int? Limit = null, string? After = null);

    /// <summary>A notebook in a list. One that holds data about children, or is locked, carries only id, title and the flag.</summary>
    public sealed record ToolNotebook(Guid Id, string Title, bool ChildrenData, bool Locked, Guid? SubjectId, IReadOnlyList<string>? Tags, bool? Favourite, int? Pages, DateTimeOffset? Changed, string? SharedBy);

    public sealed record ToolNotebooks(IReadOnlyList<ToolNotebook> Items, string? Next, int Total);

    /// <summary>
    /// Tool <c>list_notebooks</c>: the person's own notebooks and those shared with them now, filtered, 24 a page in the one order of the shelf (<see cref="NotebookPaging"/>: title, then id; the cursor is the id of the last one shown). The rows are
    /// those of <see cref="LibraryAccess.VisibleAsync"/>; a folder or subject that is not the person's is a 404. A notebook that holds data about children, or is locked, is listed with id and title only (it never matches a tag or favourite filter: that would tell its content).
    /// </summary>
    [Tool(Main = true)]
    internal sealed class ListNotebooks(LibraryAccess access, AiSwitch ai) : Service<NotebookFilter, ToolNotebooks>
    {
        public const int Standard = 24, Most = 100;

        public override ServiceInfo Info => new(Op.Read, Perm.Read);

        protected override async ValueTask<Result<ToolNotebooks>> Run(Call<NotebookFilter> c)
        {
            if (await ToolRules.OffAsync(ai, c.UserId, c.Ct) is { } off)
            {
                return off;
            }

            if (ToolRules.ReadCursor(c.In.After, out var after) is { } bad)
            {
                return bad;
            }

            var visible = await access.VisibleAsync(c.UserId, c.Ct);
            IEnumerable<Visible> rows = visible;
            if (c.In.Folder is { } folder || c.In.Subject is not null)
            {
                var folders = await access.Own(c.UserId).SubjectsAsync(c.Ct);
                rows = rows.Where(item => item.OwnerName is null);
                if (c.In.Folder is { } top)
                {
                    if (folders.All(item => item.Id != top))
                    {
                        return Error.NotFound();
                    }

                    var inside = new HashSet<Guid> { top };
                    for (var grew = true; grew;)
                    {
                        grew = folders.Where(item => item.ParentId is { } p && inside.Contains(p)).Aggregate(false, (any, item) => inside.Add(item.Id) || any);
                    }

                    rows = rows.Where(item => item.Notebook.SubjectId is { } s && inside.Contains(s));
                }

                if (c.In.Subject is { } subject)
                {
                    if (folders.All(item => item.Id != subject))
                    {
                        return Error.NotFound();
                    }

                    rows = rows.Where(item => item.Notebook.SubjectId == subject);
                }
            }

            if (c.In.Shared)
            {
                rows = rows.Where(item => item.OwnerName is not null);
            }

            if (!string.IsNullOrWhiteSpace(c.In.Tag))
            {
                var tag = c.In.Tag.Trim();
                rows = rows.Where(item => Open(item) && (item.Notebook.Tags ?? []).Any(have => string.Equals(have, tag, StringComparison.OrdinalIgnoreCase)));
            }

            if (c.In.Favourite)
            {
                rows = rows.Where(item => Open(item) && item.Notebook.Favorite);
            }

            var (shown, total, next) = NotebookPaging.Slice(rows, item => item.Notebook.Title, item => item.Notebook.Id, after, ToolRules.Limit(c.In.Limit, Standard, Most));
            var numbers = new Dictionary<Guid, NotebookActivity>();
            foreach (var group in shown.Where(Open).GroupBy(item => item.Owner))
            {
                foreach (var (id, seen) in await access.ActivityOfAsync(group.Key, group.Select(item => item.Notebook.Id).ToList(), c.Ct))
                {
                    numbers[id] = seen;
                }
            }

            var items = shown.Select(item => Open(item)
                ? new ToolNotebook(item.Notebook.Id, item.Notebook.Title, false, false, item.OwnerName is null ? item.Notebook.SubjectId : null, item.Notebook.Tags, item.Notebook.Favorite,
                    numbers.GetValueOrDefault(item.Notebook.Id)?.Pages ?? 0, numbers.GetValueOrDefault(item.Notebook.Id)?.Changed ?? item.Notebook.CreatedAt, item.OwnerName)
                : new ToolNotebook(item.Notebook.Id, item.Notebook.Title, item.ChildrenData, item.Notebook.Locked, null, null, null, null, null, null)).ToList();
            return new ToolNotebooks(items, next is { } last ? Cursor.Encode(last) : null, total);
        }

        /// <summary>A notebook whose inside the tool may tell: not marked as holding data about children, not locked.</summary>
        private static bool Open(Visible item) => !item.ChildrenData && !item.Notebook.Locked;
    }
}
