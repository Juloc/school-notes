using System.Text.Json.Serialization;
using Npgsql;
using NpgsqlTypes;

namespace JuNotes.Backend.School
{
    /// <summary>An event of the timetable as it is read. <c>Code</c>, <c>RoomName</c> and <c>Change</c> come from Untis only and are left out of the answer otherwise (/api/v1 only grows).</summary>
    public sealed record StoredEvent(string Uid, DateTimeOffset Start, DateTimeOffset End, string Summary, string? Location, string? Description, bool Cancelled, bool AllDay)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Code { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RoomName { get; init; }

        /// <summary>"room", "substitution" or "extra"; null for a lesson as planned. A cancelled lesson says so in <c>Cancelled</c>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Change { get; init; }
    }

    public sealed record StoredNews(string Key, string Title, string? Link, DateTimeOffset? PublishedAt, string? Summary);

    public sealed record StoredHomework(long Id, string? Subject, DateOnly Assigned, DateOnly Due, string Text, string? Remark, bool Done);

    public sealed record StoredExam(long Id, DateTimeOffset Start, DateTimeOffset End, string? Subject, string Name, string? Text);

    public sealed record StoredMessage(long Id, DateOnly Day, string Title, string Body);

    /// <summary>
    /// What the school module has stored. A person's own rows carry their id (<c>owner_id</c>, from Untis). Rows without one are the feed of the installation (the iCal link), which belongs to the person the shared
    /// token was written down for (app_instance_settings, key token_owner), and to nobody else; before anybody is written down, only the shared token of a server without accounts reads it.
    /// </summary>
    public sealed class SchoolStore(NpgsqlDataSource dataSource)
    {
        // PostgreSQL refuses a NUL character in text: a feed that carries one would fail the whole import.
        internal static string Clean(string value) => value.Replace("\0", string.Empty, StringComparison.Ordinal);

        internal static object CleanOrNull(string? value) => value is null ? DBNull.Value : Clean(value);

        // The feed of the installation is replaced as a whole in one transaction: a half-imported timetable is never visible.
        public async Task ReplaceEventsAsync(string source, IReadOnlyList<IcsEvent> events, CancellationToken ct)
        {
            await using var connection = await dataSource.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await ReplaceEventsAsync(connection, transaction, source, null, events, ct);
            await transaction.CommitAsync(ct);
        }

