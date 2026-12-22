using System.Globalization;
using System.Text;
using JuNotes.Backend.Library;

namespace JuNotes.Backend.School
{
    /// <summary>
    /// Finds the person's subject for the name a timetable uses: "Mathematik", "Mathe" and "M" are one subject. The same answers as the iPad's <c>SubjectMatcher</c>
    /// (clients/ios/JuNotesCore/Sources/JuNotesCore/School/SubjectMatcher.swift); a change there is made here too.
    /// </summary>
    public static class SubjectMatcher
    {
        // Names schools use for the same subject; each line is one subject.
        private static readonly string[][] Aliases =
        [
            ["mathematik", "mathe", "ma", "m"],
            ["deutsch", "de", "d"],
            ["englisch", "english", "engl", "en", "e"],
            ["biologie", "bio", "bi"],
            ["chemie", "chem", "ch"],
            ["physik", "phy", "ph"],
            ["geschichte", "gesch", "ge", "gk"],
            ["geografie", "geographie", "erdkunde", "geo", "ek"],
            ["informatik", "info", "inf", "itg"],
            ["religion", "reli", "rel", "ev", "kath"],
            ["ethik", "eth"],
            ["sport", "spo", "sp"],
            ["musik", "mu"],
            ["kunst", "bk", "ku"],
            ["franzoesisch", "franzosisch", "franz", "fra", "f"],
            ["spanisch", "span", "spa"],
            ["latein", "lat", "l"],
            ["politik", "wirtschaft", "wipo", "gemeinschaftskunde", "gk", "sozialkunde"],
        ];

        // The server runs with invariant globalization (no Unicode decomposition), so the accents a school name can carry are listed.
        private const string Accented = "àáâãåāăąçćčďèéêëēĕėęěğìíîïĩīĭįĺļľñńņňòóôõōŏőŕŗřśŝşšţťùúûũūŭůűųŵýÿŷźżž";
        private const string Plain = "aaaaaaaacccdeeeeeeeeegiiiiiiiilllnnnnooooooorrrssssttuuuuuuuuuwyyyzzz";

        /// <summary>Lower case, no accents, no dots or brackets, umlauts spelled out the German way.</summary>
        internal static string Normalize(string text)
        {
            var lower = text.ToLowerInvariant();
            foreach (var (from, to) in new[] { ("ä", "ae"), ("a\u0308", "ae"), ("ö", "oe"), ("o\u0308", "oe"), ("ü", "ue"), ("u\u0308", "ue"), ("ß", "ss") })
            {
                lower = lower.Replace(from, to, StringComparison.Ordinal);
            }

            var result = new StringBuilder(lower.Length);
            foreach (var c in lower)
            {
                var at = Accented.IndexOf(c, StringComparison.Ordinal);
                var plain = at < 0 ? c : Plain[at];
                if (char.GetUnicodeCategory(plain) != UnicodeCategory.NonSpacingMark && (char.IsLetter(plain) || char.IsNumber(plain) || plain == ' '))
                {
                    result.Append(plain);
                }
            }

            return result.ToString().Trim();
        }

        private static int? Alias(string word) => Array.FindIndex(Aliases, line => line.Contains(word)) is var at && at >= 0 ? at : null;

        /// <summary>
        /// The best subject for a timetable entry such as "Mathematik", "Mathe Kl.9a" or "Klassenarbeit Mathe", or null when none fits.
        /// Every word is tried in order; one-letter abbreviations only count as the first word, so "Test D" does not mean Deutsch by accident.
        /// </summary>
        public static SubjectInfo? Match(string title, IReadOnlyList<SubjectInfo> subjects)
        {
            var words = Normalize(title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var names = subjects.Select(subject => (Subject: subject, Name: Normalize(subject.Name))).ToList();
            var all = string.Join(' ', words);
            if (names.FirstOrDefault(item => item.Name == all).Subject is { } whole)
            {
                return whole;
            }

            for (var position = 0; position < words.Length; position++)
            {
                var word = words[position];
                if (word.Length <= 1 && position != 0)
                {
                    continue;
                }

                // 1. Same name, 2. same family of names, 3. one begins with the other (at least three letters).
                if (names.FirstOrDefault(item => item.Name == word).Subject is { } exact)
                {
                    return exact;
                }

                if (Alias(word) is { } family && names.FirstOrDefault(item => Alias(item.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? item.Name) == family).Subject is { } related)
                {
                    return related;
                }

                if (word.Length >= 3 && names.FirstOrDefault(item => item.Name.Length >= 3 && (item.Name.StartsWith(word, StringComparison.Ordinal) || word.StartsWith(item.Name, StringComparison.Ordinal))).Subject is { } begins)
                {
                    return begins;
                }
            }

            return null;
        }
    }
}
