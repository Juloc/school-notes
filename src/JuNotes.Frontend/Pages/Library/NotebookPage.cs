using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>
    /// A notebook for reading: beside the title of the page its cover, subject, number of pages, last change and who shares it, the outline; one page large in the base's document view; and the pictures of the pages around it (three columns on a wide screen). It opens at the page changed last or at
    /// <c>?page=n</c>. A whiteboard keeps its tiles of pages, 24 at a time (<c>?after=</c>); a locked or empty notebook says so. Own or shared now; any other is a 404.
    /// </summary>
    [Page("/notebooks/{id:guid}", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class NotebookPage(ReadNotebook read) : Page
    {
        // the page pictures shown beside the document
        private const int Strip = 6;
        private const int PhoneStrip = 10;

        private NotebookView? _view;
        private bool _phone;
        private Guid _id;

        public override async ValueTask Load(PageContext c)
        {
            _id = c.RouteGuid("id") ?? Guid.Empty;
            var asked = c.QueryInt("page");
            var result = await c.Run(read, new NotebookQuery(_id, c.QueryGuid("after"), asked));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _view = result.Value;
            // the base has no part that folds by the width, so the server asks what the browser calls itself (no more than whether the outline starts open)
            _phone = c.Request.Headers.UserAgent.ToString().Contains("Mobi", StringComparison.Ordinal);
            // the document view starts at its first page: without an address that names the page, the one with its fragment brings it there
            if (asked is null && _view.Reading is { Current: > 1 } reading)
            {
                c.Redirect(NotebookLinks.View(_id, reading.Current, _view.Total));
            }
        }

        public override void Define(PageBody page)
        {
            if (_view is not { } view)
            {
                return;
            }

            page.TitleOf(view.Card.Title).Back(view.SubjectId is { } subject ? "/subjects/" + subject.ToString("D") : "/");
            if (view.Card.Locked)
            {
                page.Add(new El(Tag.Div, new EmptyState(Ic.Lock, "lib.locked.title", "lib.locked.text")).Class("locked-note"));
                return;
            }

            if (view.Total == 0)
            {
                page.Add(new EmptyState(Ic.Book, "lib.no_pages.title", "lib.no_pages.text"));
                return;
            }

            if (view.Reading is not { } reading)
            {
                Board(page, view);
                return;
            }

            var actions = new List<IComponent>();
            if (view.Card.Owner is null)
            {
                actions.Add(new LinkButton("/files/notebooks/" + _id.ToString("D") + "/export", "lib.download", ButtonKind.Quiet) { IconName = Ic.Download });
            }

            actions.Add(new LinkButton("/search", "nav.search", ButtonKind.Quiet) { IconName = Ic.Search });
            page.Add(new ActionBar(null, null, [.. actions]));
            var main = new List<IComponent>();
            var start = reading.Window[0].Number;
            var end = reading.Window[^1].Number;
            if (view.Total > reading.Window.Count)
            {
                main.Add(new El(Tag.P, new Say("lib.pages_shown", ("from", Number(start)), ("to", Number(end)), ("total", Number(view.Total)))).Class("muted"));
                var links = new List<NavLink>();
                if (start > 1)
                {
                    links.Add(new NavLink(NotebookLinks.View(_id, Math.Max(1, start - (NotebookWindow.Size / 2)), view.Total), "lib.pages_earlier", IconName: Ic.Left));
                }

                if (end < view.Total)
                {
                    links.Add(new NavLink(NotebookLinks.View(_id, Math.Min(view.Total, end + (NotebookWindow.Size / 2) + 1), view.Total), "lib.pages_later", IconName: Ic.Right));
                }

                main.Add(new Capsule("lib.pages_window", [.. links]));
            }

            main.Add(new NotebookDocument(view, reading, false));
            if (reading.Window.Any(item => item.IsPdf))
            {
                // the pictures hold the strokes only: a PDF cannot be drawn into them (PagePicture)
                main.Add(new El(Tag.P, new T("lib.page_pdf")).Class("muted"));
            }

            var around = _phone ? PhoneStrip : Strip;
            var from = Math.Clamp(reading.Current - start - (_phone ? 1 : 2), 0, Math.Max(0, reading.Window.Count - around));
            var near = reading.Window.Skip(from).Take(around).ToList();
            var headLine = new NotebookHeadLine(view);
            var outline = reading.Outline.Count > 0 ? new FoldCard("lib.outline", new OutlineRows(view, reading)) { Open = !_phone } : null;
            if (_phone)
            {
                // one column, and the pages of the document view stand one under the other at their full length: the strip to swipe and the outline go before it, or nobody would reach them
                page.Add(new Card(null, new RowList(new ListRow(new CoverThumb(_id, 45, 60), headLine, null))) { Flush = true });
                page.Add(new SwipeStrip(_id, view.Total, reading.Current, near));
                if (outline is not null)
                {
                    page.Add(outline);
                }

                foreach (var part in main)
                {
                    page.Add(part);
                }

                return;
            }

            // three columns on a wide screen (MainSide with no side is the base's column with its spaces; PanelRow stretches what it holds)
            var left = new List<IComponent> { new Card(null, new El(Tag.Div, new CoverThumb(_id, 120, 160)), new El(Tag.P, headLine).Class("muted")) };
            if (outline is not null)
            {
                left.Add(outline);
            }

            var strip = new FileGrid("lib.other_pages", [.. near.Select(item => Tile(item.Id, item.Number, NotebookLinks.View(_id, item.Number, view.Total), item.Number == reading.Current ? "lib.page_here" : "lib.page_n"))]);
            page.Add(new PanelRow((3, new MainSide([.. left], [])), (6, new MainSide([.. main], [])), (2, new MainSide([new El(Tag.Div, strip).Class("pg-grid")], []))));
        }

        // a whiteboard: its pages as tiles
        private void Board(PageBody page, NotebookView view)
        {
            var meta = new List<IComponent> { new Counted("lib.pages", view.Total) };
            if (view.Card.Owner is { } owner)
            {
                meta.Add(new Say("lib.shared_by", ("name", owner)));
            }

            if (view.SubjectName is { } name)
            {
                meta.Add(new El(Tag.Span, new Text(" · " + name)));
            }

            page.Add(new El(Tag.P, [.. meta]).Class("muted"));
            page.Add(new El(Tag.Div, new FileGrid("lib.pages_found", [.. view.Pages.Select(tile => Tile(tile.Id, tile.Number, "/pages/" + tile.Id.ToString("D")))])).Class("pg-grid"));
            page.Add(new Pager(view.NextAfter is { } after ? "/notebooks/" + _id.ToString("D") + "?after=" + after.ToString("D") : null));
        }

        private static FileTile Tile(Guid id, int number, string href, string key = "lib.page_n") => new(string.Empty) { Thumb = NotebookLinks.Picture(id), Href = href, MetaPart = new Say(key, ("n", Number(number))) };

        private static string Number(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
