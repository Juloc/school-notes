using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Frontend.Admin;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Deleting a person never leaves notes behind (ARCHITECTURE 10.3, PLAN-1.0 A5). Ada is the administrator, Bea and Cleo are members with notes of their own.
    public sealed class PersonDeleteTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "junotes-persondelete-" + Guid.NewGuid().ToString("N"));

        public PersonDeleteTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private static HttpRequestMessage Change(HttpMethod method, string path, string? json = null)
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

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex fake) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public TestDatabase Database { get; } = database;

            public Guid Ada { get; set; }

            public HttpClient AdaClient { get; set; } = null!;

            public Guid Bea { get; set; }

            public HttpClient BeaClient { get; set; } = null!;

            public Guid Cleo { get; set; }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                fake.Dispose();
                await Database.DisposeAsync();
            }

            // A notebook with a page and a stroke, owned by the person; returns the notebook id.
            public async Task<Guid> NotebookAsync(Guid owner)
            {
                var notebook = Guid.NewGuid();
                var page = Guid.NewGuid();
                await RowAsync("notebook", notebook, null, owner);
                await RowAsync("page", page, notebook, owner);
                await RowAsync("stroke", Guid.NewGuid(), page, owner);
                return notebook;
            }

            public async Task RowAsync(string kind, Guid id, Guid? parent, Guid owner, bool deleted = false)
            {
                await using var command = Database.Data.CreateCommand("insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id) values ($1, $2, $3, $4::jsonb, $5, nextval('change_seq'), $6)");
                command.Parameters.AddWithValue(kind);
                command.Parameters.AddWithValue(id);
                command.Parameters.AddWithValue((object?)parent ?? DBNull.Value);
                command.Parameters.AddWithValue(deleted ? DBNull.Value : "{}");
                command.Parameters.AddWithValue(deleted);
                command.Parameters.AddWithValue(owner);
                await command.ExecuteNonQueryAsync();
            }

            public async Task<Guid> FileAsync(Guid owner)
            {
                var id = Guid.NewGuid();
                var folder = Path.Combine(Host.BackupDirectory, "assets");
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, id.ToString("N")), "%PDF-1.7");
                await using var command = Database.Data.CreateCommand("insert into assets (id, owner_id) values ($1, $2)");
                command.Parameters.AddWithValue(id);
                command.Parameters.AddWithValue(owner);
                await command.ExecuteNonQueryAsync();
                return id;
            }

            public bool FileOnDisk(Guid id) => File.Exists(Path.Combine(Host.BackupDirectory, "assets", id.ToString("N")));

            public async Task<string> DeviceAsync(Guid person)
            {
                var store = Host.Services.GetRequiredService<DeviceStore>();
                var (code, _) = await store.NewCodeAsync(person, default);
                return (await store.RedeemAsync(code, "iPad", "198.51.100.1", default))!.Token;
            }

            public async Task<long> CountAsync(string sql)
            {
                await using var command = Database.Data.CreateCommand(sql);
                return (long)(await command.ExecuteScalarAsync())!;
            }
        }

        private async Task<Scene> StartAsync(bool backupWorks = true)
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var pgDump = Path.Combine(_folder, "pg_dump");
            await File.WriteAllTextAsync(pgDump, backupWorks ? "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'dump' > \"${a#--file=}\";; esac; done\n" : "#!/bin/sh\nexit 3\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(pgDump, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var scene = new Scene(new AdminHost(database, fake.Executable) { PgDump = pgDump }, database, fake);
            (scene.Ada, scene.AdaClient) = await scene.Host.SignedInPersonAsync();
            (scene.Bea, scene.BeaClient) = await scene.Host.SignedInPersonAsync("member");
            (scene.Cleo, _) = await scene.Host.SignedInPersonAsync("member");
            return scene;
        }

        [RequiresDatabaseFact]
        public async Task A_person_with_notes_files_or_devices_is_not_deleted_in_any_spelling_and_one_without_is()
        {
            await using var scene = await StartAsync();
            await scene.NotebookAsync(scene.Bea);

            foreach (var path in new[] { $"/api/people/{scene.Bea}", $"/API/People/{scene.Bea}", $"/api/people/{scene.Bea}/", $"/api/people/{scene.Bea.ToString().ToUpperInvariant()}" })
            {
                var refused = await scene.AdaClient.SendAsync(Change(HttpMethod.Delete, path));
                Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
                Assert.Equal("person.has_notes", (await ReadAsync(refused)).GetProperty("error").GetString());
            }

            Assert.Equal(1, await scene.CountAsync($"select count(*) from users where id = '{scene.Bea}'"));

            // Only a file, or only a device, is just as much in the way.
            var dana = (await scene.Host.SignedInPersonAsync("member")).UserId;
            await scene.FileAsync(dana);
            Assert.Equal(HttpStatusCode.Conflict, (await scene.AdaClient.SendAsync(Change(HttpMethod.Delete, $"/api/people/{dana}"))).StatusCode);
            var emil = (await scene.Host.SignedInPersonAsync("member")).UserId;
            await scene.DeviceAsync(emil);
            Assert.Equal(HttpStatusCode.Conflict, (await scene.AdaClient.SendAsync(Change(HttpMethod.Delete, $"/api/people/{emil}"))).StatusCode);

            // Cleo has nothing: the base deletes her as before.
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaClient.SendAsync(Change(HttpMethod.Delete, $"/api/people/{scene.Cleo}"))).StatusCode);
            Assert.Equal(0, await scene.CountAsync($"select count(*) from users where id = '{scene.Cleo}'"));
        }

        [RequiresDatabaseFact]
        public async Task A_member_learns_nothing_about_the_notes_of_another_person()
        {
            await using var scene = await StartAsync();
            await scene.NotebookAsync(scene.Cleo);

            // The guard of the base answers first: the same 403 for a person with notes and one without.
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Change(HttpMethod.Delete, $"/api/people/{scene.Cleo}"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Change(HttpMethod.Delete, $"/api/people/{scene.Ada}"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Change(HttpMethod.Get, $"/api/web/v1/admin/people/{scene.Cleo}/notes"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Change(HttpMethod.Post, $"/api/web/v1/admin/people/{scene.Cleo}/notes/purge", """{"rows":3,"files":0}"""))).StatusCode);
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Cleo}'"));
        }

        [RequiresDatabaseFact]
        public async Task Deleting_the_notes_of_one_person_for_good_takes_hers_and_nothing_of_anybody_else_then_she_can_be_deleted()
        {
            await using var scene = await StartAsync();
            var notebook = await scene.NotebookAsync(scene.Bea);
            await scene.RowAsync("stroke", Guid.NewGuid(), null, scene.Bea, deleted: true);
            var beaFile = await scene.FileAsync(scene.Bea);
            var beaDevice = await scene.DeviceAsync(scene.Bea);
            await scene.NotebookAsync(scene.Cleo);
            var cleoFile = await scene.FileAsync(scene.Cleo);
            var cleoDevice = await scene.DeviceAsync(scene.Cleo);
            await using (var share = scene.Database.Data.CreateCommand("insert into shares (id, notebook_id, owner_id, recipient_id) values ($1, $2, $3, $4)"))
            {
                share.Parameters.AddWithValue(Guid.NewGuid());
                share.Parameters.AddWithValue(notebook);
                share.Parameters.AddWithValue(scene.Bea);
                share.Parameters.AddWithValue(scene.Cleo);
                await share.ExecuteNonQueryAsync();
            }

            var counts = await ReadAsync(await scene.AdaClient.SendAsync(Change(HttpMethod.Get, $"/api/web/v1/admin/people/{scene.Bea}/notes")));
            Assert.Equal(3, counts.GetProperty("liveRows").GetInt64());
            Assert.Equal(1, counts.GetProperty("deletedRows").GetInt64());
            Assert.Equal(1, counts.GetProperty("files").GetInt64());
            Assert.Equal(1, counts.GetProperty("devices").GetInt64());
            Assert.Equal(1, counts.GetProperty("shares").GetInt64());
            Assert.Equal(1, counts.GetProperty("rows").GetProperty("page").GetInt64());

            // Numbers that are no longer true: nothing happens.
            var stale = await scene.AdaClient.SendAsync(Change(HttpMethod.Post, $"/api/web/v1/admin/people/{scene.Bea}/notes/purge", """{"rows":2,"files":1}"""));
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("person.changed", (await ReadAsync(stale)).GetProperty("error").GetString());
            Assert.Equal(4, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Bea}'"));

            var done = await scene.AdaClient.SendAsync(Change(HttpMethod.Post, $"/api/web/v1/admin/people/{scene.Bea}/notes/purge", """{"rows":3,"files":1}"""));
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);

            Assert.Equal(0, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Bea}'"));
            Assert.Equal(0, await scene.CountAsync($"select count(*) from assets where owner_id = '{scene.Bea}'"));
            // What she shared is taken back (the recipients' devices are told the notebook is gone, PLAN-1.0 H1); what was shared with her is deleted.
            Assert.Equal(0, await scene.CountAsync($"select count(*) from shares where (owner_id = '{scene.Bea}' or recipient_id = '{scene.Bea}') and revoked_at is null"));
            Assert.Equal(0, await scene.CountAsync($"select count(*) from shares where recipient_id = '{scene.Bea}'"));
            Assert.Equal(0, await scene.CountAsync($"select count(*) from shares where owner_id = '{scene.Bea}' and revoked_seq is null"));
            Assert.Equal(0, await scene.CountAsync($"select count(*) from device_tokens where person_id = '{scene.Bea}'"));
            Assert.False(scene.FileOnDisk(beaFile));
            Assert.Equal(HttpStatusCode.Unauthorized, await PullAsync(scene, beaDevice));

            // Cleo keeps all of hers.
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Cleo}'"));
            Assert.True(scene.FileOnDisk(cleoFile));
            Assert.Equal(HttpStatusCode.OK, await PullAsync(scene, cleoDevice));

            // A backup came first, and the log says who, whose and how much (no content).
            Assert.Contains(Directory.EnumerateFiles(scene.Host.BackupDirectory), file => file.Contains("manual", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, await scene.CountAsync("select count(*) from account_audit where event = 'person.notes_deleted'"));

            // Now the base may delete her.
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaClient.SendAsync(Change(HttpMethod.Delete, $"/api/people/{scene.Bea}"))).StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task Nothing_is_deleted_when_the_backup_before_fails_or_for_ones_own_notes()
        {
            await using var scene = await StartAsync(backupWorks: false);
            await scene.NotebookAsync(scene.Bea);
            await scene.NotebookAsync(scene.Ada);

            var failed = await scene.AdaClient.SendAsync(Change(HttpMethod.Post, $"/api/web/v1/admin/people/{scene.Bea}/notes/purge", """{"rows":3,"files":0}"""));
            Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
            Assert.Equal("backup.failed", (await ReadAsync(failed)).GetProperty("error").GetString());
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Bea}'"));

            var self = await scene.AdaClient.SendAsync(Change(HttpMethod.Post, $"/api/web/v1/admin/people/{scene.Ada}/notes/purge", """{"rows":3,"files":0}"""));
            Assert.Equal("person.self", (await ReadAsync(self)).GetProperty("error").GetString());
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Ada}'"));

            Assert.Equal(HttpStatusCode.NotFound, (await scene.AdaClient.SendAsync(Change(HttpMethod.Get, $"/api/web/v1/admin/people/{Guid.NewGuid()}/notes"))).StatusCode);
        }

        // No way of the base removes a person past the guard: the only endpoint that deletes a person is the one the guard watches, and the base removes rows of users in
        // exactly two places: that one, and the leftovers of an unfinished first setup (never confirmed, so never signed in, so no notes).
        [RequiresDatabaseFact]
        public async Task The_guard_watches_the_only_way_of_the_base_that_deletes_a_person()
        {
            await using var scene = await StartAsync();
            var endpoints = scene.Host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(endpoint => endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods.Contains("DELETE") == true)
                .Select(endpoint => endpoint.RoutePattern.RawText!)
                .Where(pattern => pattern.StartsWith("/api/people", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.Equal([PersonDeleteGuard.Pattern], endpoints);

            var baseSource = Path.Combine(RepositoryRoot(), "base", "src");
            var deletes = Directory.EnumerateFiles(baseSource, "*.cs", SearchOption.AllDirectories)
                .SelectMany(file => File.ReadAllLines(file).Select(line => (File: Path.GetFileName(file), Line: line)))
                .Where(item => item.Line.Contains("delete from users", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.Equal(2, deletes.Count);
            Assert.All(deletes, item => Assert.Equal("UserStore.cs", item.File));
            Assert.Single(deletes, item => item.Line.Contains("where id = $1", StringComparison.Ordinal));
            Assert.Single(deletes, item => item.Line.Contains("not totp_confirmed", StringComparison.Ordinal));

            var callers = Directory.EnumerateFiles(baseSource, "*.cs", SearchOption.AllDirectories)
                .Where(file => File.ReadAllText(file).Contains("users.DeleteAsync(", StringComparison.Ordinal))
                .Select(Path.GetFileName)
                .ToList();
            Assert.Equal(["PeopleService.cs"], callers);
        }

        private static async Task<HttpStatusCode> PullAsync(Scene scene, string token)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/sync/pull", UriKind.Relative));
            request.Headers.Authorization = new("Bearer", token);
            return (await scene.Host.Browser().SendAsync(request)).StatusCode;
        }

        private static string RepositoryRoot()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "JuNotes.slnx")))
            {
                folder = folder.Parent;
            }

            return folder?.FullName ?? throw new InvalidOperationException("The repository was not found.");
        }
    }
}
