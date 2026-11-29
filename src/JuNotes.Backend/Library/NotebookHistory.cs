using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Service;
using Npgsql;
using NpgsqlTypes;

namespace JuNotes.Backend.Library
{
    // A moment a notebook can be set back to: the end of a stretch of changes (a pause of more than five minutes ends it), and how many changes the stretch had.
    public sealed record HistoryMoment(DateTimeOffset At, int Changes);

    // What a reset changed: rows put back to their earlier version (strokes that were deleted come back as new strokes), and rows taken away (made after the moment).
    public sealed record ResetResult(int Restored, int Removed);

    public enum ResetRefusal
    {
        None,

        // no such notebook, or not this person's (the same answer for both)
        NotFound,

        // older than thirty days, in the future, or before the notebook existed
        OutOfRange,
    }

    // Resetting a notebook to an earlier state (PLAN-1.0 A6, owner's decision of 28.11.2026). The server keeps every earlier version of a row for thirty days (migration
    // 0013: a trigger copies the old version into entity_history when the content of a row changes). The state at a moment is read from both tables; a reset writes new
    // changes with new numbers, so it reaches every device like any other change and can itself be reset. Whose: everything is read and written only for the owner of the
    // notebook (owner_id), under the lock of the sync.
    public sealed class NotebookHistory(NpgsqlDataSource data, TimeProvider time)
    {
        public static readonly TimeSpan Keep = TimeSpan.FromDays(30);
        public static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

        // How far before the first change in the window its "before" moment lies: less than any two changes apart, more than the microseconds PostgreSQL counts.
        private static readonly TimeSpan BeforeFirst = TimeSpan.FromMilliseconds(1);

        private sealed record Version(string Kind, Guid Id, Guid? Parent, string? Payload, bool Deleted, DateTimeOffset? From, DateTimeOffset? To)
        {
            public bool IsCurrent => To is null;

            public bool StandsAt(DateTimeOffset at) => (From is null || From <= at) && (To is null || at < To);
        }

        // The moments to choose from, newest first; null when the notebook is not this person's. The newest stretch is left out: it is the state the notebook is in now;
        // the oldest moment is the state before the first stretch in the window, when the notebook stood then.
        public async Task<IReadOnlyList<HistoryMoment>?> MomentsAsync(Guid notebook, Guid? owner, CancellationToken ct)
        {
            await using var connection = await data.OpenConnectionAsync(ct);
            var versions = await LoadAsync(connection, null, notebook, owner, ct);
            if (!versions.Any(version => version.Kind == EntityKinds.Notebook && version.IsCurrent))
            {
                return null;
            }

            var since = time.GetUtcNow() - Keep;
            var times = versions.SelectMany(version => new[] { version.From, version.To }).OfType<DateTimeOffset>().Where(at => at >= since).Order().ToList();
            var resets = await ResetTimesAsync(connection, notebook, owner, ct);
            var moments = new List<HistoryMoment>();
            foreach (var at in times)
            {
                // A reset stands on its own: never merged with the writing just before or after it.
                if (moments.Count > 0 && (at == moments[^1].At || (at - moments[^1].At <= Pause && !resets.Contains(at) && !resets.Contains(moments[^1].At))))
                {
                    moments[^1] = new HistoryMoment(at, moments[^1].Changes + 1);
                }
                else
                {
                    moments.Add(new HistoryMoment(at, 1));
                }
            }

            if (moments.Count > 0)
            {
                moments.RemoveAt(moments.Count - 1);
            }

            moments.Reverse();

            // The state just before the first change inside the window, if the notebook already stood then (made earlier, or before migration 0013): without it a quiet
            // notebook with one accidental erase today would offer nothing. No change belongs to this moment, so it counts none.
            var before = times.Count > 0 ? times[0] - BeforeFirst : since;
            if (before > since && versions.Any(version => version.Kind == EntityKinds.Notebook && !version.Deleted && version.StandsAt(before)))
            {
                moments.Add(new HistoryMoment(before, 0));
            }

            return moments;
        }

