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

        // Both queries start from a small set (her own notebooks, or her live shares) and only then look at the pages under them, so the ILIKE never runs over every page of the database.
        private const string Own = """
            select p.id, p.parent_id, n.payload->>'title', p.payload->>'recognizedText', false
              from entities n
              join entities p on p.kind = 'page' and p.parent_id = n.id and p.owner_id = n.owner_id
             where n.kind = 'notebook' and n.owner_id = $1 and {FILTER}
             order by p.seq desc
             limit $3
            """;

        // Shared: a live share (reading or writing along) to this person, by an owner who is still active, for a notebook and pages of that owner (SHARE rules as in ShareStore).
        private const string Shared = """
            select p.id, p.parent_id, n.payload->>'title', p.payload->>'recognizedText', true
              from shares s
              join users u on u.id = s.owner_id and u.state = 'active' and u.hub_ended_at is null
              join entities n on n.kind = 'notebook' and n.id = s.notebook_id and n.owner_id = s.owner_id
              join entities p on p.kind = 'page' and p.parent_id = n.id and p.owner_id = s.owner_id
             where s.recipient_id = $1 and s.revoked_at is null and s.owner_id <> $1 and {FILTER}
             order by p.seq desc
             limit $3
            """;

        private const string Filter = """
            not p.deleted and p.payload->>'trashedAt' is null
               and not n.deleted and n.payload->>'trashedAt' is null and coalesce(n.payload->>'locked', 'false') <> 'true'
               and p.payload->>'recognizedText' ilike $2 escape '\'
               and n.id <> all($4)
            """;

        public Task<IReadOnlyList<PageHit>> SearchAsync(Guid person, string term, CancellationToken ct) => SearchAsync(person, term, [], ct);

        // Without the notebooks in <paramref name="except"/> (the tool door leaves out the ones that hold data about children): they are left out in the statement, before the limit, so they cannot push other hits out.
        public async Task<IReadOnlyList<PageHit>> SearchAsync(Guid person, string term, IReadOnlyCollection<Guid> except, CancellationToken ct)
        {
            var clean = term.Trim();
            if (clean.Length is 0 or > MaxTerm)
            {
                return [];
            }

            var pattern = "%" + clean.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            var hits = new List<PageHit>();
            await Collect(Own.Replace("{FILTER}", Filter, StringComparison.Ordinal), person, pattern, clean, except, hits, ct);
            // the shared ones: a live share (reading or writing along) to this person, by the person who owns the pages
            await Collect(Shared.Replace("{FILTER}", Filter, StringComparison.Ordinal), person, pattern, clean, except, hits, ct);
            return hits.Take(MaxHits).ToList();
        }

        private async Task Collect(string sql, Guid person, string pattern, string term, IReadOnlyCollection<Guid> except, List<PageHit> hits, CancellationToken ct)
        {
            await using var command = data.CreateCommand(sql);
            command.Parameters.Add(new NpgsqlParameter { Value = person });
            command.Parameters.Add(new NpgsqlParameter { Value = pattern });
            command.Parameters.Add(new NpgsqlParameter { Value = MaxHits });
            command.Parameters.Add(new NpgsqlParameter { Value = except.ToArray() });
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
