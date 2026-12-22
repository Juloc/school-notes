using Npgsql;

namespace JuNotes.Backend.Library
{
    // How many pages a notebook has and when it was last changed (its own row or any page of it), for the shelf of the web view. The reading side of one person: every statement names
    // the owner (DATA-03), so the answer never holds a row of somebody else. The notebooks asked for by id are the caller's own or the ones shared with it (the caller checked that).
    public sealed record NotebookActivity(Guid NotebookId, int Pages, DateTimeOffset? Changed);

    public sealed class LibraryActivity(NpgsqlDataSource data)
    {
        public async Task<IReadOnlyDictionary<Guid, NotebookActivity>> OfAsync(Guid owner, IReadOnlyCollection<Guid>? notebooks, CancellationToken ct)
        {
            await using var command = data.CreateCommand("""
                select n.id,
                       count(p.id) filter (where p.id is not null and p.payload->>'trashedAt' is null),
                       greatest(n.changed_at, max(p.changed_at))
                  from entities n
                  left join entities p on p.kind = 'page' and p.parent_id = n.id and p.owner_id = n.owner_id and not p.deleted and p.payload is not null
                 where n.kind = 'notebook' and n.owner_id = $1 and not n.deleted and n.payload is not null
                   and ($2::uuid[] is null or n.id = any($2))
                 group by n.id, n.changed_at
                """);
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            command.Parameters.Add(new NpgsqlParameter { Value = notebooks is null ? DBNull.Value : notebooks.ToArray(), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid });
            var result = new Dictionary<Guid, NotebookActivity>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result[reader.GetGuid(0)] = new NotebookActivity(reader.GetGuid(0), (int)reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2));
            }

            return result;
        }

        // The page of a notebook that was changed last, by its own row or by a stroke or an object on it (an erased stroke counts too), with that time. Null for a notebook without pages.
        // Pages changed at the same moment (one sync) give the first of them in the order of the notebook. Every row read is the owner's (DATA-03).
        public async Task<(Guid Page, DateTimeOffset At)?> LastPageAsync(Guid owner, Guid notebook, CancellationToken ct)
        {
            await using var command = data.CreateCommand("""
                select p.id, greatest(p.changed_at, max(c.changed_at))
                  from entities p
                  left join entities c on c.parent_id = p.id and c.owner_id = p.owner_id and c.kind in ('stroke', 'object')
                 where p.kind = 'page' and p.parent_id = $1 and p.owner_id = $2 and not p.deleted and p.payload is not null and p.payload->>'trashedAt' is null
                 group by p.id, p.changed_at, p.payload
                 order by 2 desc, p.payload->>'sort' collate "C", p.id
                 limit 1
                """);
            command.Parameters.Add(new NpgsqlParameter { Value = notebook });
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            await using var reader = await command.ExecuteReaderAsync(ct);
            return await reader.ReadAsync(ct) ? (reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1)) : null;
        }
    }
}
