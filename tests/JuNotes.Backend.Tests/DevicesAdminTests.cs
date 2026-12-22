using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The devices of everybody as the administrator deals with them, and the switch of the shared token (milestone 3, slice 3d). Ada is the administrator, Bea and Cleo are members.
    // There is no page for any of this yet (the old JSON routes are gone): the tests use the stores and the door of the app, which are what such a page will call.
    public class DevicesAdminTests
    {
        private static Uri Url(string path) => new(path, UriKind.Relative);

        private sealed class Scene : IAsyncDisposable
        {
            private readonly FakeCodex _fake;

            private Scene(AdminHost host, TestDatabase database, FakeCodex fake, Guid ada, Guid bea, Guid cleo)
            {
                Host = host;
                Database = database;
                _fake = fake;
                Ada = ada;
                Bea = bea;
                Cleo = cleo;
            }

            public AdminHost Host { get; }

            public TestDatabase Database { get; }

            public Guid Ada { get; }

            public Guid Bea { get; }

            public Guid Cleo { get; }

            public DeviceStore Devices => Host.Services.GetRequiredService<DeviceStore>();

            public SharedToken Shared => Host.Services.GetRequiredService<SharedToken>();

            public static async Task<Scene> StartAsync()
            {
                var database = await TestDatabase.CreateAsync();
                var fake = new FakeCodex("exit 0");
                var host = new AdminHost(database, fake.Executable);
                var (ada, _) = await host.SignedInPersonAsync();
                var (bea, _) = await host.SignedInPersonAsync("member");
                var (cleo, _) = await host.SignedInPersonAsync("member");
                return new Scene(host, database, fake, ada, bea, cleo);
            }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                _fake.Dispose();
                await Database.DisposeAsync();
            }

            // A device of a person, made as the pairing makes it (the pairing itself is tested with DeviceTests).
            public async Task<string> DeviceAsync(Guid person, string name)
            {
                var store = Host.Services.GetRequiredService<DeviceStore>();
                var (code, _) = await store.NewCodeAsync(person, default);
                return (await store.RedeemAsync(code, name, "198.51.100.1", default))!.Token;
            }

            public async Task<HttpStatusCode> PullAsync(string token, string? remote = null)
            {
                var request = new HttpRequestMessage(HttpMethod.Get, Url("/api/v1/sync/pull"));
                request.Headers.Authorization = new("Bearer", token);
                if (remote is not null)
                {
                    request.Headers.Add("X-Test-Remote", remote);
                }

                return (await Host.Browser().SendAsync(request)).StatusCode;
            }

            public async Task<HttpStatusCode> StatusAsync(string token, HttpMethod method, string path)
            {
                var request = new HttpRequestMessage(method, Url(path)) { Content = method == HttpMethod.Post ? new StringContent("{}", Encoding.UTF8, "application/json") : null };
                request.Headers.Authorization = new("Bearer", token);
                return (await Host.Browser().SendAsync(request)).StatusCode;
            }

            public async Task<long> CountAsync(string table, string where = "true")
            {
                await using var command = Database.Data.CreateCommand($"select count(*) from {table} where {where}");
                return (long)(await command.ExecuteScalarAsync())!;
            }

            public async Task<int> RecentAddressesAsync() => (await Shared.StateAsync(default)).RecentAddresses;
        }

        // ---------- the devices of the people ----------

        [RequiresDatabaseFact]
        public async Task The_administrator_sees_how_many_devices_each_person_has_and_nothing_about_them()
        {
            await using var scene = await Scene.StartAsync();
            var bea1 = await scene.DeviceAsync(scene.Bea, "iPad von Bea");
            await scene.DeviceAsync(scene.Bea, "iPhone von Bea");
            await scene.DeviceAsync(scene.Cleo, "iPad von Cleo");

            var people = await scene.Devices.CountsAsync(default);

            var counts = people.ToDictionary(person => person.Id, person => person.Devices);
            Assert.Equal(0, counts[scene.Ada]);
            Assert.Equal(2, counts[scene.Bea]);
            Assert.Equal(1, counts[scene.Cleo]);
            Assert.Equal(["Id", "Name", "State", "Devices"], typeof(PersonDevices).GetProperties().Select(property => property.Name).ToArray());
            var all = JsonSerializer.Serialize(people);
            Assert.DoesNotContain("iPad", all, StringComparison.Ordinal);
            Assert.DoesNotContain("nt1_", all, StringComparison.Ordinal);
            Assert.DoesNotContain(bea1, all, StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task Revoking_all_devices_of_a_person_works_at_once_and_touches_nobody_else()
        {
            await using var scene = await Scene.StartAsync();
            var bea1 = await scene.DeviceAsync(scene.Bea, "iPad von Bea");
            var bea2 = await scene.DeviceAsync(scene.Bea, "iPhone von Bea");
            var cleo = await scene.DeviceAsync(scene.Cleo, "iPad von Cleo");
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(bea1));

            // A person who is not there is nobody's devices.
            Assert.Null(await scene.Devices.RevokeAllAsync(Guid.NewGuid(), default));
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(cleo));

            var answer = await scene.Devices.RevokeAllAsync(scene.Bea, default);

            Assert.Equal(2, answer!.Value.Revoked);
            Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(bea1));
            Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(bea2));
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(cleo));
            Assert.Equal(0, (await scene.Devices.CountsAsync(default)).Single(person => person.Id == scene.Bea).Devices);
        }

        // ---------- the shared token ----------

        [RequiresDatabaseFact]
        public async Task The_addresses_that_use_the_shared_token_are_counted_for_thirty_days_and_a_row_is_written_once_a_minute()
        {
            await using var scene = await Scene.StartAsync();
            Assert.Equal(0, await scene.RecentAddressesAsync());

            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token, "203.0.113.1"));
            var first = await scene.RecentAddressesAsync();
            await scene.PullAsync(AdminHost.Token, "203.0.113.1");
            await scene.PullAsync(AdminHost.Token, "203.0.113.2");
            var state = await scene.RecentAddressesAsync();

            Assert.True(scene.Host.Services.GetRequiredService<SyncAccess>().IsConfigured);
            Assert.False(await scene.Shared.IsOffAsync(default));
            Assert.Equal(1, first);
            Assert.Equal(2, state);
            Assert.Equal(2, await scene.CountAsync("shared_token_seen"));
            // Nothing but the address and two times is kept.
            Assert.Equal(3, await scene.CountAsync("information_schema.columns", "table_name = 'shared_token_seen'"));

            // Devices with their own token and wrong tokens are not written down.
            await scene.PullAsync(await scene.DeviceAsync(scene.Bea, "iPad"), "203.0.113.3");
            await scene.PullAsync("a-wrong-token-that-is-long-enough-to-be-wrong", "203.0.113.4");
            Assert.Equal(2, await scene.CountAsync("shared_token_seen"));

            // An address not seen for 31 days is not counted, and goes when the next row is written.
            await using (var old = scene.Database.Data.CreateCommand("update shared_token_seen set last_seen = now() - interval '31 days' where address = '203.0.113.2'"))
            {
                await old.ExecuteNonQueryAsync();
            }

            Assert.Equal(1, await scene.RecentAddressesAsync());
            await scene.PullAsync(AdminHost.Token, "203.0.113.5");
            Assert.Equal(2, await scene.CountAsync("shared_token_seen"));
        }

        [RequiresDatabaseFact]
        public async Task With_the_shared_token_switched_off_the_right_token_is_refused_but_devices_go_on()
        {
            await using var scene = await Scene.StartAsync();
            var device = await scene.DeviceAsync(scene.Bea, "iPad von Bea");
            await scene.DeviceAsync(scene.Ada, "iPad von Ada");
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token, "203.0.113.1"));

            await scene.Shared.SetOffAsync(true, default);

            Assert.True(await scene.Shared.IsOffAsync(default));
            Assert.Equal(1, await scene.CountAsync("app_instance_settings", "key = 'shared_token_off'"));

            // The right token is refused on every path of the door (status stays open), a wrong one is refused as before, and the device goes on.
            Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(AdminHost.Token, "203.0.113.1"));
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Host.Browser().SendAsync(WithToken(HttpMethod.Post, "/api/v1/sync/push"))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Host.Browser().SendAsync(WithToken(HttpMethod.Get, "/api/v1/sync/info"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.Host.Browser().GetAsync(Url("/api/v1/status"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(device));
        }

        [RequiresDatabaseFact]
        public async Task Only_devices_of_the_person_behind_the_shared_token_seen_in_the_last_thirty_days_count_as_hers()
        {
            await using var scene = await Scene.StartAsync();
            var owners = scene.Host.Services.GetRequiredService<OwnerDirectory>();
            async Task<int> SeenAsync() => await scene.Devices.SeenRecentlyAsync(await owners.PinnedAsync(default), default);
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token, "203.0.113.1"));
            Assert.Equal(scene.Ada, await owners.PinnedAsync(default));
            Assert.Equal(0, await SeenAsync());

            // The shared token stands for Ada (the pull above pinned her): a device of somebody else says nothing about Ada's iPad and does not count.
            await scene.DeviceAsync(scene.Bea, "iPad von Bea");
            Assert.Equal(0, await SeenAsync());

            // A device of Ada that was not seen for 31 days does not count, and neither does a removed one.
            var token = await scene.DeviceAsync(scene.Ada, "iPad von Ada");
            await using (var old = scene.Database.Data.CreateCommand($"update device_tokens set last_seen = now() - interval '31 days' where person_id = '{scene.Ada}'"))
            {
                await old.ExecuteNonQueryAsync();
            }

            Assert.Equal(0, await SeenAsync());
            await using (var seen = scene.Database.Data.CreateCommand($"update device_tokens set last_seen = now() - interval '29 days' where person_id = '{scene.Ada}'"))
            {
                await seen.ExecuteNonQueryAsync();
            }

            Assert.Equal(1, await SeenAsync());
            await scene.Devices.RevokeAllAsync(scene.Ada, default);
            Assert.Equal(0, await SeenAsync());
            Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(token));

            // A device of Ada seen within 30 days counts again.
            await scene.DeviceAsync(scene.Ada, "iPhone von Ada");
            Assert.Equal(1, await SeenAsync());
        }

        [RequiresDatabaseFact]
        public async Task A_right_token_that_is_switched_off_is_not_counted_as_a_wrong_one_and_shows_up_once_in_the_log()
        {
            await using var scene = await Scene.StartAsync();
            await scene.DeviceAsync(scene.Bea, "iPad von Bea");
            await scene.Shared.SetOffAsync(true, default);
            var brake = scene.Host.Services.GetRequiredService<TokenBrake>();

            for (var i = 0; i < TokenBrake.FailuresPerMinute + 5; i++)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(AdminHost.Token, "203.0.113.9"));
            }

            // It is not an attack: the address is not locked and the log does not say "wrong tokens".
            Assert.False(brake.IsLocked("203.0.113.9"));
            var log = await WaitForAsync(scene, entry => entry.Event == "api.token_switched_off");
            Assert.Single(log, entry => entry.Event == "api.token_switched_off");
            Assert.DoesNotContain(log, entry => entry.Event == "api.token_refused");
            Assert.Equal("203.0.113.9", log.First(entry => entry.Event == "api.token_switched_off").Ip);
            Assert.DoesNotContain(log, entry => (entry.Detail ?? string.Empty).Contains(AdminHost.Token, StringComparison.Ordinal));
            // A wrong token still counts, as ever.
            for (var i = 0; i < TokenBrake.FailuresPerMinute + 2; i++)
            {
                await scene.PullAsync("a-wrong-token-that-is-long-enough-to-be-wrong", "203.0.113.10");
            }

            Assert.True(brake.IsLocked("203.0.113.10"));
        }

        [RequiresDatabaseFact]
        public async Task A_locked_address_is_refused_even_with_the_right_token_and_another_address_is_not()
        {
            await using var scene = await Scene.StartAsync();
            var ada = await scene.DeviceAsync(scene.Ada, "iPad von Ada");
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token, "203.0.113.20"));

            for (var i = 0; i < TokenBrake.FailuresPerMinute + 2; i++)
            {
                await scene.PullAsync("a-wrong-token-that-is-long-enough-to-be-wrong", "203.0.113.20");
            }

            Assert.True(scene.Host.Services.GetRequiredService<TokenBrake>().IsLocked("203.0.113.20"));
            Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(AdminHost.Token, "203.0.113.20"));
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token, "203.0.113.21"));
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(ada, "203.0.113.20"));
        }

        [RequiresDatabaseFact]
        public async Task Switching_it_on_again_lets_the_token_in_again()
        {
            await using var scene = await Scene.StartAsync();
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token));
            await scene.Shared.SetOffAsync(true, default);
            Assert.Equal(HttpStatusCode.Unauthorized, await scene.PullAsync(AdminHost.Token));

            await scene.Shared.SetOffAsync(false, default);

            Assert.False(await scene.Shared.IsOffAsync(default));
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token));
            Assert.Equal(0, await scene.CountAsync("app_instance_settings", "key = 'shared_token_off'"));
        }

        // ---------- what the server holds once for everybody ----------

        [RequiresDatabaseFact]
        public async Task The_AI_the_school_news_and_the_archive_are_not_for_the_device_of_an_ordinary_member_but_for_the_shared_token_the_pinned_person_and_administrators()
        {
            await using var scene = await Scene.StartAsync();
            var (second, _) = await scene.Host.SignedInPersonAsync();
            var pinned = await scene.DeviceAsync(scene.Ada, "iPad von Ada");
            var member = await scene.DeviceAsync(scene.Bea, "iPad von Bea");
            var otherAdmin = await scene.DeviceAsync(second, "iPad des zweiten Administrators");
            // The shared token is written down for the first administrator by its first use.
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(AdminHost.Token));
            var paths = new[]
            {
                (HttpMethod.Get, "/api/v1/ai/profiles"), (HttpMethod.Post, "/api/v1/ai/quiz"), (HttpMethod.Post, "/api/v1/ai/anything"), (HttpMethod.Get, "/api/v1/school/status"),
                (HttpMethod.Get, "/api/v1/school/news"), (HttpMethod.Get, "/api/v1/export/status"), (HttpMethod.Post, "/api/v1/export/paperless?title=x"),
            };

            foreach (var (method, path) in paths)
            {
                Assert.True(await scene.StatusAsync(member, method, path) == HttpStatusCode.Forbidden, $"member {method} {path}");
                foreach (var (who, token) in new[] { ("pinned person", pinned), ("shared token", AdminHost.Token), ("second administrator", otherAdmin) })
                {
                    var status = await scene.StatusAsync(token, method, path);
                    Assert.True(status != HttpStatusCode.Forbidden && status != HttpStatusCode.Unauthorized, $"{who} {method} {path}: {(int)status}");
                }
            }

            // The calendar is each person's own (the timetable of their connection), so a member's device reads it too; it holds nothing of anybody else.
            Assert.Equal(HttpStatusCode.OK, await scene.StatusAsync(member, HttpMethod.Get, "/api/v1/school/calendar"));

            // What the app needs to sync is the member's as before.
            Assert.Equal(HttpStatusCode.OK, await scene.PullAsync(member));
            Assert.Equal(HttpStatusCode.OK, await scene.StatusAsync(member, HttpMethod.Get, "/api/v1/sync/info"));
        }

        private static HttpRequestMessage WithToken(HttpMethod method, string path)
        {
            var request = new HttpRequestMessage(method, Url(path));
            request.Headers.Authorization = new("Bearer", AdminHost.Token);
            return request;
        }

        // The log lines are written without waiting; look for one for a moment.
        private static async Task<IReadOnlyList<AuditEntry>> WaitForAsync(Scene scene, Func<AuditEntry, bool> wanted)
        {
            var audit = scene.Host.Services.GetRequiredService<AuditStore>();
            IReadOnlyList<AuditEntry> log = [];
            for (var i = 0; i < 40 && !log.Any(wanted); i++)
            {
                log = await audit.ListAsync(100);
                await Task.Delay(50);
            }

            return log;
        }
    }
}
