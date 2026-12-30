using Base.Accounts;
using Base.Core;
using JuNotes.Backend.Database;
using JuNotes.Backend.School;

namespace JuNotes.Backend.Tests
{
    // The connection of a person against the stand-in: two people, disconnecting, the key, the plan over a week, failures, and the database of today.
    public class UntisSyncTests
    {
        private static readonly DateOnly Wednesday = new(2027, 1, 13);

        private static List<DateOnly> SchoolDays() => [.. Enumerable.Range(0, 5).SelectMany(week => Enumerable.Range(0, 3).Select(day => Wednesday.AddDays(week * 7 + day)))];

        private sealed class Scene(TestDatabase database, FakeUntisServer server, ManualTime time) : IAsyncDisposable
        {
            public TestDatabase Database { get; } = database;

            public FakeUntisServer Server { get; } = server;

            public ManualTime Time { get; } = time;

            public Lines<UntisSync> Log { get; } = new();

            public SchoolStore School { get; } = new(database.Data);

            public UntisStore Store { get; } = new(database.Data);

            private UntisSync? _sync;

            public UntisSync Sync => _sync ??= new UntisSync(new UntisClient(new HttpClient(Server), Time), Store, new RowSecret(new SecretBox(Convert.ToBase64String(new byte[32]))), new SchoolOptions(), Time, Log);

            public Guid Anna { get; } = Guid.NewGuid();

            public Guid Ben { get; } = Guid.NewGuid();

            public static async Task<Scene> StartAsync()
            {
                var database = await TestDatabase.CreateCurrentAsync();
                // the base's table of people, as far as the fetches ask it (nobody blocked)
                await using (var users = database.Data.CreateCommand("create table users (id uuid primary key, state text not null, hub_ended_at timestamptz)"))
                {
                    await users.ExecuteNonQueryAsync();
                }

                var server = new FakeUntisServer();
                server.Accounts["anna"] = new FakeUntisServer.Account { Days = SchoolDays() };
                server.Accounts["ben"] = new FakeUntisServer.Account { Subject = "Sport", Code = "SP", Days = [Wednesday] };
                // Monday 11 January 2027, 12:00 in Berlin
                return new Scene(database, server, new ManualTime(new DateTimeOffset(2027, 1, 11, 11, 0, 0, TimeSpan.Zero)));
            }

            public static UntisAccount Account(string user) => UntisAccount.TryParse(FakeUntisServer.Qr(user), out _)!;

            public Task<IReadOnlyList<StoredEvent>> EventsAsync(Guid? person) => School.EventsAsync(person, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), default);

            public async Task<long> CountAsync(string table, Guid owner)
            {
                await using var command = Database.Data.CreateCommand($"select count(*) from {table} where owner_id = $1");
                command.Parameters.AddWithValue(owner);
                return (long)(await command.ExecuteScalarAsync())!;
            }

            public async ValueTask DisposeAsync() => await Database.DisposeAsync();
        }

        [RequiresDatabaseFact]
        public async Task Each_person_reads_their_own_timetable_only_and_the_feed_is_of_the_person_of_the_shared_token()
        {
            await using var scene = await Scene.StartAsync();
            Assert.Null((await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default)).Problem);
            Assert.Equal(["getUserData2017", "getTimetable2017", "getExams2017", "getHomeWork2017", "getMessagesOfDay2017"], scene.Server.Calls.Select(call => call.Method));
            Assert.Null((await scene.Sync.ConnectAsync(scene.Ben, Scene.Account("ben"), default)).Problem);
            await scene.School.ReplaceEventsAsync("timetable", [new IcsEvent("feed-1", scene.Time.GetUtcNow(), scene.Time.GetUtcNow().AddHours(1), "Feed", null, null, false, false)], default);

            // nobody is written down yet: the feed is read only without a person (a server without accounts)
            Assert.Equal(["Feed"], (await scene.EventsAsync(null)).Select(item => item.Summary));
            Assert.All(await scene.EventsAsync(scene.Anna), item => Assert.Equal("Mathematik", item.Summary));
            Assert.All(await scene.EventsAsync(scene.Ben), item => Assert.Equal("Sport", item.Summary));
            Assert.Empty(await scene.EventsAsync(Guid.NewGuid()));

            await using (var pin = scene.Database.Data.CreateCommand($"insert into app_instance_settings (key, value) values ('token_owner', '{scene.Anna}')"))
            {
                await pin.ExecuteNonQueryAsync();
            }

