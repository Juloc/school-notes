using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend
{
    /// <summary>The addresses of the reading view. A page is named twice: <c>?page=n</c> for the server, which shows the window of pages around it, and the fragment, which brings the document view to it (also without script).</summary>
    internal static class NotebookLinks
    {
        public const string Id = "nb";

        /// <summary>The fragment of page <paramref name="number"/> inside the window that shows <paramref name="current"/>.</summary>
        public static string Anchor(int number, int current, int total) => "#" + Id + "-p" + Number(number - NotebookWindow.Start(current, total) + 1);

        public static string View(Guid notebook, int page, int total) => "/notebooks/" + notebook.ToString("D") + "?page=" + Number(page) + Anchor(page, page, total);

        public static string Full(Guid notebook, int page, int total) => "/notebooks/" + notebook.ToString("D") + "/full?page=" + Number(page) + Anchor(page, page, total);

        public static string Picture(Guid page) => "/files/pages/" + page.ToString("D");

        private static string Number(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The cover of a notebook at 3:4, small, beside its title (the size stands in the element's attributes).</summary>
    internal sealed class CoverThumb(Guid notebook) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Img); h.Set(Attr.Src, CoverTile.Thumb(notebook)); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "60"); h.Set(Attr.Height, "80");
            h.Close(Tag.Img);
        }
    }

    /// <summary>The line under the title of a notebook: its subject as a link, the number of pages, when it was last changed (the day in words and the time) and who shares it.</summary>
    internal sealed class NotebookHeadLine(NotebookView view) : IComponent
    {
        public void Write(ref Html h)
        {
            if (view.SubjectId is { } subject && view.SubjectName is { } name)
            {
                h.Open(Tag.A); h.Set(Attr.Href, "/subjects/" + subject.ToString("D")); h.Text(name); h.Close(Tag.A);
                h.Text(" · ");
            }

            h.Plural("lib.pages", view.Total);
            if (view.Card.Changed is { } changed)
            {
                h.Text(" · ");
                h.T("lib.changed");
                h.Text(" ");
                h.DayName(changed);
                h.Text(" " + TimeZoneInfo.ConvertTime(changed, h.Context.Zone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            }

            if (view.Card.Owner is { } owner)
            {
                h.Text(" · ");
                h.T("lib.shared_by", ("name", owner));
            }
        }
    }

    /// <summary>
    /// The base's document view over the pictures of the pages in the window, with the outline lines that lie in it (the view numbers its pages from 1, so a window that does not start at page 1 counts from its own start).
    /// Inline it links to the full screen; full it closes back to the notebook at the same page.
    /// </summary>
    internal sealed class NotebookDocument(NotebookView view, Reading reading, bool full) : IComponent
    {
        private const int MaxTitle = 200;
        private const int MaxLine = 120;

        public void Write(ref Html h)
        {
            var start = reading.Window[0].Number;
            var end = reading.Window[^1].Number;
            var title = string.IsNullOrWhiteSpace(view.Card.Title) ? h.Plain("lib.notebook") : Cut(view.Card.Title, MaxTitle);
            var pages = reading.Window.Select(page => new DocPage(NotebookLinks.Picture(page.Id), page.Width, page.Height)).ToArray();
            var lines = new List<DocOutline>();
            foreach (var line in reading.Outline.Where(line => line.Number >= start && line.Number <= end))
            {
                lines.Add(new DocOutline(OutlineTitle(ref h, line, MaxLine), line.Number - start + 1, line.Level));
            }

            var id = view.Card.Id;
            new DocView(NotebookLinks.Id, title, pages, [.. lines])
            {
                Full = full,
                Current = reading.Current - start + 1,
                FullHref = full ? null : NotebookLinks.Full(id, reading.Current, view.Total),
                CloseHref = full ? NotebookLinks.View(id, reading.Current, view.Total) : null,
                // only the own notebook can be downloaded (the export is the owner's)
                DownloadHref = full && view.Card.Owner is null ? "/files/notebooks/" + id.ToString("D") + "/export" : null,
            }.Write(ref h);
        }

        /// <summary>A bookmark without a name and without a heading is "Page n", as on the iPad.</summary>
        public static string OutlineTitle(ref Html h, OutlineLine line, int max) =>
            line.Title is { } title ? Cut(title, max) : h.Plain("lib.page_n").Replace("{n}", line.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

        // at most `max` characters, never half of a surrogate pair
        private static string Cut(string text, int max) => text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    /// <summary>The outline beside the document: the bookmarks and headings, each a row that leads to its page (inside the window by the fragment alone, else to the window around it). At most 60 lines, those nearest the current page.</summary>
    internal sealed class OutlineRows(NotebookView view, Reading reading) : IComponent
    {
        public const int MaxRows = 60;

        public void Write(ref Html h)
        {
            var first = 0;
            if (reading.Outline.Count > MaxRows)
            {
                var near = reading.Outline.Count(line => line.Number <= reading.Current);
                first = Math.Clamp(near - (MaxRows / 2), 0, reading.Outline.Count - MaxRows);
            }

            var start = reading.Window[0].Number;
            var end = reading.Window[^1].Number;
            var rows = new List<IComponent>();
            foreach (var line in reading.Outline.Skip(first).Take(MaxRows))
            {
                var href = line.Number >= start && line.Number <= end ? NotebookLinks.Anchor(line.Number, reading.Current, view.Total) : NotebookLinks.View(view.Card.Id, line.Number, view.Total);
                rows.Add(new ListRow(line.Level == 1 ? new Lead(Ic.Bookmark) : null, new Text(NotebookDocument.OutlineTitle(ref h, line, 200)), new Say("lib.page_n", ("n", line.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)))) { Href = href });
            }

            new RowList(rows).Write(ref h);
        }
    }
}
