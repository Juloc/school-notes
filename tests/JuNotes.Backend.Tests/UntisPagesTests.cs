using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Base.Core;
using JuNotes.Backend.School;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JuNotes.Backend.Tests
{
    // The settings page "Stundenplan", the start page and /api/v1/school/calendar against the stand-in, with two people; and the delete of a person. Ada is the administrator (the person of the shared token),
    // Bea a member.
    public sealed class UntisPagesTests
    {
        private sealed class Scene : IAsyncDisposable
        {
            private readonly FakeCodex _fake;

            private Scene(AdminHost host, TestDatabase database, FakeCodex fake, FakeUntisServer server)
            {
                Host = host;
                Database = database;
                _fake = fake;
                Server = server;
            }

            public AdminHost Host { get; }

            public TestDatabase Database { get; }

            public FakeUntisServer Server { get; }

            public Guid Ada { get; private set; }

            public HttpClient AdaClient { get; private set; } = null!;

            public Guid Bea { get; private set; }

            public HttpClient BeaClient { get; private set; } = null!;

            public static async Task<Scene> StartAsync()
            {
                var database = await TestDatabase.CreateAsync();
                var fake = new FakeCodex("exit 0");
                var server = new FakeUntisServer();
                var tomorrow = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, new SchoolOptions().Zone).DateTime).AddDays(1);
                server.Accounts["ada"] = new FakeUntisServer.Account { Subject = "Ada-Fach", Code = "AF", Days = [tomorrow, tomorrow.AddDays(1)] };
                server.Accounts["bea"] = new FakeUntisServer.Account { Subject = "Bea-Fach", Code = "BF", Days = [tomorrow] };
                var host = new AdminHost(database, fake.Executable)
                {
                    TestServices = services =>
                    {
                        services.RemoveAll<UntisClient>();
                        services.AddSingleton(new UntisClient(new HttpClient(server), TimeProvider.System));
                    },
                };
                var scene = new Scene(host, database, fake, server);
                (scene.Ada, scene.AdaClient) = await host.SignedInPersonAsync("admin");
                (scene.Bea, scene.BeaClient) = await host.SignedInPersonAsync("member");
                return scene;
            }

            public async Task<HttpResponseMessage> PostAsync(HttpClient client, Guid person, string path, params (string Name, string Value)[] fields)
            {
                await using var command = Database.Data.CreateCommand("select form_token from sessions where user_id = $1");
                command.Parameters.AddWithValue(person);
                var token = (string)(await command.ExecuteScalarAsync())!;
                var content = new FormUrlEncodedContent(fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)).Append(new("_token", token)));
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = content };
                request.Headers.Add("Origin", "http://localhost");
                return await client.SendAsync(request);
            }

            public Task<HttpResponseMessage> ConnectAsync(HttpClient client, Guid person, string code) =>
                PostAsync(client, person, "/settings/timetable", ("_form", "connect"), ("action", "connect"), ("code", code));

            public static Task<string> PageAsync(HttpClient client, string path = "/settings/timetable") => client.GetStringAsync(new Uri(path, UriKind.Relative));

            public async Task<string> DeviceAsync(Guid person)
            {
                var store = Host.Services.GetRequiredService<DeviceStore>();
                var (code, _) = await store.NewCodeAsync(person, default);
                return (await store.RedeemAsync(code, "iPad", "198.51.100.1", default))!.Token;
            }

            public async Task<string> CalendarAsync(string token)
            {
                var client = Host.Browser();
                client.DefaultRequestHeaders.Authorization = new("Bearer", token);
                var response = await client.GetAsync(new Uri("/api/v1/school/calendar", UriKind.Relative));
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return await response.Content.ReadAsStringAsync();
            }

            public async Task<long> RowsOfAsync(Guid owner)
            {
                await using var command = Database.Data.CreateCommand(
                    "select (select count(*) from untis_connections where owner_id = $1) + (select count(*) from calendar_events where owner_id = $1) + (select count(*) from untis_homework where owner_id = $1) "
                    + "+ (select count(*) from untis_exams where owner_id = $1) + (select count(*) from untis_messages where owner_id = $1)");
                command.Parameters.AddWithValue(owner);
                return (long)(await command.ExecuteScalarAsync())!;
            }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                _fake.Dispose();
                await Database.DisposeAsync();
            }
        }

        [RequiresDatabaseFact]
        public async Task A_person_connects_by_the_text_of_the_code_and_only_they_see_the_timetable_and_the_key_appears_nowhere()
        {
            await using var scene = await Scene.StartAsync();
            var empty = await Scene.PageAsync(scene.BeaClient);
            Assert.Contains("Den Code finden", empty, StringComparison.Ordinal);
            Assert.Contains("name=\"code\"", empty, StringComparison.Ordinal);
            var start = await Scene.PageAsync(scene.BeaClient, "/");
            Assert.Contains("href=\"/settings/timetable\"", start, StringComparison.Ordinal);
            // and the settings, the way back of the page, list it
            Assert.Contains("href=\"/settings/timetable\"", await Scene.PageAsync(scene.BeaClient, "/settings"), StringComparison.Ordinal);

            // a text that is no code is answered at the form, without asking the service and without writing it back
            var wrong = await scene.ConnectAsync(scene.AdaClient, scene.Ada, "untis://setschool?url=example.com&school=s&user=ada&key=" + FakeUntisServer.Key);
            var wrongPage = await wrong.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
            Assert.Contains("nicht zu webuntis.com", wrongPage, StringComparison.Ordinal);
            Assert.DoesNotContain(FakeUntisServer.Key, wrongPage, StringComparison.Ordinal);
            Assert.Empty(scene.Server.Calls);

            var connected = await scene.ConnectAsync(scene.AdaClient, scene.Ada, FakeUntisServer.Qr("ada"));
            Assert.Equal(HttpStatusCode.SeeOther, connected.StatusCode);
            var page = await Scene.PageAsync(scene.AdaClient);
            Assert.Contains("Verbunden seit", page, StringComparison.Ordinal);
            Assert.Contains("Test School", page, StringComparison.Ordinal);
            Assert.Contains("value=\"fetch\"", page, StringComparison.Ordinal);
            Assert.DoesNotContain(FakeUntisServer.Key, page, StringComparison.Ordinal);
            Assert.Contains("Ada-Fach", await Scene.PageAsync(scene.AdaClient, "/"), StringComparison.Ordinal);

            // Bea sees nothing of it: not on the page, not on the start page
            Assert.DoesNotContain("Test School", await Scene.PageAsync(scene.BeaClient), StringComparison.Ordinal);
            Assert.DoesNotContain("Ada-Fach", await Scene.PageAsync(scene.BeaClient, "/"), StringComparison.Ordinal);

            // and connects her own, which Ada (an administrator) does not see
            Assert.Equal(HttpStatusCode.SeeOther, (await scene.ConnectAsync(scene.BeaClient, scene.Bea, FakeUntisServer.Qr("bea"))).StatusCode);
            var ada = await scene.DeviceAsync(scene.Ada);
            var bea = await scene.DeviceAsync(scene.Bea);
            var ofAda = await scene.CalendarAsync(ada);
            var ofBea = await scene.CalendarAsync(bea);
            Assert.Contains("Ada-Fach", ofAda, StringComparison.Ordinal);
            Assert.DoesNotContain("Bea-Fach", ofAda, StringComparison.Ordinal);
            Assert.Contains("Bea-Fach", ofBea, StringComparison.Ordinal);
            Assert.DoesNotContain("Ada-Fach", ofBea, StringComparison.Ordinal);
            Assert.DoesNotContain("Ada-Fach", await Scene.PageAsync(scene.BeaClient, "/"), StringComparison.Ordinal);
            Assert.Equal("BF", JsonDocument.Parse(ofBea).RootElement[0].GetProperty("code").GetString());
            // the shared token is Ada's
            Assert.Contains("Ada-Fach", await scene.CalendarAsync(AdminHost.Token), StringComparison.Ordinal);

            foreach (var answer in new[] { ofAda, ofBea, await scene.CalendarAsync(AdminHost.Token) })
            {
                Assert.DoesNotContain(FakeUntisServer.Key, answer, StringComparison.Ordinal);
                Assert.DoesNotContain("Geheimname", answer, StringComparison.Ordinal);
            }

            // nor in the person's export
            var export = await scene.AdaClient.GetByteArrayAsync(new Uri("/files/export", UriKind.Relative));
            using var zip = new ZipArchive(new MemoryStream(export), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                Assert.DoesNotContain(FakeUntisServer.Key, await reader.ReadToEndAsync(), StringComparison.Ordinal);
            }
        }

        [RequiresDatabaseFact]
        public async Task A_refused_key_is_said_in_words_and_Trennen_asks_and_deletes_everything()
        {
            await using var scene = await Scene.StartAsync();
            scene.Server.Accounts["ada"].Error = -8504;
            var refused = await scene.ConnectAsync(scene.AdaClient, scene.Ada, FakeUntisServer.Qr("ada"));
            var said = await refused.Content.ReadAsStringAsync();
            Assert.Contains("Untis hat den Schlüssel abgelehnt", said, StringComparison.Ordinal);
            Assert.DoesNotContain(FakeUntisServer.Key, said, StringComparison.Ordinal);
            Assert.DoesNotContain("refused for", said, StringComparison.Ordinal);
            Assert.Equal(0, await scene.RowsOfAsync(scene.Ada));

            scene.Server.Accounts["ada"].Error = 0;
            Assert.Equal(HttpStatusCode.SeeOther, (await scene.ConnectAsync(scene.AdaClient, scene.Ada, FakeUntisServer.Qr("ada"))).StatusCode);
            // a fetch a moment later is refused in words
            var soon = await scene.PostAsync(scene.AdaClient, scene.Ada, "/settings/timetable", ("_form", "fetch"), ("action", "fetch"));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, soon.StatusCode);
            Assert.Contains("Gerade erst geholt", await soon.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            var question = await Scene.PageAsync(scene.AdaClient, "/settings/timetable/disconnect");
            Assert.Contains("Stundenplan trennen?", question, StringComparison.Ordinal);
            // Bea pressing the same button deletes nothing of Ada's
            Assert.Equal(HttpStatusCode.SeeOther, (await scene.PostAsync(scene.BeaClient, scene.Bea, "/settings/timetable/disconnect")).StatusCode);
            Assert.NotEqual(0, await scene.RowsOfAsync(scene.Ada));
            Assert.Equal(HttpStatusCode.SeeOther, (await scene.PostAsync(scene.AdaClient, scene.Ada, "/settings/timetable/disconnect")).StatusCode);
            Assert.Equal(0, await scene.RowsOfAsync(scene.Ada));
            Assert.Contains("name=\"code\"", await Scene.PageAsync(scene.AdaClient), StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task Deleting_a_person_deletes_their_connection_and_their_lessons()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ConnectAsync(scene.BeaClient, scene.Bea, FakeUntisServer.Qr("bea"));
            await scene.ConnectAsync(scene.AdaClient, scene.Ada, FakeUntisServer.Qr("ada"));
            Assert.NotEqual(0, await scene.RowsOfAsync(scene.Bea));

            await scene.PostAsync(scene.AdaClient, scene.Ada, $"/people/{scene.Bea}/delete", ("_confirms", "people.delete"));

            await using var people = scene.Database.Data.CreateCommand($"select count(*) from users where id = '{scene.Bea}'");
            Assert.Equal(0L, await people.ExecuteScalarAsync());
            Assert.Equal(0, await scene.RowsOfAsync(scene.Bea));
            Assert.NotEqual(0, await scene.RowsOfAsync(scene.Ada));
        }
    }
}
