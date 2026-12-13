using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Resetting a notebook to an earlier state (PLAN-1.0 A6). Ada owns the notebook; Bea is another person with a device of her own.
    public sealed class NotebookHistoryTests
    {
        private static readonly Guid Notebook = Guid.Parse("00000000-0000-0000-0000-00000000a001");
        private static readonly Guid Page = Guid.Parse("00000000-0000-0000-0000-00000000a002");
        private static readonly Guid Stroke1 = Guid.Parse("00000000-0000-0000-0000-00000000a011");
        private static readonly Guid Stroke2 = Guid.Parse("00000000-0000-0000-0000-00000000a012");
        private static readonly Guid Stroke3 = Guid.Parse("00000000-0000-0000-0000-00000000a013");
        private static readonly Guid Stroke4 = Guid.Parse("00000000-0000-0000-0000-00000000a014");
        private static readonly Guid Stroke5 = Guid.Parse("00000000-0000-0000-0000-00000000a015");
        private static readonly Guid Other = Guid.Parse("00000000-0000-0000-0000-00000000a101");
        private static readonly Guid PageIn = Guid.Parse("00000000-0000-0000-0000-00000000a102");
        private static readonly Guid PageOut = Guid.Parse("00000000-0000-0000-0000-00000000a103");

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex fake) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public TestDatabase Database { get; } = database;

            public HttpClient AdaWeb { get; set; } = null!;

            public HttpClient BeaWeb { get; set; } = null!;

            public string AdaDevice { get; set; } = null!;

            public string BeaDevice { get; set; } = null!;

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                fake.Dispose();
                await Database.DisposeAsync();
            }

            public async Task<HttpResponseMessage> V1Async(string token, HttpMethod method, string path, string? json = null)
            {
                var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new("Bearer", token);
                return await Host.Browser().SendAsync(request);
            }

            public async Task PushAsync(string token, params string[] changes)
            {
                var response = await V1Async(token, HttpMethod.Post, "/api/v1/sync/push", $$"""{"changes":[{{string.Join(",", changes)}}]}""");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            public async Task<long> CountAsync(string sql)
            {
                await using var command = Database.Data.CreateCommand(sql);
                return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
            }

            public async Task ExecAsync(string sql)
            {
                await using var command = Database.Data.CreateCommand(sql);
                await command.ExecuteNonQueryAsync();
            }

            // Moves everything written so far two hours back, as if it had been written then.
            public async Task AgeAsync()
            {
                await ExecAsync("update entities set changed_at = changed_at - interval '2 hours' where changed_at is not null");
                await ExecAsync("update entity_history set valid_from = valid_from - interval '2 hours', valid_to = valid_to - interval '2 hours'");
                await ExecAsync("update notebook_resets set at = at - interval '2 hours'");
            }

            public async Task<HashSet<Guid>> LiveStrokesAsync() =>
                (await ListAsync("select id from entities where kind = 'stroke' and not deleted")).ToHashSet();

            public async Task<List<Guid>> ListAsync(string sql)
            {
                var list = new List<Guid>();
                await using var command = Database.Data.CreateCommand(sql);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    list.Add(reader.GetGuid(0));
                }

                return list;
            }
        }

        private static string Row(string kind, Guid id, Guid? parent, string payload = """{"x":1}""", bool deleted = false) =>
            $$"""{"kind":"{{kind}}","id":"{{id}}","parentId":{{(parent is { } p ? $"\"{p}\"" : "null")}},"payload":{{(deleted ? "null" : payload)}},"deleted":{{(deleted ? "true" : "false")}}}""";

        private static HttpRequestMessage Web(HttpMethod method, string path, string? json = null)
        {
            var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Base", "1");
            request.Headers.Add("Origin", "http://localhost");
            return request;
        }

        private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }

        private static async Task<Scene> StartAsync()
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var scene = new Scene(new AdminHost(database, fake.Executable), database, fake);
            var (ada, adaWeb) = await scene.Host.SignedInPersonAsync();
            var (bea, beaWeb) = await scene.Host.SignedInPersonAsync("member");
            scene.AdaWeb = adaWeb;
            scene.BeaWeb = beaWeb;
            var devices = scene.Host.Services.GetRequiredService<DeviceStore>();
            scene.AdaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(ada, default)).Code, "iPad", "198.51.100.1", default))!.Token;
            scene.BeaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(bea, default)).Code, "iPad", "198.51.100.2", default))!.Token;
            return scene;
        }

        // Two hours ago: the notebook "Mathe" with a page and strokes 1 and 2. Now: stroke 1 deleted, stroke 3 written, the title changed.
        private static async Task WriteTwoStatesAsync(Scene scene)
        {
            await scene.PushAsync(scene.AdaDevice, Row("notebook", Notebook, null, """{"title":"Mathe"}"""), Row("page", Page, Notebook, """{"sort":"a"}"""), Row("stroke", Stroke1, Page), Row("stroke", Stroke2, Page));
            await scene.AgeAsync();
            await scene.PushAsync(scene.AdaDevice, Row("stroke", Stroke1, Page, deleted: true), Row("stroke", Stroke3, Page), Row("notebook", Notebook, null, """{"title":"Mathe neu"}"""));
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_goes_back_to_how_it_stood_and_the_reset_reaches_the_device_and_can_itself_be_reset()
        {
            await using var scene = await StartAsync();
            await WriteTwoStatesAsync(scene);

            var history = await ReadAsync(await scene.V1Async(scene.AdaDevice, HttpMethod.Get, $"/api/v1/notebooks/{Notebook}/history"));
            var moments = history.GetProperty("moments").EnumerateArray().ToList();
            Assert.Single(moments);
            var then = moments[0].GetProperty("at").GetDateTimeOffset();
            Assert.InRange(DateTimeOffset.UtcNow - then, TimeSpan.FromMinutes(110), TimeSpan.FromMinutes(130));

            // What the device has seen so far, to show that the reset comes to it as new changes.
            var cursor = (await ReadAsync(await scene.V1Async(scene.AdaDevice, HttpMethod.Get, "/api/v1/sync/pull"))).GetProperty("cursor").GetInt64();

            var reset = await scene.V1Async(scene.AdaDevice, HttpMethod.Post, $"/api/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{then:O}}"}""");
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            var result = await ReadAsync(reset);
            Assert.Equal(2, result.GetProperty("restored").GetInt32());   // the title, and stroke 1 as a new stroke
            Assert.Equal(1, result.GetProperty("removed").GetInt32());    // stroke 3

            var live = await scene.LiveStrokesAsync();
            Assert.Equal(2, live.Count);
            Assert.Contains(Stroke2, live);
            Assert.DoesNotContain(Stroke3, live);
            Assert.DoesNotContain(Stroke1, live);                          // a stroke is only added or deleted: stroke 1 came back under a new id with its old payload
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where kind = 'stroke' and not deleted and parent_id = '{Page}' and id <> '{Stroke2}' and payload = '{{\"x\":1}}'::jsonb"));
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where kind = 'notebook' and payload->>'title' = 'Mathe'"));

            var pulled = await ReadAsync(await scene.V1Async(scene.AdaDevice, HttpMethod.Get, $"/api/v1/sync/pull?since={cursor}"));
            var changes = pulled.GetProperty("changes").EnumerateArray().ToList();
            Assert.Equal(3, changes.Count);
            Assert.Equal("notebook", changes[0].GetProperty("kind").GetString());   // parents before children

            // The reset is a change like any other: going back to just before it undoes it.
            await scene.AgeAsync();
            var again = (await ReadAsync(await scene.V1Async(scene.AdaDevice, HttpMethod.Get, $"/api/v1/notebooks/{Notebook}/history"))).GetProperty("moments").EnumerateArray().ToList();
            // Newest first: the reset itself is the state now and not offered; then the writing just before it (seconds before the reset, now two hours ago), then the first state.
            Assert.Equal(2, again.Count);
            var beforeReset = again[0].GetProperty("at").GetDateTimeOffset();
            Assert.InRange(DateTimeOffset.UtcNow - beforeReset, TimeSpan.FromMinutes(110), TimeSpan.FromMinutes(130));
            Assert.Equal(HttpStatusCode.OK, (await scene.V1Async(scene.AdaDevice, HttpMethod.Post, $"/api/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{beforeReset:O}}"}""")).StatusCode);
            Assert.Equal(new HashSet<Guid> { Stroke2, Stroke3 }.Count, (await scene.LiveStrokesAsync()).Count);
            Assert.Contains(Stroke2, await scene.LiveStrokesAsync());
            Assert.Equal(1, await scene.CountAsync("select count(*) from entities where kind = 'notebook' and payload->>'title' = 'Mathe neu'"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task A_quiet_notebook_with_one_erase_today_offers_the_state_before_it()
        {
            await using var scene = await StartAsync();
            await scene.PushAsync(scene.AdaDevice, Row("notebook", Notebook, null, """{"title":"Mathe"}"""), Row("page", Page, Notebook, """{"sort":"a"}"""), Row("stroke", Stroke1, Page), Row("stroke", Stroke2, Page));
            await scene.ExecAsync("update entities set changed_at = now() - interval '40 days'");    // written long before the thirty days
            await scene.PushAsync(scene.AdaDevice, Row("stroke", Stroke1, Page, deleted: true));     // the one stretch inside them: an erase by mistake

            var moments = (await ReadAsync(await scene.AdaWeb.SendAsync(Web(HttpMethod.Get, $"/api/web/v1/notebooks/{Notebook}/history")))).GetProperty("moments").EnumerateArray().ToList();
            var before = Assert.Single(moments);
            Assert.Equal(0, before.GetProperty("changes").GetInt32());
            Assert.InRange(DateTimeOffset.UtcNow - before.GetProperty("at").GetDateTimeOffset(), TimeSpan.Zero, TimeSpan.FromMinutes(1));

            var reset = await scene.AdaWeb.SendAsync(Web(HttpMethod.Post, $"/api/web/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{before.GetProperty("at").GetString()}}"}"""));
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            Assert.Equal(1, (await ReadAsync(reset)).GetProperty("restored").GetInt32());
            var live = await scene.LiveStrokesAsync();
            Assert.Equal(2, live.Count);
            Assert.Contains(Stroke2, live);
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task A_reset_touches_only_what_belongs_to_the_notebook_now_and_pages_that_moved_in_or_out_stay_as_they_are()
        {
            await using var scene = await StartAsync();

            // Two hours ago: notebook A ("Mathe") with Page (stroke 3 comes later) and PageOut (stroke 2); notebook B with PageIn (stroke 1).
            await scene.PushAsync(scene.AdaDevice, Row("notebook", Notebook, null, """{"title":"Mathe"}"""), Row("notebook", Other, null, """{"title":"Bio"}"""),
                Row("page", Page, Notebook, """{"sort":"a"}"""), Row("page", PageOut, Notebook, """{"sort":"b"}"""), Row("page", PageIn, Other, """{"sort":"c"}"""),
                Row("stroke", Stroke1, PageIn), Row("stroke", Stroke2, PageOut));
            await scene.AgeAsync();

            // Since: PageIn moved into A and got stroke 4, stroke 1 erased; PageOut moved to B and got stroke 5, stroke 2 erased; stroke 3 written on Page.
            await scene.PushAsync(scene.AdaDevice, Row("page", PageIn, Notebook, """{"sort":"c"}"""), Row("page", PageOut, Other, """{"sort":"b"}"""),
                Row("stroke", Stroke4, PageIn), Row("stroke", Stroke1, PageIn, deleted: true), Row("stroke", Stroke5, PageOut), Row("stroke", Stroke2, PageOut, deleted: true),
                Row("stroke", Stroke3, Page));

            var then = (await ReadAsync(await scene.AdaWeb.SendAsync(Web(HttpMethod.Get, $"/api/web/v1/notebooks/{Notebook}/history")))).GetProperty("moments").EnumerateArray().First();
            var reset = await scene.AdaWeb.SendAsync(Web(HttpMethod.Post, $"/api/web/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{then.GetProperty("at").GetString()}}"}"""));
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            var result = await ReadAsync(reset);
            Assert.Equal(0, result.GetProperty("restored").GetInt32());
            Assert.Equal(1, result.GetProperty("removed").GetInt32());     // stroke 3, nothing else

            // The page that came in stays in A with all its writing; the page that went out stays in B with all its writing; nothing came back on either.
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where kind = 'page' and id = '{PageIn}' and parent_id = '{Notebook}' and not deleted"));
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where kind = 'page' and id = '{PageOut}' and parent_id = '{Other}' and not deleted"));
            Assert.Equal(new HashSet<Guid> { Stroke4, Stroke5 }, await scene.LiveStrokesAsync());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Another_person_neither_sees_the_history_nor_resets_the_notebook_on_any_door()
        {
            await using var scene = await StartAsync();
            await WriteTwoStatesAsync(scene);
            var then = DateTimeOffset.UtcNow.AddHours(-2).AddMinutes(1);
            var before = await scene.CountAsync("select count(*) from entity_history");

            Assert.Equal(HttpStatusCode.NotFound, (await scene.V1Async(scene.BeaDevice, HttpMethod.Get, $"/api/v1/notebooks/{Notebook}/history")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.V1Async(scene.BeaDevice, HttpMethod.Post, $"/api/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{then:O}}"}""")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.BeaWeb.SendAsync(Web(HttpMethod.Get, $"/api/web/v1/notebooks/{Notebook}/history"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.BeaWeb.SendAsync(Web(HttpMethod.Post, $"/api/web/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{then:O}}"}"""))).StatusCode);

            // Nothing changed, and Bea's pull has nothing of it.
            Assert.Equal(before, await scene.CountAsync("select count(*) from entity_history"));
            Assert.Equal(new HashSet<Guid> { Stroke2, Stroke3 }, await scene.LiveStrokesAsync());
            Assert.Empty((await ReadAsync(await scene.V1Async(scene.BeaDevice, HttpMethod.Get, "/api/v1/sync/pull"))).GetProperty("changes").EnumerateArray());

            // Ada can, in the web as well.
            var web = await scene.AdaWeb.SendAsync(Web(HttpMethod.Post, $"/api/web/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{then:O}}"}"""));
            Assert.Equal(HttpStatusCode.OK, web.StatusCode);
            Assert.Equal(1, await scene.CountAsync("select count(*) from account_audit where event = 'notebook.reset'"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Only_the_last_thirty_days_and_not_before_the_notebook_existed()
        {
            await using var scene = await StartAsync();
            await WriteTwoStatesAsync(scene);

            foreach (var at in new[] { DateTimeOffset.UtcNow.AddDays(-31), DateTimeOffset.UtcNow.AddHours(-3), DateTimeOffset.UtcNow.AddHours(1) })
            {
                var refused = await scene.AdaWeb.SendAsync(Web(HttpMethod.Post, $"/api/web/v1/notebooks/{Notebook}/reset", $$"""{"at":"{{at:O}}"}"""));
                Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
                Assert.Equal("reset.out_of_range", (await ReadAsync(refused)).GetProperty("error").GetString());
            }

            Assert.Equal(new HashSet<Guid> { Stroke2, Stroke3 }, await scene.LiveStrokesAsync());
        }

        [RequiresDatabaseFact]
        public async Task Only_a_change_of_content_is_kept_and_old_versions_go_after_thirty_days()
        {
            await using var scene = await StartAsync();
            await scene.PushAsync(scene.AdaDevice, Row("notebook", Notebook, null, """{"title":"Mathe"}"""));
            await scene.PushAsync(scene.AdaDevice, Row("notebook", Notebook, null, """{"title":"Mathe"}"""));    // the same again: no new version
            Assert.Equal(0, await scene.CountAsync("select count(*) from entity_history"));

            await scene.PushAsync(scene.AdaDevice, Row("notebook", Notebook, null, """{"title":"Bio"}"""));
            Assert.Equal(1, await scene.CountAsync("select count(*) from entity_history"));

            await scene.ExecAsync("update entity_history set valid_to = now() - interval '31 days'");
            Assert.Equal(1, await scene.Host.Services.GetRequiredService<JuNotes.Backend.Library.NotebookHistory>().PruneAsync(default));
            Assert.Equal(0, await scene.CountAsync("select count(*) from entity_history"));
        }
    }
}
