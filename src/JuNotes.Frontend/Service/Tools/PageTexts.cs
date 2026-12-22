using System.Text;
using JuNotes.Backend.Library;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>The recognised text of a page and how much of it one answer holds. Pure: it takes what the readers gave and makes the text.</summary>
    internal static class PageTexts
    {
        /// <summary>The most characters of one page that a tool hands out.</summary>
        public const int MaxChars = 10_000;

        /// <summary>The most characters of all pages in one answer of the export (a page is never cut by the budget except the first one that alone is over it, see <see cref="Fits"/>).</summary>
        public const int ExportChars = 20_000;

        /// <summary>The text of a page in reading order: the printed text of a PDF page, the text boxes from the top down (left to right on one line), then the handwriting the iPad read. Parts are separated by a blank line.</summary>
        public static (string Text, bool Cut) Compose(PageInfo page, IReadOnlyList<ObjectInfo> objects)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(page.PrintedText))
            {
                parts.Add(page.PrintedText.Trim());
            }

            foreach (var box in objects.Where(item => item.Type == "text" && !string.IsNullOrWhiteSpace(item.Text)).OrderBy(item => Math.Floor(item.Y / 20)).ThenBy(item => item.X).ThenBy(item => item.Id))
            {
                parts.Add(box.Text!.Trim());
            }

            if (!string.IsNullOrWhiteSpace(page.RecognizedText))
            {
                parts.Add(page.RecognizedText.Trim());
            }

            var text = string.Join("\n\n", parts);
            if (text.Length <= MaxChars)
            {
                return (text, false);
            }

            var end = MaxChars;
            if (char.IsHighSurrogate(text[end - 1]))
            {
                end--;
            }

            return (text[..end], true);
        }

        /// <summary>Whether a page of this length still goes into an answer that holds <paramref name="used"/> characters and <paramref name="count"/> pages: the first page always does (it is cut to <see cref="MaxChars"/> already), the others only within the budget and the page limit.</summary>
        public static bool Fits(int used, int count, int length, int pages, int budget = ExportChars) => count == 0 || (count < pages && used + length <= budget);
    }
}
