namespace JuNotes.Frontend.Service.Library
{
    /// <summary>One page of a notebook list: the cards, how many there are in all, and the id to pass as <c>after</c> for the next page (null on the last).</summary>
    public sealed record NotebookSlice(IReadOnlyList<NotebookCard> Notebooks, int Total, Guid? NextAfter);

    /// <summary>The cursor of the notebook lists (LIST-01): the same stable order everywhere (title, then id as tiebreak), 24 a page, <c>after</c> = the id of the last notebook shown.</summary>
    internal static class NotebookPaging
    {
        public const int PageSize = 24;

        public static NotebookSlice Slice(IEnumerable<NotebookCard> notebooks, Guid? after, int size = PageSize)
        {
            var ordered = notebooks.OrderBy(notebook => notebook.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(notebook => notebook.Id).ToList();
            var start = 0;
            if (after is { } last)
            {
                var index = ordered.FindIndex(notebook => notebook.Id == last);
                start = index < 0 ? 0 : index + 1;   // an id that is not in this list starts at the top and leaks nothing
            }

            var shown = ordered.Skip(start).Take(size).ToList();
            return new NotebookSlice(shown, ordered.Count, start + size < ordered.Count ? shown[^1].Id : null);
        }
    }
}
