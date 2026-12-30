using Npgsql;
using NpgsqlTypes;

namespace JuNotes.Backend.School
{
    /// <summary>A person's connection as stored. The key stays sealed here (<see cref="UntisSync"/> opens it for a call only).</summary>
    public sealed record UntisConnection(Guid Owner, string Server, string School, string User, string KeySealed, UntisElement Element, DateTimeOffset ConnectedAt, DateTimeOffset? LastAttempt, DateTimeOffset? LastSuccess,
        string? LastError, int Failures, DateTimeOffset? NextTry, FetchKind NextKind, TimeSpan Shift)
    {
        public override string ToString() => $"UntisConnection {{ Owner = {Owner} }}";
    }

    /// <summary>What one fetch brought. A part that is null was not asked for (or not allowed) and stays as it is.</summary>
    public sealed record UntisData(IReadOnlyList<IcsEvent> Events, IReadOnlyList<StoredHomework>? Homework, IReadOnlyList<StoredExam>? Exams, IReadOnlyList<StoredMessage>? Messages);

    /// <summary>The rows of Untis (database/migrations/0019_untis.sql). Every statement names the owner. The person's data is read through <see cref="SchoolStore"/>.</summary>
    public sealed class UntisStore(NpgsqlDataSource dataSource)
    {
        private const string Columns = "c.owner_id, c.server, c.school, c.user_name, c.key_sealed, c.element_id, c.element_type, c.connected_at, c.last_attempt, c.last_success, c.last_error, c.failures, c.next_try, c.next_kind, c.shift_seconds";

        public async Task<UntisConnection?> GetAsync(Guid owner, CancellationToken ct)
        {
            await using var command = dataSource.CreateCommand($"select {Columns} from untis_connections c where c.owner_id = $1");
            command.Parameters.AddWithValue(owner);
            await using var reader = await command.ExecuteReaderAsync(ct);
            return await reader.ReadAsync(ct) ? Read(reader) : null;
        }

        /// <summary>The connections whose next fetch is due; none of a person who is blocked, no longer active or whose access has ended.</summary>
        public async Task<IReadOnlyList<UntisConnection>> DueAsync(DateTimeOffset now, CancellationToken ct)
        {
            var result = new List<UntisConnection>();
            await using var command = dataSource.CreateCommand(
                $"select {Columns} from untis_connections c where c.next_try <= $1 and not exists (select 1 from users u where u.id = c.owner_id and (u.state <> 'active' or u.hub_ended_at is not null)) order by c.next_try");
            command.Parameters.AddWithValue(now.ToUniversalTime());
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(Read(reader));
            }

            return result;
        }

        /// <summary>The days the person's own timetable has a lesson on, from <paramref name="from"/> on.</summary>
        public async Task<HashSet<DateOnly>> SchoolDaysAsync(Guid owner, DateTimeOffset from, TimeZoneInfo zone, CancellationToken ct)
        {
            var days = new HashSet<DateOnly>();
            await using var command = dataSource.CreateCommand("select starts_at from calendar_events where owner_id = $1 and starts_at >= $2 and not all_day");
            command.Parameters.AddWithValue(owner);
            command.Parameters.AddWithValue(from.ToUniversalTime());
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                days.Add(UntisPlan.DayOf(reader.GetFieldValue<DateTimeOffset>(0), zone));
            }