            Assert.Contains(await scene.EventsAsync(scene.Anna), item => item.Summary == "Feed");
            Assert.DoesNotContain(await scene.EventsAsync(scene.Ben), item => item.Summary == "Feed");
            Assert.Empty(await scene.EventsAsync(null));

            var lesson = (await scene.EventsAsync(scene.Anna)).First(item => item.Summary == "Mathematik");
            Assert.Equal(("M", "R1", "Raum 1"), (lesson.Code, lesson.Location, lesson.RoomName));
            Assert.Equal(("Mathematik", "Seite 12"), Assert.Single((await scene.School.HomeworkAsync(scene.Anna, default)).Select(item => (item.Subject, item.Text))));
            Assert.Equal(("Mathematik", "Klausur 1"), Assert.Single((await scene.School.ExamsAsync(scene.Anna, default)).Select(item => (item.Subject, item.Name))));
            Assert.Equal("Die Halle ist zu.", Assert.Single(await scene.School.MessagesAsync(scene.Anna, default)).Body);
            Assert.Empty(await scene.School.HomeworkAsync(Guid.NewGuid(), default));
        }

        [RequiresDatabaseFact]
        public async Task The_key_is_stored_sealed_and_neither_key_nor_names_are_stored_or_logged()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            scene.Server.Accounts["anna"].Error = -8504;
            scene.Time.Advance(TimeSpan.FromMinutes(6));
            await scene.Sync.FetchNowAsync(scene.Anna, default);
            Assert.NotEmpty(scene.Log.All);

            foreach (var table in new[] { "untis_connections", "calendar_events", "untis_homework", "untis_exams", "untis_messages" })
            {
                await using var command = scene.Database.Data.CreateCommand($"select coalesce(string_agg(t::text, ' '), '') from {table} t");
                var rows = (string)(await command.ExecuteScalarAsync())!;
                Assert.DoesNotContain(FakeUntisServer.Key, rows, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Geheimname", rows, StringComparison.Ordinal);
                Assert.DoesNotContain("LEHR", rows, StringComparison.Ordinal);
            }

            var log = string.Join("\n", scene.Log.All);
            Assert.DoesNotContain(FakeUntisServer.Key, log, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("anna", log, StringComparison.Ordinal);
            Assert.DoesNotContain("webuntis", log, StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task Disconnecting_deletes_the_key_and_everything_of_that_person_and_nothing_of_another()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            await scene.Sync.ConnectAsync(scene.Ben, Scene.Account("ben"), default);

            await scene.Sync.DisconnectAsync(scene.Anna, default);

            foreach (var table in new[] { "untis_connections", "calendar_events", "untis_homework", "untis_exams", "untis_messages" })
            {
                Assert.Equal(0, await scene.CountAsync(table, scene.Anna));
                Assert.NotEqual(0, await scene.CountAsync(table, scene.Ben));
            }
        }

        [RequiresDatabaseFact]
        public async Task A_fetch_that_is_still_running_when_the_person_disconnects_brings_nothing_back()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            scene.Time.Advance(TimeSpan.FromMinutes(6));
            scene.Server.During = call => call.Method == "getExams2017" ? scene.Sync.DisconnectAsync(scene.Anna, default) : Task.CompletedTask;

            var outcome = await scene.Sync.FetchNowAsync(scene.Anna, default);

            Assert.Equal(UntisProblems.NotConnected, outcome.Problem);
            Assert.Equal(0, await scene.CountAsync("calendar_events", scene.Anna));
            Assert.Equal(0, await scene.CountAsync("untis_homework", scene.Anna));
        }

        [RequiresDatabaseFact]
        public async Task A_connection_that_fails_stores_nothing()
        {
            await using var scene = await Scene.StartAsync();
            scene.Server.Accounts["anna"].Error = -8500;

            Assert.Equal(UntisProblems.SchoolUnknown, (await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default)).Problem);

            Assert.Null(await scene.Store.GetAsync(scene.Anna, default));
            Assert.Empty(await scene.EventsAsync(scene.Anna));
        }

        [RequiresDatabaseFact]
        public async Task A_week_of_three_school_days_asks_eighteen_times_at_the_planned_hours()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            scene.Server.Calls.Clear();
            var end = new DateTimeOffset(2027, 1, 18, 0, 0, 0, TimeSpan.FromHours(1));

            // the worker looks every minute; the clock jumps to the planned time instead
            while ((await scene.Store.GetAsync(scene.Anna, default))!.NextTry is { } next && next < end)
            {
                scene.Time.Advance(next - scene.Time.GetUtcNow() - TimeSpan.FromMinutes(1));
                var before = scene.Server.Calls.Count;
                await scene.Sync.RunDueAsync(default);
                Assert.Equal(before, scene.Server.Calls.Count);       // not before its time
                scene.Time.Advance(TimeSpan.FromMinutes(1));
                await scene.Sync.RunDueAsync(default);
            }

            Assert.Equal(18, scene.Server.Calls.Count);
            Assert.Equal(6, scene.Server.Calls.Count(call => call.Method == "getTimetable2017"));
            Assert.Equal(6, scene.Server.Calls.Count(call => call.Method == "getMessagesOfDay2017"));
            Assert.Equal(3, scene.Server.Calls.Count(call => call.Method == "getExams2017"));
        }

        [RequiresDatabaseFact]
        public async Task Jetzt_holen_works_at_most_every_five_minutes()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            scene.Server.Calls.Clear();

            var soon = await scene.Sync.FetchNowAsync(scene.Anna, default);
            Assert.Equal(UntisProblems.TooSoon, soon.Problem);
            Assert.InRange(soon.WaitSeconds, 299, 300);
            Assert.Empty(scene.Server.Calls);

            scene.Time.Advance(TimeSpan.FromMinutes(5));
            Assert.Null((await scene.Sync.FetchNowAsync(scene.Anna, default)).Problem);
            Assert.Equal(4, scene.Server.Calls.Count);
            Assert.Equal(UntisProblems.NotConnected, (await scene.Sync.FetchNowAsync(scene.Ben, default)).Problem);
        }

        [RequiresDatabaseFact]
        public async Task A_service_that_is_down_is_asked_again_after_15_30_and_60_minutes_and_then_at_the_planned_time_and_the_lessons_stay()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            var lessons = (await scene.EventsAsync(scene.Anna)).Count;
            scene.Server.Status = 503;
            var planned = (await scene.Store.GetAsync(scene.Anna, default))!.NextTry!.Value;
            scene.Time.Advance(planned - scene.Time.GetUtcNow());

            foreach (var (failure, minutes) in new[] { (1, 15), (2, 30), (3, 60) })
            {
                await scene.Sync.RunDueAsync(default);
                var connection = (await scene.Store.GetAsync(scene.Anna, default))!;
                Assert.Equal((failure, UntisProblems.Unreachable), (connection.Failures, connection.LastError));
                Assert.Equal(scene.Time.GetUtcNow().AddMinutes(minutes), connection.NextTry);
                scene.Time.Advance(TimeSpan.FromMinutes(minutes));
            }

            await scene.Sync.RunDueAsync(default);
            var last = (await scene.Store.GetAsync(scene.Anna, default))!;
            // the next planned time: the morning, not another few minutes
            Assert.Equal(6, TimeZoneInfo.ConvertTime(last.NextTry!.Value, new SchoolOptions().Zone).Hour);
            Assert.Equal(lessons, (await scene.EventsAsync(scene.Anna)).Count);

            scene.Server.Status = 0;
            scene.Time.Advance(last.NextTry.Value - scene.Time.GetUtcNow());
            await scene.Sync.RunDueAsync(default);
            var well = (await scene.Store.GetAsync(scene.Anna, default))!;
            Assert.Equal((0, null), (well.Failures, well.LastError));
        }

        [RequiresDatabaseFact]
        public async Task A_fetch_whose_result_cannot_be_stored_does_not_ask_again_every_minute_and_the_others_get_theirs()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            await scene.Sync.ConnectAsync(scene.Ben, Scene.Account("ben"), default);
            await using (var command = scene.Database.Data.CreateCommand(
                "create function broken() returns trigger language plpgsql as $f$ begin raise exception 'broken'; end; $f$; "
                + $"create trigger broken before insert on calendar_events for each row when (new.owner_id = '{scene.Anna}') execute function broken()"))
            {
                await command.ExecuteNonQueryAsync();
            }

            // both are due: the evening before the school day, with every shift
            scene.Time.Advance(new DateTimeOffset(2027, 1, 12, 18, 41, 0, TimeSpan.Zero) - scene.Time.GetUtcNow());
            scene.Server.Calls.Clear();
            for (var minute = 0; minute < 30; minute++)
            {
                await scene.Sync.RunDueAsync(default);
                scene.Time.Advance(TimeSpan.FromMinutes(1));
            }

            Assert.Equal(4, scene.Server.Calls.Count(call => call.User == "anna"));
            Assert.Equal(4, scene.Server.Calls.Count(call => call.User == "ben"));
            Assert.Null((await scene.Store.GetAsync(scene.Ben, default))!.LastError);
            Assert.NotEmpty(await scene.EventsAsync(scene.Anna));
            Assert.Contains(scene.Log.All, line => line.Contains("ended without a result", StringComparison.Ordinal));
        }

        [RequiresDatabaseFact]
        public async Task After_the_key_was_refused_nothing_is_asked_until_the_person_connects_anew()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            scene.Server.Accounts["anna"].Error = -8504;
            scene.Time.Advance(TimeSpan.FromDays(2));
            await scene.Sync.RunDueAsync(default);
            var refused = (await scene.Store.GetAsync(scene.Anna, default))!;
            Assert.Equal((UntisProblems.KeyRefused, (DateTimeOffset?)null), (refused.LastError, refused.NextTry));
            scene.Server.Calls.Clear();

            scene.Time.Advance(TimeSpan.FromDays(30));
            await scene.Sync.RunDueAsync(default);
            Assert.Equal(UntisProblems.KeyRefused, (await scene.Sync.FetchNowAsync(scene.Anna, default)).Problem);
            Assert.Empty(scene.Server.Calls);

            scene.Server.Accounts["anna"].Error = 0;
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            Assert.Null((await scene.Store.GetAsync(scene.Anna, default))!.LastError);
        }

        [RequiresDatabaseFact]
        public async Task A_number_the_timetable_does_not_name_is_looked_up_in_the_persons_data()
        {
            await using var scene = await Scene.StartAsync();
            scene.Server.Accounts["anna"] = new FakeUntisServer.Account { Days = [Wednesday], HideNames = true };
            await scene.Sync.ConnectAsync(scene.Anna, Scene.Account("anna"), default);
            scene.Time.Advance(TimeSpan.FromMinutes(6));
            scene.Server.Calls.Clear();

            await scene.Sync.FetchNowAsync(scene.Anna, default);

            Assert.Single(scene.Server.Calls, call => call.Method == "getUserData2017");
            Assert.Equal("Mathematik", Assert.Single(await scene.EventsAsync(scene.Anna)).Summary);
        }

        [RequiresDatabaseFact]
        public async Task A_database_of_the_version_before_keeps_its_feed_and_takes_the_same_lesson_of_two_people()
        {
            await using var database = await TestDatabase.CreateAsync();
            var assembly = typeof(MigrationSet).Assembly;
            var all = MigrationSet.FromAssembly(assembly);
            var mine = all.Migrations.Single(item => item.Name == "untis").Number;
            var before = all.Migrations.Where(item => item.Number < mine).ToDictionary(item => $"{item.Number:0000}_{item.Name}.sql", StringComparer.Ordinal);
            var baseline = DatabaseUpgrade.ReadBaseline(assembly);
            await DatabaseUpgrade.RunAsync(database.Data, MigrationSet.FromNames(before.Keys.Select(file => (file, file)), file => before[file].Sql()), baseline, default);
            await using (var insert = database.Data.CreateCommand("insert into calendar_events (source, uid, starts_at, ends_at, summary) values ('timetable', 'old', '2027-01-13 07:00Z', '2027-01-13 08:00Z', 'Mathe')"))
            {
                await insert.ExecuteNonQueryAsync();
            }

            await DatabaseUpgrade.RunAsync(database.Data, all, baseline, default);

            var store = new SchoolStore(database.Data);
            var (from, to) = (new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero));
            var old = Assert.Single(await store.EventsAsync(null, from, to, default));
            Assert.Equal(("Mathe", null), (old.Summary, old.Code));
            foreach (var owner in new[] { Guid.NewGuid(), Guid.NewGuid() })
            {
                await using var insert = database.Data.CreateCommand($"insert into calendar_events (source, uid, starts_at, ends_at, summary, owner_id) values ('untis', 'untis-1', '2027-01-13 07:00Z', '2027-01-13 08:00Z', 'Mathe', '{owner}')");
                await insert.ExecuteNonQueryAsync();
            }

            Assert.Equal(3, await database.CountAsync("calendar_events"));
        }
    }
}