        // Sets the notebook back to how it stood at the moment: every row of it (the notebook, its pages, the strokes and objects on them) gets the version it had then;
        // what was made later is deleted; a stroke deleted since comes back as a new stroke (a stroke is only ever added or deleted, also on the iPad).
        public async Task<(ResetResult? Result, ResetRefusal Refusal)> ResetAsync(Guid notebook, Guid? owner, DateTimeOffset at, CancellationToken ct)
        {
            var now = time.GetUtcNow();
            await using var connection = await data.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using (var gate = new NpgsqlCommand("select pg_advisory_xact_lock($1)", connection, transaction) { Parameters = { new() { Value = SyncService.PushLock } } })
            {
                await gate.ExecuteNonQueryAsync(ct);
            }

            var versions = await LoadAsync(connection, transaction, notebook, owner, ct);
            if (!versions.Any(version => version.Kind == EntityKinds.Notebook && version.IsCurrent))
            {
                return (null, ResetRefusal.NotFound);
            }

            if (at < now - Keep || at > now || versions.FirstOrDefault(version => version.Kind == EntityKinds.Notebook && version.StandsAt(at)) is not { Deleted: false })
            {
                return (null, ResetRefusal.OutOfRange);
            }

            // A reset touches only what belongs to the notebook now (owner's rule of 29.11.2026). The pages it touches stand in it now and either stood in it at the moment or
            // were made in it later. A page that came in from another notebook after the moment stays, with everything on it; a page that went to another notebook after
            // the moment stays there, untouched.
            var touched = new HashSet<Guid>();
            foreach (var page in versions.Where(version => version.Kind == EntityKinds.Page).GroupBy(version => version.Id))
            {
                var pageThen = page.FirstOrDefault(version => version.StandsAt(at));
                if (page.FirstOrDefault(version => version.IsCurrent)?.Parent == notebook
                    && (pageThen is not null ? pageThen.Parent == notebook : page.All(version => version.Parent == notebook)))
                {
                    touched.Add(page.Key);
                }
            }

            var restored = 0;
            var removed = 0;
            var order = new[] { EntityKinds.Notebook, EntityKinds.Page, EntityKinds.Stroke, EntityKinds.PageObject };
            foreach (var group in versions.GroupBy(version => (version.Kind, version.Id)).OrderBy(group => Array.IndexOf(order, group.Key.Kind)))
            {
                var then = group.FirstOrDefault(version => version.StandsAt(at));
                var current = group.FirstOrDefault(version => version.IsCurrent);
                if (group.Key.Kind == EntityKinds.Page && !touched.Contains(group.Key.Id))
                {
                    continue;
                }

                // A stroke or object is touched only on a touched page, now and at the moment.
                if (group.Key.Kind is not (EntityKinds.Notebook or EntityKinds.Page)
                    && (current?.Parent is not { } pageNow || !touched.Contains(pageNow) || (then?.Parent is { } pageThenId && !touched.Contains(pageThenId))))
                {
                    continue;
                }

                var aliveThen = then is { Deleted: false };
                var aliveNow = current is { Deleted: false };
                if (group.Key.Kind == EntityKinds.Stroke)
                {
                    if (aliveThen && !aliveNow)
                    {
                        await InsertAsync(connection, transaction, EntityKinds.Stroke, Guid.NewGuid(), then!.Parent, then.Payload, owner, ct);
                        restored++;
                    }
                    else if (!aliveThen && aliveNow)
                    {
                        await ExecAsync(connection, transaction, "update entities set deleted = true, seq = nextval('change_seq') where kind = $1 and id = $2", group.Key.Kind, group.Key.Id, null, null, ct);
                        removed++;
                    }
                }
                else if (aliveThen)
                {
                    if (current is null)
                    {
                        await InsertAsync(connection, transaction, group.Key.Kind, group.Key.Id, then!.Parent, then.Payload, owner, ct);
                        restored++;
                    }
                    else if (current.Deleted || current.Parent != then!.Parent || !SameJson(current.Payload, then.Payload))
                    {
                        await ExecAsync(connection, transaction, "update entities set parent_id = $3, payload = $4::jsonb, deleted = false, seq = nextval('change_seq') where kind = $1 and id = $2", group.Key.Kind, group.Key.Id, then!.Parent, then.Payload, ct);
                        restored++;
                    }
                }
                else if (aliveNow)
                {
                    await ExecAsync(connection, transaction, "update entities set payload = null, deleted = true, seq = nextval('change_seq') where kind = $1 and id = $2", group.Key.Kind, group.Key.Id, null, null, ct);
                    removed++;
                }
            }

            await using (var mark = new NpgsqlCommand("insert into notebook_resets (notebook_id, owner_id, at) values ($1, $2, now())", connection, transaction))
            {
                mark.Parameters.Add(new NpgsqlParameter { Value = notebook });
                mark.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                await mark.ExecuteNonQueryAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return (new ResetResult(restored, removed), ResetRefusal.None);
        }

        // Versions older than thirty days go, and the marks of old resets; run now and then (HistoryWorker). Returns how many versions went.
        public async Task<int> PruneAsync(CancellationToken ct)
        {
            await using (var resets = data.CreateCommand("delete from notebook_resets where at < $1"))
            {
                resets.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow() - Keep });
                await resets.ExecuteNonQueryAsync(ct);
            }

