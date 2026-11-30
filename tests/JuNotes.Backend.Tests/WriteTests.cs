using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Writing in the browser (PLAN-1.0 G2): strokes of her own pages through the sync, nothing on the pages of somebody else unless it was shared with her for writing (H2).
    public sealed class WriteTests
    {
        private static readonly Guid Notebook = Guid.Parse("80000000-0000-0000-0000-000000000001");
        private static readonly Guid Page = Guid.Parse("80000000-0000-0000-0000-000000000002");
        private static readonly Guid BeaBook = Guid.Parse("80000000-0000-0000-0000-000000000003");
        private static readonly Guid BeaPage = Guid.Parse("80000000-0000-0000-0000-000000000004");
        private static readonly Guid FirstStroke = Guid.Parse("80000000-0000-0000-0000-000000000005");

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private static HttpRequestMessage Post(string path, string json)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Base", "1");
            request.Headers.Add("Origin", "http://localhost");
            return request;
        }

        private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex fake) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public TestDatabase Database { get; } = database;

            public HttpClient Ada { get; set; } = null!;

            public HttpClient Bea { get; set; } = null!;

            public string AdaDevice { get; set; } = null!;

            public Guid BeaId { get; set; }

            public string BeaDevice { get; set; } = null!;

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                fake.Dispose();
                await Database.DisposeAsync();
            }

            public async Task<long> CountAsync(string sql)
            {
                await using var command = Database.Data.CreateCommand(sql);
                return (long)(await command.ExecuteScalarAsync())!;
            }

            public async Task<JsonElement> PullAsync(string token)
            {
                var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/sync/pull", UriKind.Relative));
                request.Headers.Authorization = new("Bearer", token);
                return await ReadAsync(await Host.Browser().SendAsync(request));
            }
        }

        private static async Task<Scene> StartAsync()
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var host = new AdminHost(database, fake.Executable);
            var scene = new Scene(host, database, fake);
            var (ada, adaClient) = await host.SignedInPersonAsync();
            var (bea, beaClient) = await host.SignedInPersonAsync("member");
            scene.Ada = adaClient;
            scene.Bea = beaClient;
            scene.BeaId = bea;
            var sync = host.Services.GetRequiredService<SyncService>();
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", Notebook, null, """{"title":"Brüche","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z"}"""),
                Row("page", Page, Notebook, """{"sort":"a"}"""),
                Row("stroke", FirstStroke, Page, """{"tool":"pen","color":"#112233","width":2,"points":[{"x":1,"y":2,"pressure":1,"altitude":1.5,"azimuth":0,"roll":0,"time":0},{"x":3,"y":4,"pressure":1,"altitude":1.5,"azimuth":0,"roll":0,"time":0.01}]}"""),
            ]), new SyncOwner(ada, "ada", "test"), null, default);
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", BeaBook, null, """{"title":"Bea","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z"}"""),
                Row("page", BeaPage, BeaBook, """{"sort":"a"}"""),
            ]), new SyncOwner(bea, "bea", "test"), null, default);
            var devices = host.Services.GetRequiredService<DeviceStore>();
            scene.AdaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(ada, default)).Code, "iPad", "198.51.100.1", default))!.Token;
            scene.BeaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(bea, default)).Code, "iPad", "198.51.100.2", default))!.Token;
            return scene;
        }

        private const string Line = """{"tool":"pen","color":"#1D2A8F","width":2.5,"points":[{"x":10,"y":20,"t":0},{"x":30.456,"y":40.1,"t":0.02},{"x":50,"y":60}]}""";

        [RequiresDatabaseFact]
        public async Task A_stroke_written_in_the_browser_is_a_stroke_of_the_app_and_reaches_her_device_and_nobody_elses()
        {
            await using var scene = await StartAsync();

            var written = await scene.Ada.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes", $$"""{"strokes":[{{Line}}]}"""));
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
            var id = Guid.Parse((await ReadAsync(written)).GetProperty("ids")[0].GetString()!);

            // it stands in the page like any stroke, in the format of the app
            var listed = await ReadAsync(await scene.Ada.GetAsync(new Uri($"/api/web/v1/pages/{Page}/strokes", UriKind.Relative)));
            var strokes = listed.GetProperty("strokes").EnumerateArray().ToList();
            Assert.Equal(2, strokes.Count);
            var mine = strokes.Single(stroke => stroke.GetProperty("id").GetString() == id.ToString());
            Assert.Equal("#1d2a8f", mine.GetProperty("color").GetString());
            Assert.Equal(30.46, mine.GetProperty("points")[1].GetProperty("x").GetDouble());

            // her device pulls it (the same sync), under the page, with the pressure and angles the app expects; Bea's device gets nothing of it
            var pulled = await scene.PullAsync(scene.AdaDevice);
            var change = pulled.GetProperty("changes").EnumerateArray().Single(item => item.GetProperty("id").GetString() == id.ToString());
            Assert.Equal(Page.ToString(), change.GetProperty("parentId").GetString());
            var point = change.GetProperty("payload").GetProperty("points")[1];
            Assert.Equal(1.0, point.GetProperty("pressure").GetDouble());
            Assert.True(point.TryGetProperty("altitude", out _) && point.TryGetProperty("azimuth", out _) && point.TryGetProperty("roll", out _) && point.TryGetProperty("time", out _));
            Assert.DoesNotContain(id.ToString(), (await scene.PullAsync(scene.BeaDevice)).GetRawText(), StringComparison.Ordinal);
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where id = '{id}' and owner_id = (select owner_id from entities where id = '{Page}')"));
        }

        [RequiresDatabaseFact]
        public async Task Nobody_writes_on_or_reads_the_strokes_of_a_page_of_somebody_else()
        {
            await using var scene = await StartAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes", $$"""{"strokes":[{{Line}}]}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.Bea.GetAsync(new Uri($"/api/web/v1/pages/{Page}/strokes", UriKind.Relative))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes/remove", $$"""{"ids":["{{FirstStroke}}"]}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.Ada.SendAsync(Post($"/api/web/v1/pages/{Guid.NewGuid()}/strokes", $$"""{"strokes":[{{Line}}]}"""))).StatusCode);
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where kind = 'stroke' and not deleted"));
        }

        [RequiresDatabaseFact]
        public async Task An_undo_and_the_eraser_take_strokes_of_this_page_only()
        {
            await using var scene = await StartAsync();
            var other = Guid.Parse((await ReadAsync(await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{BeaPage}/strokes", $$"""{"strokes":[{{Line}}]}"""))).ContinueWith(task => task.Result)).GetProperty("ids")[0].GetString()!);

            // Ada names her own stroke and Bea's: only hers goes, and only from this page
            var removed = await ReadAsync(await scene.Ada.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes/remove", $$"""{"ids":["{{FirstStroke}}","{{other}}","{{Guid.NewGuid()}}"]}""")));
            Assert.Equal(1, removed.GetProperty("removed").GetInt32());
            Assert.Equal(0, await scene.CountAsync($"select count(*) from entities where id = '{FirstStroke}' and not deleted"));
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where id = '{other}' and not deleted"));
            Assert.Empty((await ReadAsync(await scene.Ada.GetAsync(new Uri($"/api/web/v1/pages/{Page}/strokes", UriKind.Relative)))).GetProperty("strokes").EnumerateArray());
        }

        [RequiresDatabaseFact]
        public async Task What_is_not_a_stroke_is_refused_and_nothing_is_written()
        {
            await using var scene = await StartAsync();
            var points = string.Join(",", Enumerable.Range(0, WriteApiLimits.Points + 1).Select(n => $$"""{"x":{{n % 100}},"y":1}"""));
            foreach (var body in new[]
            {
                """{"strokes":[]}""",
                """{}""",
                """{"strokes":[{"tool":"laser","color":"#000000","width":2,"points":[{"x":1,"y":1},{"x":2,"y":2}]}]}""",
                """{"strokes":[{"tool":"pen","color":"red","width":2,"points":[{"x":1,"y":1},{"x":2,"y":2}]}]}""",
                """{"strokes":[{"tool":"pen","color":"#000000","width":500,"points":[{"x":1,"y":1},{"x":2,"y":2}]}]}""",
                """{"strokes":[{"tool":"pen","color":"#000000","width":2,"points":[{"x":1,"y":1}]}]}""",
                """{"strokes":[{"tool":"pen","color":"#000000","width":2,"points":[{"x":1,"y":1},{"x":99999,"y":2}]}]}""",
                $$"""{"strokes":[{"tool":"pen","color":"#000000","width":2,"points":[{{points}}]}]}""",
            })
            {
                Assert.Equal(HttpStatusCode.BadRequest, (await scene.Ada.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes", body))).StatusCode);
            }

            Assert.Equal(1, await scene.CountAsync("select count(*) from entities where kind = 'stroke'"));
        }

        // the limit of the endpoint, named for the test
        private static class WriteApiLimits
        {
            public const int Points = 4000;
        }

        [RequiresDatabaseFact]
        public async Task On_a_page_shared_for_writing_she_writes_and_erases_in_the_browser_and_on_one_shared_for_reading_she_does_not()
        {
            await using var scene = await StartAsync();
            Assert.Equal(HttpStatusCode.OK, (await scene.Ada.SendAsync(Post($"/api/web/v1/notebooks/{Notebook}/shares", $$"""{"recipientId":"{{scene.BeaId}}","mode":"read"}"""))).StatusCode);

            Assert.Equal(HttpStatusCode.NotFound, (await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes", $$"""{"strokes":[{{Line}}]}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes/remove", $$"""{"ids":["{{FirstStroke}}"]}"""))).StatusCode);

            var changed = await scene.Ada.SendAsync(Post($"/api/web/v1/notebooks/{Notebook}/shares", $$"""{"recipientId":"{{scene.BeaId}}","mode":"write"}"""));
            Assert.Equal("write", (await ReadAsync(changed)).GetProperty("mode").GetString());
            Assert.Equal(HttpStatusCode.BadRequest, (await scene.Ada.SendAsync(Post($"/api/web/v1/notebooks/{Notebook}/shares", $$"""{"recipientId":"{{scene.BeaId}}","mode":"admin"}"""))).StatusCode);

            var written = await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes", $$"""{"strokes":[{{Line}}]}"""));
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
            var id = Guid.Parse((await ReadAsync(written)).GetProperty("ids")[0].GetString()!);
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where id = '{id}' and owner_id = (select owner_id from entities where id = '{Page}') and changed_by = '{scene.BeaId}'"));
            Assert.Equal(2, (await ReadAsync(await scene.Bea.GetAsync(new Uri($"/api/web/v1/pages/{Page}/strokes", UriKind.Relative)))).GetProperty("strokes").GetArrayLength());

            var removed = await ReadAsync(await scene.Bea.SendAsync(Post($"/api/web/v1/pages/{Page}/strokes/remove", $$"""{"ids":["{{FirstStroke}}"]}""")));
            Assert.Equal(1, removed.GetProperty("removed").GetInt32());
            // Ada's device gets Bea's stroke and the deletion, as rows of Ada's
            var pulled = (await scene.PullAsync(scene.AdaDevice)).GetRawText();
            Assert.Contains(id.ToString(), pulled, StringComparison.Ordinal);
            Assert.Equal(1, await scene.CountAsync($"select count(*) from entities where id = '{FirstStroke}' and deleted"));
        }
    }
}
