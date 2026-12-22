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

        // "I", "II" ... or a number: "BEF I" and "BEF II" are two subjects.
        private static readonly string[] Numerals = ["i", "ii", "iii", "iv", "v", "1", "2", "3", "4", "5"];

        // Whether the title says one numeral behind a code and the subject's name starts with that code and another one.
        private static bool OtherNumeral(string[] title, string[] name) =>
            name.Length > 1 && Numerals.Contains(name[1]) && title.Zip(title.Skip(1)).Any(pair => pair.First == name[0] && Numerals.Contains(pair.Second) && pair.Second != name[1]);

        /// <summary>
        /// The subject whose name is, or starts with, a run of the title's words: "BHF" finds "BHF Berufliches Handeln". The longest run first; only when exactly one subject answers. A single letter counts only as the
        /// first word. Web only (the iPad's matcher has no such step yet).
        /// </summary>
        private static SubjectInfo? ByCode(string[] words, List<(SubjectInfo Subject, string Name)> names)
        {
            for (var from = 0; from < words.Length; from++)
            {
                for (var to = words.Length; to > from; to--)
                {
                    var code = string.Join(' ', words[from..to]);
                    if (code.Length <= 1 && from != 0)
                    {
                        continue;
                    }

                    var found = names.Where(item => item.Name == code || item.Name.StartsWith(code + " ", StringComparison.Ordinal)).Take(2).ToList();
                    if (found.Count == 1)
                    {
                        return found[0].Subject;
                    }
                }
            }

            return null;
        }

        /// <summary>The subject of an event of the timetable: by the lesson's name, else by its short code (an event from Untis has one).</summary>
        public static SubjectInfo? Match(StoredEvent item, IReadOnlyList<SubjectInfo> subjects) =>
            Match(item.Summary, subjects) ?? (item.Code is { } code ? Match(code, subjects) : null);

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

            names = [.. names.Where(item => !OtherNumeral(words, item.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)))];
            if (ByCode(words, names) is { } coded)
            {
                return coded;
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
