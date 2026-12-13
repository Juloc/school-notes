using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Backend.Ai;
using JuNotes.Frontend.Admin;
using JuNotes.Integrations.Codex;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The AI through the hub (PLAN-1.0 E): the way, the mode, no quiet falling back, a limit per person, identical requests as one, nothing without a call of a person.
    public sealed class AiHubTests
    {
        private const string Key = "key-of-the-test-0123456789";

        private const string QuizAnswer = """{"questions":[{"question":"1+1?","answer":"2","hint":null}]}""";

        // The hub as a test has it: answers as told, remembers what it was asked.
        private sealed class FakeHub : HttpMessageHandler
        {
            public List<(HttpMethod Method, string Url, string Auth, string Body)> Calls { get; } = [];

            public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => Reply($$"""{"text":{{JsonSerializer.Serialize(QuizAnswer)}}}""");

            public TaskCompletionSource? Gate { get; set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
                lock (Calls)
                {
                    Calls.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString() ?? string.Empty, body));
                }

                if (Gate is { } gate)
                {
                    await gate.Task.WaitAsync(cancellationToken);
                }

                return Answer(request);
            }

            public static HttpResponseMessage Reply(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }

        private sealed class CountingCodex : ICodexRunner
        {
            public int Calls;

            public Task<CodexResult> RunAsync(CodexRequest request, CancellationToken ct)
            {
                Interlocked.Increment(ref Calls);
                return Task.FromResult(new CodexResult(QuizAnswer, JsonElement.Parse(QuizAnswer)));
            }
        }

        // ---------- the way through the hub (no database) ----------

        [Fact]
        public async Task The_hub_gets_the_key_the_schema_and_the_material_and_a_fenced_answer_is_read()
        {
            var hub = new FakeHub { Answer = _ => FakeHub.Reply($$"""{"text":{{JsonSerializer.Serialize("Hier:\n```json\n" + QuizAnswer + "\n```")}}}""") };
            var runner = new HubRunner(new HubHttp(new HttpClient(hub)));

            var result = await runner.RunAsync(new HubAccess("https://hub.test", Key), new CodexRequest("Stelle Fragen.", "Material", """{"type":"object"}""", null, null, "high"), default);

            Assert.Equal("1+1?", result.Json!.Value.GetProperty("questions")[0].GetProperty("question").GetString());
            var call = Assert.Single(hub.Calls);
            Assert.Equal("https://hub.test/api/ai/v1/chat", call.Url);
            Assert.Equal("Bearer " + Key, call.Auth);
            using var body = JsonDocument.Parse(call.Body);
            Assert.False(body.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal("high", body.RootElement.GetProperty("effort").GetString());
            var messages = body.RootElement.GetProperty("messages");
            Assert.Contains("JSON-Schema", messages[0].GetProperty("content").GetString(), StringComparison.Ordinal);
            Assert.Contains("\"type\":\"object\"", messages[0].GetProperty("content").GetString(), StringComparison.Ordinal);
            Assert.Equal("Material", messages[1].GetProperty("content").GetString());
        }

        [Theory]
        [InlineData("gpt-5.5", "default")]
        [InlineData(null, "default")]
        [InlineData("", "default")]
        [InlineData("default", "default")]
        [InlineData("openai/gpt-5.5", "openai/gpt-5.5")]
        [InlineData("a b/c", "default")]
        public async Task The_hub_is_only_sent_default_or_a_provider_slash_model(string? model, string expected)
        {
            var hub = new FakeHub();
            var runner = new HubRunner(new HubHttp(new HttpClient(hub)));

            await runner.RunAsync(new HubAccess("https://hub.test", Key), new CodexRequest("x", "y", null, null, model, null), default);

            using var body = JsonDocument.Parse(Assert.Single(hub.Calls).Body);
            Assert.Equal(expected, body.RootElement.GetProperty("model").GetString());
        }

        [Theory]
        [InlineData("https://hub.example.com", "https://hub.example.com")]
        [InlineData("https://hub.example.com/api/ai/v1/", "https://hub.example.com")]
        [InlineData("https://hub.example.com:8443/some/path?token=1#frag", "https://hub.example.com:8443")]
        [InlineData("http://localhost:5000/x", "http://localhost:5000")]
        [InlineData("http://127.0.0.1:5000", "http://127.0.0.1:5000")]
        [InlineData("http://192.168.1.5/", "http://192.168.1.5")]
        [InlineData("http://hub:8080", "http://hub:8080")]
        [InlineData("http://hub.example.com", null)]
        [InlineData("http://203.0.113.5", null)]
        [InlineData("https://user:pw@hub.example.com", null)]
        [InlineData("ftp://hub.example.com", null)]
        [InlineData("javascript:alert(1)", null)]
        [InlineData("", null)]
        public void The_address_keeps_scheme_host_and_port_and_plain_http_stays_inside_the_own_network(string input, string? expected)
            => Assert.Equal(expected, AiHubSettings.CleanUrl(input));

        [Theory]
        [InlineData("169.254.169.254", false)]
        [InlineData("0.0.0.0", false)]
        [InlineData("fe80::1", false)]
        [InlineData("127.0.0.1", true)]
        [InlineData("203.0.113.5", true)]
        public void The_connection_to_the_hub_is_never_made_to_a_link_local_address(string address, bool allowed)
            => Assert.Equal(allowed, JuNotes.Backend.Infrastructure.OutboundGuard.Allowed(System.Net.IPAddress.Parse(address), allowInternal: true));

        [Theory]
        [InlineData(429, """{"error":{"code":"budget_exceeded","resetsAt":"2026-12-01T00:00:00Z"}}""", typeof(AiBudgetException))]
        [InlineData(503, """{"error":{"code":"ai_disabled"}}""", typeof(CodexUnavailableException))]
        [InlineData(502, "", typeof(CodexUnavailableException))]
        [InlineData(400, """{"error":{"code":"bad_request"}}""", typeof(CodexFailedException))]
        [InlineData(401, """{"error":{"code":"invalid_key"}}""", typeof(CodexUnavailableException))]
        [InlineData(401, """{"error":{"code":"missing_key"}}""", typeof(CodexUnavailableException))]
        [InlineData(403, """{"error":{"code":"app_disabled"}}""", typeof(CodexUnavailableException))]
        [InlineData(403, """{"error":{"code":"scope_missing"}}""", typeof(CodexUnavailableException))]
        [InlineData(403, """{"error":{"code":"model_not_allowed"}}""", typeof(CodexUnavailableException))]
        [InlineData(403, "", typeof(CodexUnavailableException))]
        [InlineData(400, """{"error":{"code":"unknown_model"}}""", typeof(CodexUnavailableException))]
        public async Task What_the_hub_refuses_becomes_one_fixed_kind_of_failure(int status, string body, Type expected)
        {
            var hub = new FakeHub { Answer = _ => FakeHub.Reply(body, (HttpStatusCode)status) };
            var runner = new HubRunner(new HubHttp(new HttpClient(hub)));

            var error = await Assert.ThrowsAnyAsync<Exception>(() => runner.RunAsync(new HubAccess("https://hub.test", Key), new CodexRequest("x", "y"), default));

            Assert.IsType(expected, error);
            Assert.DoesNotContain(Key, error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("""{"text":"kein json"}""")]
        [InlineData("""{"text":""}""")]
        [InlineData("""{"nothing":1}""")]
        [InlineData("kein json")]
        public async Task An_answer_that_is_not_one_json_object_is_a_failure(string body)
        {
            var runner = new HubRunner(new HubHttp(new HttpClient(new FakeHub { Answer = _ => FakeHub.Reply(body) })));
            await Assert.ThrowsAsync<CodexFailedException>(() => runner.RunAsync(new HubAccess("https://hub.test", Key), new CodexRequest("x", "y"), default));
        }

        [Fact]
        public async Task A_person_who_leaves_stops_the_call_and_nothing_is_told_as_a_failure_of_the_hub()
        {
            var hub = new FakeHub { Gate = new TaskCompletionSource() };
            var runner = new HubRunner(new HubHttp(new HttpClient(hub)));
            using var leaving = new CancellationTokenSource();

            var call = runner.RunAsync(new HubAccess("https://hub.test", Key), new CodexRequest("x", "y"), leaving.Token);
            await leaving.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        }

        [Fact]
        public async Task The_mode_is_decided_for_every_call_and_a_failure_at_the_hub_is_never_tried_on_the_own_bridge()
        {
            var hub = new FakeHub();
            var codex = new CountingCodex();
            var settings = new Switchable();
            var runner = new ModeRunner(codex, new HubRunner(new HubHttp(new HttpClient(hub))), settings);

            await runner.RunAsync(new CodexRequest("x", "y"), default);           // no access: the own bridge
            Assert.Equal(1, codex.Calls);
            Assert.Empty(hub.Calls);

            settings.Access = new HubAccess("https://hub.test", Key);
            await runner.RunAsync(new CodexRequest("x", "y"), default);           // the hub; the bridge is not asked
            Assert.Equal(1, codex.Calls);
            Assert.Single(hub.Calls);

            hub.Answer = _ => FakeHub.Reply("""{"error":{"code":"ai_disabled"}}""", HttpStatusCode.ServiceUnavailable);
            await Assert.ThrowsAsync<CodexUnavailableException>(() => runner.RunAsync(new CodexRequest("x", "y"), default));
            Assert.Equal(1, codex.Calls);                                           // no quiet falling back

            settings.Access = null;
            await runner.RunAsync(new CodexRequest("x", "y"), default);
            Assert.Equal(2, codex.Calls);
        }

        private sealed class Switchable : IHubSettings
        {
            public HubAccess? Access { get; set; }

            public Task<HubAccess?> ActiveAsync(CancellationToken ct) => Task.FromResult(Access);
        }

        [Fact]
        public async Task Identical_requests_at_the_same_moment_are_one_and_the_call_stops_only_when_everybody_has_gone()
        {
            var inFlight = new InFlight<int>();
            var runs = 0;
            var gate = new TaskCompletionSource();
            CancellationToken seen = default;
            Task<int> Start(CancellationToken token)
            {
                Interlocked.Increment(ref runs);
                seen = token;
                return gate.Task.ContinueWith(_ => 7, token, TaskContinuationOptions.None, TaskScheduler.Default);
            }

            using var first = new CancellationTokenSource();
            using var second = new CancellationTokenSource();
            var one = inFlight.JoinAsync("k", Start, first.Token);
            var two = inFlight.JoinAsync("k", Start, second.Token);
            Assert.Equal(1, runs);

            await first.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => one);
            Assert.False(seen.IsCancellationRequested);                              // the second still waits

            gate.SetResult();
            Assert.Equal(7, await two);

            // when all have gone the call is cancelled
            var gate2 = new TaskCompletionSource();
            using var third = new CancellationTokenSource();
            var abandoned = inFlight.JoinAsync("other", token => { seen = token; return gate2.Task.ContinueWith(_ => 1, token, TaskContinuationOptions.None, TaskScheduler.Default); }, third.Token);
            await third.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
            await Task.Delay(100);
            Assert.True(seen.IsCancellationRequested, $"seen can be cancelled: {seen.CanBeCanceled}; abandoned: {abandoned.Status}; third: {third.IsCancellationRequested}");
        }

        [Fact]
        public async Task Somebody_who_joins_a_call_the_last_waiter_just_cancelled_gets_a_new_call_and_not_the_cancelled_one()
        {
            var inFlight = new InFlight<int>();
            var runs = 0;
            var neverEnds = new TaskCompletionSource<int>();            // the first call ignores its token, so it is still "running" when the next one comes
            Task<int> Start(CancellationToken token) => Interlocked.Increment(ref runs) == 1 ? neverEnds.Task : Task.FromResult(9);

            using var first = new CancellationTokenSource();
            var one = inFlight.JoinAsync("k", Start, first.Token);
            await first.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => one);

            Assert.Equal(9, await inFlight.JoinAsync("k", Start, default));
            Assert.Equal(2, runs);
            neverEnds.SetResult(1);
        }

        // ---------- the settings page and the limits (with the real host) ----------

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex codex, FakeHub hub) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public TestDatabase Database { get; } = database;

            public FakeCodex Codex { get; } = codex;

            public FakeHub Hub { get; } = hub;

            public TestSecondFactor Factor { get; } = new(database.Data);

            public Guid Ada { get; set; }

            public HttpClient AdaWeb { get; set; } = null!;

            public HttpClient CleoWeb { get; set; } = null!;

            public string AdaDevice { get; set; } = null!;

            public string CleoDevice { get; set; } = null!;

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                Codex.Dispose();
                await Database.DisposeAsync();
            }

            public bool CodexWasStarted => File.Exists(Path.Combine(Codex.Record, "args.txt"));

            public async Task<HttpResponseMessage> QuizAsync(string device, string text = "Brüche")
            {
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/ai/quiz", UriKind.Relative)) { Content = new StringContent($$"""{"text":"{{text}}","count":1}""", Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new("Bearer", device);
                return await Host.Browser().SendAsync(request);
            }

            public async Task SetUpHubAsync(int? personLimit = null)
            {
                var body = personLimit is { } limit
                    ? $$"""{"code":"{{Factor.Next(Ada)}}","url":"https://hub.test","key":"{{Key}}","switch":true,"personLimit":{{limit}}}"""
                    : $$"""{"code":"{{Factor.Next(Ada)}}","url":"https://hub.test","key":"{{Key}}","switch":true}""";
                var saved = await AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", body));
                Assert.True(saved.StatusCode == HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync());
            }
        }

        private static HttpRequestMessage Admin(HttpMethod method, string path, string? json = null)
        {
            var request = new HttpRequestMessage(method, new Uri("/api/web/v1/admin" + path, UriKind.Relative)) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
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
            var codex = new FakeCodex("""echo '{"questions":[{"question":"bridge","answer":"b","hint":null}]}' > "$out" """);
            var hub = new FakeHub();
            var host = new AdminHost(database, codex.Executable)
            {
                TestServices = services => services.AddSingleton(new HubHttp(new HttpClient(hub))),
            };
            var scene = new Scene(host, database, codex, hub);
            (scene.Ada, scene.AdaWeb) = await host.SignedInPersonAsync();
            var (cleo, cleoWeb) = await host.SignedInPersonAsync();
            scene.CleoWeb = cleoWeb;
            var devices = host.Services.GetRequiredService<DeviceStore>();
            scene.AdaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(scene.Ada, default)).Code, "iPad", "198.51.100.1", default))!.Token;
            scene.CleoDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(cleo, default)).Code, "iPad", "198.51.100.2", default))!.Token;
            return scene;
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task The_settings_need_the_second_factor_never_return_the_key_and_the_mode_follows_address_key_and_switch()
        {
            await using var scene = await StartAsync();
            var bea = (await scene.Host.SignedInPersonAsync("member")).Client;
            Assert.Equal(HttpStatusCode.Forbidden, (await bea.SendAsync(Admin(HttpMethod.Get, "/ai-hub"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await bea.SendAsync(Admin(HttpMethod.Put, "/ai-hub", """{"switch":true}"""))).StatusCode);

            var before = await ReadAsync(await scene.AdaWeb.SendAsync(Admin(HttpMethod.Get, "/ai-hub")));
            Assert.Equal("codex", before.GetProperty("hub").GetProperty("mode").GetString());

            // no code, no change; a bad address is refused
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", $$"""{"url":"https://hub.test","key":"{{Key}}","switch":true}"""))).StatusCode);
            var bad = await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","url":"javascript:alert(1)"}"""));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            // key and address alone are not enough: the switch is off, the mode stays
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","url":"https://hub.test/api/ai/v1/","key":"{{Key}}"}"""))).StatusCode);
            var half = await ReadAsync(await scene.AdaWeb.SendAsync(Admin(HttpMethod.Get, "/ai-hub")));
            Assert.Equal("codex", half.GetProperty("hub").GetProperty("mode").GetString());
            Assert.Equal("https://hub.test", half.GetProperty("hub").GetProperty("url").GetString());
            Assert.True(half.GetProperty("hub").GetProperty("keySet").GetBoolean());

            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","switch":true}"""))).StatusCode);
            var on = await ReadAsync(await scene.AdaWeb.SendAsync(Admin(HttpMethod.Get, "/ai-hub")));
            Assert.Equal("hub", on.GetProperty("hub").GetProperty("mode").GetString());

            // the key is encrypted in the database and never in an answer
            await using (var command = scene.Database.Data.CreateCommand("select coalesce(string_agg(value::text, ';'), '') from instance_settings where key like 'notes.ai.%'"))
            {
                Assert.DoesNotContain(Key, (string)(await command.ExecuteScalarAsync())!, StringComparison.Ordinal);
            }

            Assert.DoesNotContain(Key, on.GetRawText(), StringComparison.Ordinal);

            // taking the key away ends the mode
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Post, "/ai-hub/key/remove", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}"}"""))).StatusCode);
            Assert.Equal("codex", (await ReadAsync(await scene.AdaWeb.SendAsync(Admin(HttpMethod.Get, "/ai-hub")))).GetProperty("hub").GetProperty("mode").GetString());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task In_the_mode_of_the_hub_the_bridge_is_never_started_and_a_hub_that_is_off_is_told_and_not_replaced()
        {
            await using var scene = await StartAsync();
            await scene.SetUpHubAsync();

            var answer = await scene.QuizAsync(scene.AdaDevice);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Contains("1+1?", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Single(scene.Hub.Calls);
            Assert.False(scene.CodexWasStarted);

            scene.Hub.Answer = _ => FakeHub.Reply("""{"error":{"code":"ai_disabled"}}""", HttpStatusCode.ServiceUnavailable);
            var off = await scene.QuizAsync(scene.AdaDevice, "anderer Text");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, off.StatusCode);
            Assert.False(scene.CodexWasStarted);

            scene.Hub.Answer = _ => FakeHub.Reply("""{"error":{"code":"budget_exceeded","resetsAt":"2026-12-01T00:00:00Z"}}""", HttpStatusCode.TooManyRequests);
            var used = await scene.QuizAsync(scene.AdaDevice, "dritter Text");
            Assert.Equal(HttpStatusCode.TooManyRequests, used.StatusCode);
            Assert.Contains("aufgebraucht", await used.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.False(scene.CodexWasStarted);
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task A_stored_key_that_cannot_be_read_is_still_the_hub_not_available_and_never_the_own_bridge()
        {
            await using var scene = await StartAsync();
            await scene.SetUpHubAsync();

            // as after a restore onto a server with another secret.key: the stored value is no longer decryptable
            await using (var broken = scene.Database.Data.CreateCommand("update instance_settings set value = to_jsonb($1::text) where key = 'notes.ai.hub_key'"))
            {
                broken.Parameters.AddWithValue(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
                Assert.Equal(1, await broken.ExecuteNonQueryAsync());
            }

            var first = await scene.QuizAsync(scene.AdaDevice);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            var second = await scene.QuizAsync(scene.AdaDevice, "anderer Text");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, second.StatusCode);
            Assert.Empty(scene.Hub.Calls);                      // no key to send
            Assert.False(scene.CodexWasStarted);                // no quiet falling back

            var view = (await ReadAsync(await scene.AdaWeb.SendAsync(Admin(HttpMethod.Get, "/ai-hub")))).GetProperty("hub");
            Assert.Equal("hub", view.GetProperty("mode").GetString());
            Assert.True(view.GetProperty("keyUnreadable").GetBoolean());
            Assert.False(view.GetProperty("keySet").GetBoolean());

            // the security log hears of it once, not on every call
            await using var count = scene.Database.Data.CreateCommand("select count(*) from account_audit where event = 'ai.hub_key_unreadable'");
            Assert.Equal(1L, await count.ExecuteScalarAsync());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Each_person_has_a_limit_of_her_own_and_sees_her_use_and_another_person_is_not_touched()
        {
            await using var scene = await StartAsync();
            await scene.SetUpHubAsync(personLimit: 2);

            Assert.Equal(HttpStatusCode.OK, (await scene.QuizAsync(scene.AdaDevice, "eins")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.QuizAsync(scene.AdaDevice, "zwei")).StatusCode);
            var third = await scene.QuizAsync(scene.AdaDevice, "drei");
            Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
            Assert.Contains("Dein Tageslimit", await third.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(2, scene.Hub.Calls.Count);                                // the refused one never reached the hub

            // Cleo has her own count
            Assert.Equal(HttpStatusCode.OK, (await scene.QuizAsync(scene.CleoDevice, "eins")).StatusCode);

            var request = Admin(HttpMethod.Get, "/ai-hub");
            var admin = await ReadAsync(await scene.AdaWeb.SendAsync(request));
            Assert.Equal(2, admin.GetProperty("personLimit").GetInt32());
            var mine = await ReadAsync(await scene.AdaWeb.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri("/api/web/v1/me/ai/usage", UriKind.Relative))));
            Assert.Equal(2, mine.GetProperty("today").GetInt32());
            Assert.Equal(2, mine.GetProperty("limit").GetInt32());
            var cleos = await ReadAsync(await scene.CleoWeb.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri("/api/web/v1/me/ai/usage", UriKind.Relative))));
            Assert.Equal(1, cleos.GetProperty("today").GetInt32());                  // only her own numbers, not Ada's 2
            Assert.Equal(1, cleos.GetProperty("month").GetInt32());
            var counts = admin.GetProperty("people").EnumerateArray().Where(person => person.GetProperty("today").GetInt32() > 0).Select(person => person.GetProperty("today").GetInt32()).Order().ToList();
            Assert.Equal([1, 2], counts);
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Two_people_with_the_same_input_are_two_calls_and_never_one()
        {
            await using var scene = await StartAsync();
            await scene.SetUpHubAsync();
            scene.Hub.Gate = new TaskCompletionSource();

            var one = scene.QuizAsync(scene.AdaDevice, "gleich");
            var two = scene.QuizAsync(scene.CleoDevice, "gleich");
            for (var i = 0; i < 200 && scene.Hub.Calls.Count < 2; i++)
            {
                await Task.Delay(50);                                                  // waits for the second call to arrive, not for a fixed time
            }

            Assert.Equal(2, scene.Hub.Calls.Count);
            scene.Hub.Gate.SetResult();
            Assert.Equal(HttpStatusCode.OK, (await one).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await two).StatusCode);
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task An_empty_address_removes_it_and_the_limit_alone_needs_no_code()
        {
            await using var scene = await StartAsync();
            await scene.SetUpHubAsync();

            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", """{"personLimit":7}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", """{"url":""}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaWeb.SendAsync(Admin(HttpMethod.Put, "/ai-hub", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","url":""}"""))).StatusCode);
            var view = await ReadAsync(await scene.AdaWeb.SendAsync(Admin(HttpMethod.Get, "/ai-hub")));
            Assert.False(view.GetProperty("hub").TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String);
            Assert.Equal("codex", view.GetProperty("hub").GetProperty("mode").GetString());
            Assert.Equal(7, view.GetProperty("personLimit").GetInt32());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task The_workers_never_ask_the_AI_without_a_person_asking_and_identical_requests_are_one_call()
        {
            await using var scene = await StartAsync();
            await scene.SetUpHubAsync();
            // the host has started with its workers and has been used; nobody asked for AI
            await Task.Delay(1500);
            Assert.Empty(scene.Hub.Calls);
            Assert.False(scene.CodexWasStarted);

            scene.Hub.Gate = new TaskCompletionSource();
            var one = scene.QuizAsync(scene.AdaDevice, "gleich");
            var two = scene.QuizAsync(scene.AdaDevice, "gleich");
            for (var i = 0; i < 200 && scene.Hub.Calls.Count < 1; i++)
            {
                await Task.Delay(25);                                                  // the first call has reached the hub; the second has joined it a moment later
            }

            await Task.Delay(200);
            scene.Hub.Gate.SetResult();
            Assert.Equal(HttpStatusCode.OK, (await one).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await two).StatusCode);
            Assert.Single(scene.Hub.Calls);
        }
    }
}
