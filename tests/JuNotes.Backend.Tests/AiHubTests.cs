using System.Net;
using System.Text;
using Base.Web;
using Base.Web.Settings;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The AI of the iPad door goes only through the base's HubAi: whose call is counted, the limit of a person and the cap of all, identical requests as one, and a person who
    // leaves stops her call. Ada and Bea are administrators (the AI door is held for them), each with a device.
    public sealed class AiHubTests
    {
        private sealed class Scene : IAsyncDisposable
        {
            public required TestDatabase Database { get; init; }

            public required AdminHost Host { get; init; }

            public required StubHub Hub { get; init; }

            public required Guid Ada { get; init; }

            public required Guid Bea { get; init; }

            public required string AdaDevice { get; init; }

            public required string BeaDevice { get; init; }

            public static async Task<Scene> CreateAsync()
            {
                var database = await TestDatabase.CreateAsync();
                var host = new AdminHost(database);
                var hub = await StubHub.StartAsync();
                await hub.ConnectAsync(host);
                var (ada, _) = await host.SignedInPersonAsync();
                var (bea, _) = await host.SignedInPersonAsync();
                var devices = host.Services.GetRequiredService<DeviceStore>();
                return new Scene
                {
                    Database = database, Host = host, Hub = hub, Ada = ada, Bea = bea,
                    AdaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(ada, default)).Code, "iPad", "198.51.100.1", default))!.Token,
                    BeaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(bea, default)).Code, "iPad", "198.51.100.2", default))!.Token,
                };
            }

            public Task<HttpResponseMessage> Quiz(string device, string text = "Brüche", CancellationToken ct = default)
            {
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/ai/quiz", UriKind.Relative)) { Content = new StringContent($$"""{"text":"{{text}}","count":2}""", Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new("Bearer", device);
                return Host.Browser().SendAsync(request, ct);
            }

            public async Task<long> RowOf(Guid person)
            {
                await using var command = Database.Data.CreateCommand("select coalesce(sum(calls), 0) from ai_calls where user_id = $1");
                command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = person });
                return (long)(await command.ExecuteScalarAsync())!;
            }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                await Hub.DisposeAsync();
                await Database.DisposeAsync();
            }
        }

        [RequiresDatabaseFact]
        public async Task A_call_is_counted_only_in_the_row_of_the_person_who_made_it_and_the_hub_gets_her_own_pseudonym()
        {
            await using var scene = await Scene.CreateAsync();

            Assert.Equal(HttpStatusCode.OK, (await scene.Quiz(scene.AdaDevice)).StatusCode);

            Assert.Equal(1, await scene.RowOf(scene.Ada));
            Assert.Equal(0, await scene.RowOf(scene.Bea));
            var call = Assert.Single(scene.Hub.Calls);
            Assert.Equal(4000, call.MaxTokens);
            Assert.Equal("Bearer stub-key-for-the-tests", call.Authorization);
            Assert.NotNull(call.Person);
            Assert.DoesNotContain(scene.Ada.ToString(), call.Person, StringComparison.OrdinalIgnoreCase);
        }

        [RequiresDatabaseFact]
        public async Task A_person_at_her_own_limit_gets_429_with_her_text_while_the_other_still_gets_an_answer()
        {
            await using var scene = await Scene.CreateAsync();
            await scene.Host.Services.GetRequiredService<SettingsStore>().SetAsync(scene.Ada, HubAi.CallsKey, "1");

            Assert.Equal(HttpStatusCode.OK, (await scene.Quiz(scene.AdaDevice)).StatusCode);
            var second = await scene.Quiz(scene.AdaDevice, "Brüche zwei");
            Assert.Equal((HttpStatusCode)429, second.StatusCode);
            Assert.Contains("Dein Tageslimit für die KI (1 Anfragen)", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.OK, (await scene.Quiz(scene.BeaDevice, "Brüche zwei")).StatusCode);

            Assert.Equal(2, scene.Hub.Calls.Count);
            Assert.Equal(1, await scene.RowOf(scene.Ada));
            Assert.Equal(1, await scene.RowOf(scene.Bea));
        }

        [RequiresDatabaseFact]
        public async Task The_same_input_from_two_people_is_two_calls_and_the_cap_is_shared()
        {
            await using var scene = await Scene.CreateAsync();
            await scene.Host.Services.GetRequiredService<SettingsStore>().SetInstanceAsync(HubAi.CapKey, "2", default);

            Assert.Equal(HttpStatusCode.OK, (await scene.Quiz(scene.AdaDevice)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.Quiz(scene.BeaDevice)).StatusCode);
            Assert.Equal(2, scene.Hub.Calls.Count);

            // the cap of the day spans both: the third call, of either, is refused with the general text and never reaches the hub
            var third = await scene.Quiz(scene.AdaDevice, "etwas anderes");
            Assert.Equal((HttpStatusCode)429, third.StatusCode);
            Assert.Contains("Das Tageslimit für die KI ist erreicht", await third.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(2, scene.Hub.Calls.Count);
        }

        [RequiresDatabaseFact]
        public async Task Identical_requests_of_one_person_that_run_at_once_are_one_call()
        {
            await using var scene = await Scene.CreateAsync();
            var gate = new TaskCompletionSource();
            scene.Hub.Respond = async _ =>
            {
                await gate.Task;
                return (200, StubHub.Text("""{"questions":[{"question":"F?","answer":"A"}]}"""));
            };

            var first = scene.Quiz(scene.AdaDevice);
            while (scene.Hub.Calls.Count == 0)
            {
                await Task.Delay(10);
            }

            var second = scene.Quiz(scene.AdaDevice);
            await Task.Delay(300);
            gate.SetResult();

            Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await second).StatusCode);
            Assert.Single(scene.Hub.Calls);
            Assert.Equal(1, await scene.RowOf(scene.Ada));
        }

        [RequiresDatabaseFact]
        public async Task A_person_who_leaves_stops_her_call_at_the_hub()
        {
            await using var scene = await Scene.CreateAsync();
            scene.Hub.Respond = async _ =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30));
                return (200, StubHub.Text("{}"));
            };
            using var leave = new CancellationTokenSource();

            var call = scene.Quiz(scene.AdaDevice, ct: leave.Token);
            while (scene.Hub.Calls.Count == 0)
            {
                await Task.Delay(10);
            }

            await leave.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
            for (var wait = 0; wait < 300 && Volatile.Read(ref scene.Hub.Cancelled) == 0; wait++)
            {
                await Task.Delay(10);
            }

            Assert.Equal(1, Volatile.Read(ref scene.Hub.Cancelled));
        }

        [RequiresDatabaseFact]
        public async Task The_hubs_errors_reach_the_app_as_before()
        {
            await using var scene = await Scene.CreateAsync();

            scene.Hub.Respond = _ => Task.FromResult((503, StubHub.Error("provider_off")));
            var unavailable = await scene.Quiz(scene.AdaDevice);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.Contains("Die KI ist auf dem Server noch nicht eingerichtet.", await unavailable.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            scene.Hub.Respond = _ => Task.FromResult((429, StubHub.Error("budget_exceeded", "2026-12-14T11:30:00Z")));
            var usedUp = await scene.Quiz(scene.AdaDevice, "zwei");
            Assert.Equal((HttpStatusCode)429, usedUp.StatusCode);
            Assert.Contains("Es geht wieder ab 14.12. 12:30 Uhr.", await usedUp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            scene.Hub.Respond = _ => Task.FromResult((200, StubHub.Text("kein json")));
            Assert.Equal(HttpStatusCode.BadGateway, (await scene.Quiz(scene.AdaDevice, "drei")).StatusCode);

            Assert.Equal(HttpStatusCode.BadRequest, (await scene.Quiz(scene.AdaDevice, "")).StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task The_ownerless_shared_token_before_any_account_has_no_person_and_gets_503_without_a_call()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var host = new AdminHost(database);
            await using var hub = await StubHub.StartAsync();
            await hub.ConnectAsync(host);
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/ai/quiz", UriKind.Relative)) { Content = new StringContent("""{"text":"x"}""", Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new("Bearer", AdminHost.Token);
            using var app = host.Browser();

            var response = await app.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Empty(hub.Calls);
        }
    }
}