        internal static async Task ReplaceEventsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string source, Guid? owner, IReadOnlyList<IcsEvent> events, CancellationToken ct)
        {
            await using (var delete = new NpgsqlCommand("delete from calendar_events where source = $1 and owner_id is not distinct from $2", connection, transaction)
            {
                Parameters = { new() { Value = source }, new() { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid } },
            })
            {
                await delete.ExecuteNonQueryAsync(ct);
            }

            foreach (var item in events)
            {
                await using var insert = new NpgsqlCommand(
                    "insert into calendar_events (source, uid, starts_at, ends_at, summary, location, description, cancelled, all_day, owner_id, code, room_name, change) "
                    + "values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13) on conflict do nothing",
                    connection, transaction);
                insert.Parameters.Add(new NpgsqlParameter { Value = source });
                insert.Parameters.Add(new NpgsqlParameter { Value = Clean(item.Uid) });
                insert.Parameters.Add(new NpgsqlParameter { Value = item.Start.ToUniversalTime() });
                insert.Parameters.Add(new NpgsqlParameter { Value = item.End.ToUniversalTime() });
                insert.Parameters.Add(new NpgsqlParameter { Value = Clean(item.Summary) });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.Location) });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.Description) });
                insert.Parameters.Add(new NpgsqlParameter { Value = item.Cancelled });
                insert.Parameters.Add(new NpgsqlParameter { Value = item.AllDay });
                insert.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.Code) });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.RoomName) });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.Change) });
                await insert.ExecuteNonQueryAsync(ct);
            }
        }

        public async Task ReplaceNewsAsync(string source, IReadOnlyList<NewsItem> items, CancellationToken ct)
        {
            await using var connection = await dataSource.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using (var delete = new NpgsqlCommand("delete from school_news where source = $1", connection, transaction) { Parameters = { new() { Value = source } } })
            {
                await delete.ExecuteNonQueryAsync(ct);
            }

            foreach (var item in items)
            {
                await using var insert = new NpgsqlCommand(
                    "insert into school_news (source, guid, title, link, published_at, summary) values ($1, $2, $3, $4, $5, $6) on conflict do nothing", connection, transaction);
                insert.Parameters.Add(new NpgsqlParameter { Value = source });
                insert.Parameters.Add(new NpgsqlParameter { Value = Clean(item.Key) });
                insert.Parameters.Add(new NpgsqlParameter { Value = Clean(item.Title) });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.Link) });
                insert.Parameters.Add(new NpgsqlParameter { Value = (object?)item.PublishedAt?.ToUniversalTime() ?? DBNull.Value });
                insert.Parameters.Add(new NpgsqlParameter { Value = CleanOrNull(item.Summary) });
                await insert.ExecuteNonQueryAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        /// <summary>
        /// The one reader of a person's events: their own, and the feed of the installation if it belongs to them. <paramref name="person"/> is null only for the shared token of a server without accounts.
        /// Nobody reads another person's events through it, an administrator neither.
        /// </summary>
        public async Task<IReadOnlyList<StoredEvent>> EventsAsync(Guid? person, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
        {
            var result = new List<StoredEvent>();
            await using var command = dataSource.CreateCommand(
                "select uid, starts_at, ends_at, summary, location, description, cancelled, all_day, code, room_name, change from calendar_events where starts_at < $2 and ends_at >= $1 "
                + "and (owner_id = $3 or (owner_id is null and (exists (select 1 from app_instance_settings where key = 'token_owner' and value = $3::text) "
                + "or ($3 is null and not exists (select 1 from app_instance_settings where key = 'token_owner'))))) order by starts_at, summary limit 2000");
            command.Parameters.Add(new NpgsqlParameter { Value = from.ToUniversalTime() });
            command.Parameters.Add(new NpgsqlParameter { Value = to.ToUniversalTime() });
            command.Parameters.Add(Person(person));
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new StoredEvent(reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetBoolean(6), reader.GetBoolean(7))
                {
                    Code = reader.IsDBNull(8) ? null : reader.GetString(8),
                    RoomName = reader.IsDBNull(9) ? null : reader.GetString(9),
                    Change = reader.IsDBNull(10) ? null : reader.GetString(10),
                });
            }

            return result;
        }

        /// <summary>The person's own homework, due first.</summary>
        public async Task<IReadOnlyList<StoredHomework>> HomeworkAsync(Guid person, CancellationToken ct)
        {
            var result = new List<StoredHomework>();
            await using var command = dataSource.CreateCommand("select id, subject, assigned_on, due_on, body, remark, done from untis_homework where owner_id = $1 order by due_on, id");
            command.Parameters.Add(Person(person));
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new StoredHomework(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetFieldValue<DateOnly>(2), reader.GetFieldValue<DateOnly>(3), reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetBoolean(6)));
            }

            return result;
        }

        /// <summary>The person's own exams, the next first.</summary>
        public async Task<IReadOnlyList<StoredExam>> ExamsAsync(Guid person, CancellationToken ct)
        {
            var result = new List<StoredExam>();
            await using var command = dataSource.CreateCommand("select id, starts_at, ends_at, subject, name, body from untis_exams where owner_id = $1 order by starts_at, id");
            command.Parameters.Add(Person(person));
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new StoredExam(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetFieldValue<DateTimeOffset>(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }

            return result;
        }

        /// <summary>The messages of the day the person got with the last fetch.</summary>
        public async Task<IReadOnlyList<StoredMessage>> MessagesAsync(Guid person, CancellationToken ct)
        {
            var result = new List<StoredMessage>();
            await using var command = dataSource.CreateCommand("select id, day, title, body from untis_messages where owner_id = $1 order by id");
            command.Parameters.Add(Person(person));
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new StoredMessage(reader.GetInt64(0), reader.GetFieldValue<DateOnly>(1), reader.GetString(2), reader.GetString(3)));
            }

            return result;
        }

        private static NpgsqlParameter Person(Guid? person) => new() { Value = (object?)person ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid };

        public async Task<IReadOnlyList<StoredNews>> NewsAsync(int limit, CancellationToken ct)
        {
            var result = new List<StoredNews>();
            await using var command = dataSource.CreateCommand("select guid, title, link, published_at, summary from school_news order by published_at desc nulls last, title limit $1");
            command.Parameters.Add(new NpgsqlParameter { Value = Math.Clamp(limit, 1, 100) });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(new StoredNews(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
            }

            return result;
        }
    }
}