            await using var command = data.CreateCommand("delete from entity_history where valid_to < $1");
            command.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow() - Keep });
            return await command.ExecuteNonQueryAsync(ct);
        }

        private static async Task<HashSet<DateTimeOffset>> ResetTimesAsync(NpgsqlConnection connection, Guid notebook, Guid? owner, CancellationToken ct)
        {
            await using var command = new NpgsqlCommand("select at from notebook_resets where notebook_id = $1 and owner_id is not distinct from $2", connection);
            command.Parameters.Add(new NpgsqlParameter { Value = notebook });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            var set = new HashSet<DateTimeOffset>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                set.Add(reader.GetFieldValue<DateTimeOffset>(0));
            }

            return set;
        }

        // Every version of every row of the notebook, current and earlier, of this owner only: the notebook, every page that ever hung under it, and every stroke and object
        // that ever hung under one of those pages.
        private static async Task<List<Version>> LoadAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid notebook, Guid? owner, CancellationToken ct)
        {
            const string Sql = """
                with pages as (
                    select id from entities where kind = 'page' and parent_id = $1 and owner_id is not distinct from $2
                    union select entity_id from entity_history where kind = 'page' and parent_id = $1 and owner_id is not distinct from $2
                ), keys as (
                    select 'notebook'::text as kind, $1::uuid as id
                    union select 'page', id from pages
                    union select kind, id from entities where parent_id in (select id from pages) and kind in ('stroke', 'object') and owner_id is not distinct from $2
                    union select kind, entity_id from entity_history where parent_id in (select id from pages) and kind in ('stroke', 'object') and owner_id is not distinct from $2
                )
                select e.kind, e.id, e.parent_id, e.payload::text, e.deleted, e.changed_at, null::timestamptz
                  from entities e join keys k on k.kind = e.kind and k.id = e.id where e.owner_id is not distinct from $2
                union all
                select h.kind, h.entity_id, h.parent_id, h.payload::text, h.deleted, h.valid_from, h.valid_to
                  from entity_history h join keys k on k.kind = h.kind and k.id = h.entity_id where h.owner_id is not distinct from $2
                """;
            await using var command = new NpgsqlCommand(Sql, connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = notebook });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            var list = new List<Version>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new Version(
                    reader.GetString(0),
                    reader.GetGuid(1),
                    reader.IsDBNull(2) ? null : reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                    reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)));
            }

            return list;
        }

        // jsonb comes back in one normal form, so the text of two versions is equal when the content is.
        private static bool SameJson(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

        private static async Task InsertAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string kind, Guid id, Guid? parent, string? payload, Guid? owner, CancellationToken ct)
        {
            await using var command = new NpgsqlCommand("insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id) values ($1, $2, $3, $4::jsonb, false, nextval('change_seq'), $5)", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = kind });
            command.Parameters.Add(new NpgsqlParameter { Value = id });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)parent ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)payload ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            await command.ExecuteNonQueryAsync(ct);
        }

        private static async Task ExecAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, string kind, Guid id, Guid? parent, string? payload, CancellationToken ct)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = kind });
            command.Parameters.Add(new NpgsqlParameter { Value = id });
            if (sql.Contains("$3", StringComparison.Ordinal))
            {
                command.Parameters.Add(new NpgsqlParameter { Value = (object?)parent ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                command.Parameters.Add(new NpgsqlParameter { Value = (object?)payload ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            }

            await command.ExecuteNonQueryAsync(ct);
        }
    }
}
