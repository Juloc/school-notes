using JuNotes.Backend.Database;
using Npgsql;

namespace JuNotes.Backend.Tests
{
    public class DatabaseUpgradeTests
    {
        private static MigrationSet Set(params (string File, string Sql)[] files) => MigrationSet.FromNames(files.Select(item => (item.File, item.File)), name => files.Single(item => item.File == name).Sql);

        [RequiresDatabaseFact]
        public async Task An_empty_database_gets_the_baseline_and_all_migrations()
        {
            await using var database = await TestDatabase.CreateAsync();
            var data = database.Data;
            {
                var set = Set(("0001_extra.sql", "create table extra (id int)"));
                var latest = await DatabaseUpgrade.RunAsync(data, set, DatabaseUpgrade.ReadBaseline(typeof(MigrationSet).Assembly), CancellationToken.None);

                Assert.Equal(1, latest);
                Assert.Equal(0, await database.CountAsync("app_instance_settings"));
                Assert.Equal(0, await database.CountAsync("extra"));
                Assert.Equal(2, await database.CountAsync("schema_migrations"));
            }
        }

        [RequiresDatabaseFact]
        public async Task A_second_run_applies_only_new_migrations_and_keeps_data()
        {
            await using var database = await TestDatabase.CreateAsync();
            var data = database.Data;
            {
                var baseline = DatabaseUpgrade.ReadBaseline(typeof(MigrationSet).Assembly);
                await DatabaseUpgrade.RunAsync(data, Set(), baseline, CancellationToken.None);
                await using (var insert = data.CreateCommand("insert into app_instance_settings (key, value) values ('a', 'b')"))
                {
                    await insert.ExecuteNonQueryAsync();
                }

                await DatabaseUpgrade.RunAsync(data, Set(("0001_extra.sql", "create table extra (id int)")), baseline, CancellationToken.None);

                Assert.Equal(1, await database.CountAsync("app_instance_settings"));
                Assert.Equal(2, await database.CountAsync("schema_migrations"));
            }
        }

        [RequiresDatabaseFact]
        public async Task A_failing_migration_changes_nothing()
        {
            await using var database = await TestDatabase.CreateAsync();
            var data = database.Data;
            {
                var baseline = DatabaseUpgrade.ReadBaseline(typeof(MigrationSet).Assembly);
                await DatabaseUpgrade.RunAsync(data, Set(), baseline, CancellationToken.None);

                await Assert.ThrowsAsync<PostgresException>(() => DatabaseUpgrade.RunAsync(data, Set(("0001_ok.sql", "create table ok (id int)"), ("0002_bad.sql", "select * from missing")), baseline, CancellationToken.None));

                await Assert.ThrowsAsync<PostgresException>(() => database.CountAsync("ok"));
                Assert.Equal(1, await database.CountAsync("schema_migrations"));
            }
        }

        [RequiresDatabaseFact]
        public async Task A_database_from_a_newer_version_is_refused()
        {
            await using var database = await TestDatabase.CreateAsync();
            var data = database.Data;
            {
                var baseline = DatabaseUpgrade.ReadBaseline(typeof(MigrationSet).Assembly);
                await DatabaseUpgrade.RunAsync(data, Set(("0001_a.sql", "select 1")), baseline, CancellationToken.None);

                await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseUpgrade.RunAsync(data, Set(), baseline, CancellationToken.None));
            }
        }

        [RequiresDatabaseFact]
        public async Task Looking_at_what_is_pending_changes_nothing_and_the_rename_comes_with_the_upgrade()
        {
            await using var database = await TestDatabase.CreateAsync();
            var data = database.Data;
            var assembly = typeof(MigrationSet).Assembly;
            // A database as an older server left it: the settings table under the name the base also uses.
            await DatabaseUpgrade.RunAsync(data, Set(), DatabaseUpgrade.ReadBaseline(assembly), CancellationToken.None);
            await using (var back = data.CreateCommand("alter table app_instance_settings rename to instance_settings"))
            {
                await back.ExecuteNonQueryAsync();
            }

            // The check that runs before the backup is read only.
            _ = await DatabaseUpgrade.PendingAsync(data, Set(("0001_extra.sql", "create table extra (id int)")), CancellationToken.None);
            await using (var still = data.CreateCommand("select to_regclass('instance_settings') is not null and to_regclass('app_instance_settings') is null"))
            {
                Assert.True((bool)(await still.ExecuteScalarAsync())!);
            }

            // The rename is its own step, taken after the backup.
            await DatabaseUpgrade.RenameLegacyTableAsync(data, CancellationToken.None);
            await using (var renamed = data.CreateCommand("select to_regclass('instance_settings') is null and to_regclass('app_instance_settings') is not null"))
            {
                Assert.True((bool)(await renamed.ExecuteScalarAsync())!);
            }
        }

        // Migration 0018 (the AI on the base): what the app kept moves to the base's keys, then ai_usage, ai_usage_person and ai_settings are dropped (the owner's answer). The base's tables are made as small stand-ins here.
        [RequiresDatabaseFact]
        public async Task Migration_0018_moves_the_ai_values_to_the_keys_of_the_base_and_then_drops_the_old_tables()
        {
            await using var database = await TestDatabase.CreateCurrentAsync();
            var data = database.Data;
            var on = Guid.NewGuid();
            var off = Guid.NewGuid();
            async Task Run(string sql)
            {
                await using var command = data.CreateCommand(sql);
                await command.ExecuteNonQueryAsync();
            }

            await Run("create table users (id uuid primary key)");
            await Run("create table user_settings (user_id uuid not null, key text not null, value jsonb not null, primary key (user_id, key))");
            await Run("create table instance_settings (key text primary key, value jsonb not null)");
            await Run($"insert into users values ('{on}'), ('{off}')");
            await Run($"insert into user_settings values ('{off}', 'notes.ai_enabled', 'false'), ('{on}', 'notes.ai_enabled', 'true')");
            await Run("insert into ai_settings (key, value) values ('person_limit', '500'), ('daily_limit', '0'), ('model', 'openai/gpt-x'), ('effort', 'high')");
            await Run("insert into instance_settings values ('ai.model', '\"keep/me\"')");

            var migration = MigrationSet.FromAssembly(typeof(MigrationSet).Assembly).Migrations.Single(item => item.Number == 18);
            await Run(migration.Sql());

            async Task<string?> User(Guid person, string key)
            {
                await using var command = data.CreateCommand($"select value::text from user_settings where user_id = '{person}' and key = '{key}'");
                return (string?)await command.ExecuteScalarAsync();
            }

            async Task<string?> Instance(string key)
            {
                await using var command = data.CreateCommand($"select value::text from instance_settings where key = '{key}'");
                return (string?)await command.ExecuteScalarAsync();
            }

            Assert.Equal("true", await User(on, "ai.enabled"));
            Assert.Equal("false", await User(off, "ai.enabled"));
            Assert.Null(await User(on, "notes.ai_enabled"));
            Assert.Null(await User(off, "notes.ai_enabled"));
            Assert.Equal("100", await User(on, "ai.daily_calls"));
            Assert.Equal("100", await User(off, "ai.daily_calls"));
            Assert.Equal("1", await Instance("ai.daily_calls_cap"));
            Assert.Equal("\"keep/me\"", await Instance("ai.model"));
            Assert.Equal("\"high\"", await Instance("ai.effort"));
            await using var gone = data.CreateCommand("select to_regclass('ai_usage') is null and to_regclass('ai_usage_person') is null and to_regclass('ai_settings') is null");
            Assert.True((bool)(await gone.ExecuteScalarAsync())!);
        }
    }
}