            return days;
        }

        /// <summary>A new connection with its first fetch, in one transaction; what an earlier connection of the person had stored is gone.</summary>
        public async Task ConnectAsync(UntisConnection connection, UntisData data, CancellationToken ct)
        {
            await using var open = await dataSource.OpenConnectionAsync(ct);
            await using var transaction = await open.BeginTransactionAsync(ct);
            await DeleteAsync(open, transaction, connection.Owner, ct);
            await using (var insert = new NpgsqlCommand(
                "insert into untis_connections (owner_id, server, school, user_name, key_sealed, element_id, element_type, connected_at, last_attempt, last_success, last_error, failures, next_try, next_kind, shift_seconds) "
                + "values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, null, 0, $11, $12, $13)", open, transaction))
            {
                foreach (var value in new object[]
                {
                    connection.Owner, connection.Server, connection.School, connection.User, connection.KeySealed, connection.Element.Id, connection.Element.Type, connection.ConnectedAt.ToUniversalTime(),
                    connection.ConnectedAt.ToUniversalTime(), connection.ConnectedAt.ToUniversalTime(), connection.NextTry!.Value.ToUniversalTime(), (int)connection.NextKind, (int)connection.Shift.TotalSeconds,
                })
                {
                    insert.Parameters.AddWithValue(value);
                }

                await insert.ExecuteNonQueryAsync(ct);
            }

            await ReplaceAsync(open, transaction, connection.Owner, data, ct);
            await transaction.CommitAsync(ct);
        }

        /// <summary>Notes that Untis is about to be asked, and when at the earliest again if no outcome follows. False when the connection is gone.</summary>
        public async Task<bool> ClaimAsync(UntisConnection connection, DateTimeOffset now, DateTimeOffset? nextTry, CancellationToken ct)
        {
            await using var command = dataSource.CreateCommand("update untis_connections set last_attempt = $3, next_try = $4 where owner_id = $1 and connected_at = $2");
            command.Parameters.AddWithValue(connection.Owner);
            command.Parameters.AddWithValue(connection.ConnectedAt.ToUniversalTime());
            command.Parameters.Add(Moment(now));
            command.Parameters.Add(Moment(nextTry));
            return await command.ExecuteNonQueryAsync(ct) > 0;
        }

        /// <summary>
        /// The outcome of a fetch and what it brought (null: nothing came). False, and nothing is written, when the connection it was made with is gone: a fetch that was still running when the person
        /// pressed "Trennen" (or connected anew) does not bring anything back.
        /// </summary>
        public async Task<bool> RecordAsync(UntisConnection connection, UntisData? data, CancellationToken ct)
        {
            await using var open = await dataSource.OpenConnectionAsync(ct);
            await using var transaction = await open.BeginTransactionAsync(ct);
            await using (var update = new NpgsqlCommand(
                "update untis_connections set last_attempt = $3, last_success = $4, last_error = $5, failures = $6, next_try = $7, next_kind = $8 where owner_id = $1 and connected_at = $2", open, transaction))
            {
                update.Parameters.AddWithValue(connection.Owner);
                update.Parameters.AddWithValue(connection.ConnectedAt.ToUniversalTime());
                update.Parameters.Add(Moment(connection.LastAttempt));
                update.Parameters.Add(Moment(connection.LastSuccess));
                update.Parameters.Add(new NpgsqlParameter { Value = (object?)connection.LastError ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                update.Parameters.AddWithValue(connection.Failures);
                update.Parameters.Add(Moment(connection.NextTry));
                update.Parameters.AddWithValue((int)connection.NextKind);
                if (await update.ExecuteNonQueryAsync(ct) == 0)
                {
                    return false;
                }
            }

            if (data is not null)
            {
                await ReplaceAsync(open, transaction, connection.Owner, data, ct);
            }

            await transaction.CommitAsync(ct);
            return true;
        }

        /// <summary>"Trennen": the key and everything that came with it, at once.</summary>
        public async Task DeleteAsync(Guid owner, CancellationToken ct)
        {
            await using var open = await dataSource.OpenConnectionAsync(ct);
            await using var transaction = await open.BeginTransactionAsync(ct);
            await DeleteAsync(open, transaction, owner, ct);
            await transaction.CommitAsync(ct);
        }

        // The connection first: a fetch that records its outcome at the same moment waits for this row and then finds nothing.
        private static async Task DeleteAsync(NpgsqlConnection open, NpgsqlTransaction transaction, Guid owner, CancellationToken ct)
        {
            foreach (var table in new[] { "untis_connections", "calendar_events", "untis_homework", "untis_exams", "untis_messages" })
            {
                await ExecuteAsync(open, transaction, $"delete from {table} where owner_id = $1", ct, owner);
            }
        }

        private static async Task ReplaceAsync(NpgsqlConnection open, NpgsqlTransaction transaction, Guid owner, UntisData data, CancellationToken ct)
        {
            await SchoolStore.ReplaceEventsAsync(open, transaction, UntisEvents.Source, owner, data.Events, ct);
            if (data.Homework is { } homework)
            {
                await ExecuteAsync(open, transaction, "delete from untis_homework where owner_id = $1", ct, owner);
                foreach (var item in homework)
                {
                    await ExecuteAsync(open, transaction, "insert into untis_homework (owner_id, id, subject, assigned_on, due_on, body, remark, done) values ($1, $2, $3, $4, $5, $6, $7, $8) on conflict do nothing", ct,
                        owner, item.Id, SchoolStore.CleanOrNull(item.Subject), item.Assigned, item.Due, item.Text, SchoolStore.CleanOrNull(item.Remark), item.Done);
                }
            }

            if (data.Exams is { } exams)
            {
                await ExecuteAsync(open, transaction, "delete from untis_exams where owner_id = $1", ct, owner);
                foreach (var item in exams)
                {
                    await ExecuteAsync(open, transaction, "insert into untis_exams (owner_id, id, starts_at, ends_at, subject, name, body) values ($1, $2, $3, $4, $5, $6, $7) on conflict do nothing", ct,
                        owner, item.Id, item.Start.ToUniversalTime(), item.End.ToUniversalTime(), SchoolStore.CleanOrNull(item.Subject), item.Name, SchoolStore.CleanOrNull(item.Text));
                }
            }

            if (data.Messages is { } messages)
            {
                await ExecuteAsync(open, transaction, "delete from untis_messages where owner_id = $1", ct, owner);
                foreach (var item in messages)
                {
                    await ExecuteAsync(open, transaction, "insert into untis_messages (owner_id, id, day, title, body) values ($1, $2, $3, $4, $5) on conflict do nothing", ct,
                        owner, item.Id, item.Day, item.Title, item.Body);
                }
            }
        }

        private static async Task ExecuteAsync(NpgsqlConnection open, NpgsqlTransaction transaction, string sql, CancellationToken ct, params object[] values)
        {
            await using var command = new NpgsqlCommand(sql, open, transaction);
            foreach (var value in values)
            {
                command.Parameters.AddWithValue(value);
            }

            await command.ExecuteNonQueryAsync(ct);
        }

        private static NpgsqlParameter Moment(DateTimeOffset? at) => new() { Value = at is { } moment ? moment.ToUniversalTime() : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz };

        private static UntisConnection Read(NpgsqlDataReader reader) => new(
            reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), new UntisElement(reader.GetInt64(5), reader.GetString(6)), reader.GetFieldValue<DateTimeOffset>(7),
            reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8), reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9), reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetInt32(11),
            reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12), (FetchKind)reader.GetInt32(13), TimeSpan.FromSeconds(reader.GetInt32(14)));
    }
}
