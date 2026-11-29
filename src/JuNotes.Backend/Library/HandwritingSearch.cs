using Npgsql;

namespace JuNotes.Backend.Library
{
    // A page whose recognised handwriting holds the search term, with the words around the find (PLAN-1.0 G1). `Shared` marks a page of somebody else's notebook shared with the person.
    public sealed record PageHit(Guid PageId, Guid NotebookId, string NotebookTitle, string Before, string Match, string After, bool Shared);

    // The search in the handwriting that the iPad read and sent with its pages (the field recognizedText of a page). Only what belongs to the person who asks: her own notebooks
    // and the ones shared with her for reading, never a notebook in the trash, never a locked one (the lock of a notebook means it is not opened without the owner), never a page
    // in the trash. The term is a plain text, not a pattern: % and _ and the escape sign mean themselves.
    public sealed class HandwritingSearch(NpgsqlDataSource data)
    {
        public const int MaxTerm = 100;
        public const int MaxHits = 30;

        private const string Select = """
            select p.id, p.parent_id, n.payload->>'title', p.payload->>'recognizedText', {SHARED}
              from entities p
              join entities n on n.kind = 'notebook' and n.id = p.parent_id and n.owner_id = p.owner_id
             where p.kind = 'page' and not p.deleted and p.payload->>'trashedAt' is null
               and not n.deleted and n.payload->>'trashedAt' is null and coalesce(n.payload->>'locked', 'false') <> 'true'
               and p.payload->>'recognizedText' ilike $2 escape '\'
               and {WHO}
             order by p.seq desc
             limit $3
            """;

        public async Task<IReadOnlyList<PageHit>> SearchAsync(Guid person, string term, CancellationToken ct)
        {
            var clean = term.Trim();
            if (clean.Length is 0 or > MaxTerm)
            {
                return [];
            }

            var pattern = "%" + clean.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            var hits = new List<PageHit>();
            await Collect(Select.Replace("{SHARED}", "false", StringComparison.Ordinal).Replace("{WHO}", "p.owner_id = $1", StringComparison.Ordinal), person, pattern, clean, hits, ct);
            // the shared ones: a live share for reading to this person, by the person who owns the pages
            await Collect(Select.Replace("{SHARED}", "true", StringComparison.Ordinal).Replace("{WHO}", "exists (select 1 from shares s where s.recipient_id = $1 and s.notebook_id = p.parent_id and s.owner_id = p.owner_id and s.revoked_at is null and s.mode = 'read') and p.owner_id <> $1", StringComparison.Ordinal), person, pattern, clean, hits, ct);
            return hits.Take(MaxHits).ToList();
        }

        private async Task Collect(string sql, Guid person, string pattern, string term, List<PageHit> hits, CancellationToken ct)
        {
            await using var command = data.CreateCommand(sql);
            command.Parameters.Add(new NpgsqlParameter { Value = person });
            command.Parameters.Add(new NpgsqlParameter { Value = pattern });
            command.Parameters.Add(new NpgsqlParameter { Value = MaxHits });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var text = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                var at = text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase);
                if (at < 0)
                {
                    // the database matched in its own way (accents, case); the words are then shown from the start
                    hits.Add(new PageHit(reader.GetGuid(0), reader.GetGuid(1), reader.IsDBNull(2) ? string.Empty : reader.GetString(2), string.Empty, string.Empty, Collapse(text.Length > 140 ? text[..140] : text), reader.GetBoolean(4)));
                    continue;
                }

                var from = Math.Max(0, at - 50);
                var to = Math.Min(text.Length, at + term.Length + 90);
                hits.Add(new PageHit(reader.GetGuid(0), reader.GetGuid(1), reader.IsDBNull(2) ? string.Empty : reader.GetString(2), (from > 0 ? "…" : string.Empty) + Collapse(text[from..at]), text.Substring(at, term.Length), Collapse(text[(at + term.Length)..to]) + (to < text.Length ? "…" : string.Empty), reader.GetBoolean(4)));
            }
        }

        private static string Collapse(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(200));
    }
}
