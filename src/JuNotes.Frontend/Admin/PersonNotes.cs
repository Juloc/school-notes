using JuNotes.Backend.Assets;
using JuNotes.Backend.Service;
using Npgsql;
using NpgsqlTypes;

namespace JuNotes.Frontend.Admin
{
    // What a person has here: rows by kind (live ones), rows already deleted, files, devices that still work, shares (as owner and as recipient).
    public sealed record NotesCount(IReadOnlyDictionary<string, long> Rows, long DeletedRows, long Files, long Devices, long Shares)
    {
        public long LiveRows => Rows.Values.Sum();

        public bool IsEmpty => LiveRows == 0 && DeletedRows == 0 && Files == 0 && Devices == 0 && Shares == 0;
    }

    // Deleting a person never leaves notes behind (ARCHITECTURE 10.3, PLAN-1.0 A5). While a person has rows, files or devices, the base may not delete her (PersonDeleteGuard);
    // the administrator either only blocks her, or deletes her notes for good here first. There is no handing over to another person in 1.0.
    public sealed class PersonNotes(NpgsqlDataSource data, AssetService assets)
    {
        public async Task<NotesCount> CountAsync(Guid person, CancellationToken ct)
        {
            var rows = new Dictionary<string, long>(StringComparer.Ordinal);
            long deleted = 0;
            await using (var command = data.CreateCommand("select kind, deleted, count(*) from entities where owner_id = $1 group by kind, deleted"))
            {
                command.Parameters.Add(new NpgsqlParameter { Value = person });
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (reader.GetBoolean(1))
                    {
                        deleted += reader.GetInt64(2);
                    }
                    else
                    {
                        rows[reader.GetString(0)] = reader.GetInt64(2);
                    }
                }
            }

            return new NotesCount(
                rows,
                deleted,
                await ScalarAsync("select count(*) from assets where owner_id = $1", person, ct),
                await ScalarAsync("select count(*) from device_tokens where person_id = $1 and revoked_at is null", person, ct),
                await ScalarAsync("select count(*) from shares where (owner_id = $1 or recipient_id = $1) and revoked_at is null", person, ct));
        }

        // Deletes everything of the person in one transaction under the lock of the sync, so no push of hers lands half way: her rows, her files (rows and files on disk),
        // her shares in both roles, her device keys and pairing codes. The person herself stays (the administration of the base deletes her afterwards). Returns what was
        // deleted, or null when the numbers the administrator confirmed are no longer the numbers (something changed since she looked): then nothing is deleted.
        public async Task<NotesCount?> PurgeAsync(Guid person, long confirmedRows, long confirmedFiles, CancellationToken ct)
        {
            var files = new List<Guid>();
            NotesCount before;
            await using (var connection = await data.OpenConnectionAsync(ct))
            await using (var transaction = await connection.BeginTransactionAsync(ct))
            {
                await using (var gate = new NpgsqlCommand("select pg_advisory_xact_lock($1)", connection, transaction) { Parameters = { new() { Value = SyncService.PushLock } } })
                {
                    await gate.ExecuteNonQueryAsync(ct);
                }

                before = await CountAsync(person, ct);
                if (before.LiveRows != confirmedRows || before.Files != confirmedFiles)
                {
                    return null;
                }

                await using (var list = new NpgsqlCommand("select id from assets where owner_id = $1", connection, transaction))
                {
                    list.Parameters.Add(new NpgsqlParameter { Value = person });
                    await using var reader = await list.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        files.Add(reader.GetGuid(0));
                    }
                }

                foreach (var sql in new[]
                {
                    "delete from entities where owner_id = $1",
                    "delete from entity_history where owner_id = $1",
                    "delete from notebook_resets where owner_id = $1",
                    "delete from page_departures where owner_id = $1",
                    "delete from ai_usage_person where person_id = $1",
                    "delete from assets where owner_id = $1",
                    // What this person shared is taken back, not deleted: the recipients' devices are told the notebooks are gone (PLAN-1.0 H1)
                    "update shares set revoked_at = now(), revoked_seq = nextval('change_seq') where owner_id = $1 and revoked_at is null",
                    "delete from shares where recipient_id = $1",
                    "delete from device_tokens where person_id = $1",
                    "delete from pairing_codes where person_id = $1",
                })
                {
                    await using var command = new NpgsqlCommand(sql, connection, transaction);
                    command.Parameters.Add(new NpgsqlParameter { Value = person, NpgsqlDbType = NpgsqlDbType.Uuid });
                    await command.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
            }

            // Only after the commit: a file whose row is gone is never served again, so a file left on disk by a failure here harms nobody.
            foreach (var file in files)
            {
                try
                {
                    assets.DeleteFile(file);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // The rows are gone and the deletion is written to the security log by the caller; a file that stays is never served again.
                }
            }

            return before;
        }

        public async Task<bool> HasAnyAsync(Guid person, CancellationToken ct) =>
            await ScalarAsync(
                """
                select (select count(*) from (select 1 from entities where owner_id = $1 limit 1) r)
                     + (select count(*) from (select 1 from assets where owner_id = $1 limit 1) a)
                     + (select count(*) from (select 1 from device_tokens where person_id = $1 and revoked_at is null limit 1) d)
                """, person, ct) > 0;

        private async Task<long> ScalarAsync(string sql, Guid person, CancellationToken ct)
        {
            await using var command = data.CreateCommand(sql);
            command.Parameters.Add(new NpgsqlParameter { Value = person });
            return (long)(await command.ExecuteScalarAsync(ct))!;
        }
    }
}
