using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using JuNotes.Backend.Backup;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace JuNotes.Backend.Tests
{
    // The settings page of the backups (PLAN-1.0 A7): the NAS folder, the passphrase and Google Drive, set in the administration instead of the environment.
    // Ada is the administrator, Bea a member. Google is a stand-in; nothing here talks to the real service.
    public sealed class BackupSettingsTests : IDisposable
    {
        private const string Passphrase = "lange-test-passphrase-1";
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "junotes-backupsettings-" + Guid.NewGuid().ToString("N"));

        public BackupSettingsTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        // Answers as Google would: the token endpoint checks the PKCE verifier against the challenge of the sign-in it saw.
        private sealed class FakeGoogle : HttpMessageHandler
        {
            public string? Challenge { get; set; }

            public List<string> Calls { get; } = [];

            // Google not answering in time: what HttpClient throws when its own timeout runs out.
            public bool TimesOut { get; set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (TimesOut)
                {
                    throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
                }

                var url = request.RequestUri!.ToString();
                var form = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                Calls.Add(request.Method + " " + url);
                if (url.StartsWith("https://google.test/token", StringComparison.Ordinal))
                {
                    var values = HttpUtility.ParseQueryString(form);
                    if (values["grant_type"] == "authorization_code")
                    {
                        var verifier = values["code_verifier"] ?? "";
                        var expected = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                        return values["code"] == "good-code" && expected == Challenge && values["client_secret"] == "client-secret-of-the-test"
                            ? Json("""{"access_token":"a","refresh_token":"refresh-of-the-test","expires_in":3600}""")
                            : new HttpResponseMessage(HttpStatusCode.BadRequest);
                    }

                    return values["refresh_token"] == "refresh-of-the-test" ? Json("""{"access_token":"a","expires_in":3600}""") : new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                if (url.StartsWith("https://google.test/files", StringComparison.Ordinal))
                {
                    return Json("""{"id":"folder-of-the-test"}""");
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex fake, FakeGoogle google) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public TestDatabase Database { get; } = database;

            public FakeGoogle Google { get; } = google;

            public TestSecondFactor Factor { get; } = new(database.Data);

            public Guid Ada { get; set; }

            public HttpClient AdaClient { get; set; } = null!;

            public HttpClient BeaClient { get; set; } = null!;

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                fake.Dispose();
                await Database.DisposeAsync();
            }

            public Task<HttpResponseMessage> SaveAsync(string json) => AdaClient.SendAsync(Admin(HttpMethod.Put, "/backups/settings", json));

            public async Task<string> SettingsTextAsync()
            {
                await using var command = Database.Data.CreateCommand("select coalesce(string_agg(key || '=' || value::text, ';'), '') from instance_settings where key like 'notes.backup.%'");
                return (string)(await command.ExecuteScalarAsync())!;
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

        private async Task<Scene> StartAsync(Dictionary<string, string>? environment = null, string? pgDump = null)
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var google = new FakeGoogle();
            var dump = pgDump;
            if (dump is null)
            {
                dump = Path.Combine(_folder, "pg_dump");
                await File.WriteAllTextAsync(dump, "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'dump' > \"${a#--file=}\";; esac; done\n");
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(dump, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            var host = new AdminHost(database, fake.Executable)
            {
                PgDump = dump,
                Settings = environment ?? [],
                TestServices = services =>
                {
                    services.AddSingleton(new GoogleEndpoints("https://google.test/auth", "https://google.test/token", "https://google.test/files", "https://google.test/revoke"));
                    services.AddSingleton(provider => new GoogleDriveAuth(new HttpClient(google), provider.GetRequiredService<GoogleEndpoints>()));
                },
            };
            var scene = new Scene(host, database, fake, google);
            (scene.Ada, scene.AdaClient) = await host.SignedInPersonAsync();
            (_, scene.BeaClient) = await host.SignedInPersonAsync("member");
            return scene;
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Only_an_administrator_with_a_fresh_second_factor_changes_where_backups_go_and_no_secret_comes_back()
        {
            await using var scene = await StartAsync();
            var nas = Directory.CreateDirectory(Path.Combine(_folder, "nas")).FullName;

            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Admin(HttpMethod.Put, "/backups/settings", $$"""{"nasPath":"{{nas}}"}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Admin(HttpMethod.Post, "/backups/drive/connect", "{}"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.BeaClient.SendAsync(Admin(HttpMethod.Delete, "/backups/drive"))).StatusCode);

            // Without the code, or with a wrong one: nothing changes.
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.SaveAsync($$"""{"nasPath":"{{nas}}","passphrase":"{{Passphrase}}"}""")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.SaveAsync($$"""{"code":"000000","nasPath":"{{nas}}","passphrase":"{{Passphrase}}"}""")).StatusCode);
            Assert.Equal("", await scene.SettingsTextAsync());

            var saved = await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","nasPath":"{{nas}}","passphrase":"{{Passphrase}}","driveClientId":"client-id","driveClientSecret":"client-secret-of-the-test"}""");
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

            var view = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            Assert.Equal(nas, view.GetProperty("nas").GetProperty("path").GetString());
            Assert.True(view.GetProperty("passphrase").GetProperty("set").GetBoolean());
            Assert.True(view.GetProperty("drive").GetProperty("secretSet").GetBoolean());
            Assert.EndsWith("/api/backup-drive/callback", view.GetProperty("drive").GetProperty("redirectUri").GetString(), StringComparison.Ordinal);
            var text = view.GetRawText() + await scene.SettingsTextAsync();
            Assert.DoesNotContain(Passphrase, text, StringComparison.Ordinal);
            Assert.DoesNotContain("client-secret-of-the-test", text, StringComparison.Ordinal);
            Assert.Equal(1, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.settings_changed'"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task The_NAS_folder_must_exist_and_must_not_be_the_servers_own_and_the_passphrase_must_be_long()
        {
            await using var scene = await StartAsync();
            foreach (var (body, error) in new[]
            {
                ("""{"nasPath":"relativ/ordner"}""", "backup.nas_missing"),
                ($$"""{"nasPath":"{{Path.Combine(_folder, "gibt-es-nicht")}}"}""", "backup.nas_missing"),
                ($$"""{"nasPath":"{{scene.Host.BackupDirectory}}"}""", "backup.nas_own"),
                ("""{"passphrase":"kurz"}""", "backup.passphrase_short"),
            })
            {
                Directory.CreateDirectory(scene.Host.BackupDirectory);
                var json = body.Insert(1, $$"""
                    "code":"{{scene.Factor.Next(scene.Ada)}}",
                    """);
                var refused = await scene.SaveAsync(json);
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Equal(error, (await ReadAsync(refused)).GetProperty("error").GetString());
            }

            Assert.Equal("", await scene.SettingsTextAsync());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task The_page_wins_over_the_environment_and_a_backup_goes_where_the_page_says_encrypted_with_its_passphrase()
        {
            var fromEnvironment = Directory.CreateDirectory(Path.Combine(_folder, "env-nas")).FullName;
            await using var scene = await StartAsync(new() { ["Backup:CopyTo"] = fromEnvironment });
            var view = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            Assert.Equal("environment", view.GetProperty("nas").GetProperty("source").GetString());

            var nas = Directory.CreateDirectory(Path.Combine(_folder, "nas")).FullName;
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","nasPath":"{{nas}}","passphrase":"{{Passphrase}}"}""")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/run"))).StatusCode);

            Assert.Empty(Directory.GetFiles(fromEnvironment));
            var copy = Assert.Single(Directory.GetFiles(nas), file => file.EndsWith(".dump.enc", StringComparison.Ordinal));
            var plain = Path.Combine(_folder, "plain.dump");
            await BackupCrypto.DecryptAsync(copy, plain, Passphrase, CancellationToken.None);
            Assert.Equal("dump", await File.ReadAllTextAsync(plain));

            // The last result of each place is kept and shown.
            var after = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            var result = Assert.Single(after.GetProperty("results").EnumerateArray());
            Assert.True(result.GetProperty("ok").GetBoolean());

            // An empty folder turns the copies off, also against the environment.
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","nasPath":""}""")).StatusCode);
            var off = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups")));
            Assert.Empty(off.GetProperty("destinations").EnumerateArray());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Without_a_readable_passphrase_no_copy_leaves_the_server_and_the_page_and_the_security_log_say_so()
        {
            await using var scene = await StartAsync();
            var nas = Directory.CreateDirectory(Path.Combine(_folder, "nas")).FullName;

            // No passphrase at all: the backup here is made, nothing goes to the NAS.
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","nasPath":"{{nas}}"}""")).StatusCode);
            Assert.Equal(BackupMirror.NoPassphrase, (await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")))).GetProperty("held").GetString());
            Assert.Equal(HttpStatusCode.OK, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/run"))).StatusCode);
            Assert.Empty(Directory.GetFiles(nas));
            Assert.Contains(Directory.GetFiles(scene.Host.BackupDirectory), file => file.EndsWith(".dump", StringComparison.Ordinal));
            var result = Assert.Single((await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")))).GetProperty("results").EnumerateArray());
            Assert.False(result.GetProperty("ok").GetBoolean());
            Assert.Equal(BackupMirror.NoPassphrase, result.GetProperty("error").GetString());
            Assert.Equal(1, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.copies_held'"));

            // A passphrase that is stored but cannot be read any more (as after the key of the server was replaced): still nothing leaves, never unencrypted.
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","passphrase":"{{Passphrase}}"}""")).StatusCode);
            await using (var broken = scene.Database.Data.CreateCommand("update instance_settings set value = to_jsonb($1::text) where key = 'notes.backup.passphrase'"))
            {
                broken.Parameters.AddWithValue(Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
                Assert.Equal(1, await broken.ExecuteNonQueryAsync());
            }

            var view = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            Assert.Equal(BackupMirror.PassphraseUnreadable, view.GetProperty("held").GetString());
            Assert.False(view.GetProperty("passphrase").GetProperty("set").GetBoolean());
            Assert.Equal(HttpStatusCode.OK, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/run"))).StatusCode);
            Assert.Empty(Directory.GetFiles(nas));
            Assert.Equal(2, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.copies_held'"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Saving_one_field_leaves_the_NAS_and_Drive_of_the_environment_where_they_are()
        {
            var notMounted = Path.Combine(_folder, "nicht-eingehaengt");
            await using var scene = await StartAsync(new()
            {
                ["Backup:CopyTo"] = notMounted,
                ["Backup:Drive:ClientId"] = "env-client",
                ["Backup:Drive:ClientSecret"] = "env-secret",
                ["Backup:Drive:RefreshToken"] = "env-refresh",
                ["Backup:Drive:FolderId"] = "env-folder",
            });
            var before = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            Assert.Equal("environment", before.GetProperty("nas").GetProperty("source").GetString());
            Assert.Equal("environment", before.GetProperty("drive").GetProperty("source").GetString());

            // What the page shows from the environment comes back with the passphrase (as an older page sent it): only the passphrase changes.
            var saved = await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","nasPath":"{{notMounted}}","passphrase":"{{Passphrase}}","driveClientId":"env-client"}""");
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

            var after = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            Assert.Equal("environment", after.GetProperty("nas").GetProperty("source").GetString());
            Assert.Equal(notMounted, after.GetProperty("nas").GetProperty("path").GetString());
            Assert.Equal("environment", after.GetProperty("drive").GetProperty("source").GetString());
            Assert.True(after.GetProperty("drive").GetProperty("connected").GetBoolean());
            Assert.Equal("settings", after.GetProperty("passphrase").GetProperty("source").GetString());
            var text = await scene.SettingsTextAsync();
            Assert.DoesNotContain(JuNotes.Frontend.Admin.BackupSettings.NasKey, text, StringComparison.Ordinal);
            Assert.DoesNotContain(JuNotes.Frontend.Admin.BackupSettings.ClientIdKey, text, StringComparison.Ordinal);
            Assert.Equal(1, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.settings_changed' and detail = 'passphrase'"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Connecting_Google_Drive_takes_the_way_back_only_once_in_the_same_browser_and_keeps_only_an_encrypted_token()
        {
            await using var scene = await StartAsync();
            Assert.Equal(HttpStatusCode.Conflict, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/drive/connect", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}"}"""))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","driveClientId":"client-id","driveClientSecret":"client-secret-of-the-test"}""")).StatusCode);

            var started = await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/drive/connect", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}"}"""));
            Assert.Equal(HttpStatusCode.OK, started.StatusCode);
            var url = new Uri((await ReadAsync(started)).GetProperty("url").GetString()!);
            var query = HttpUtility.ParseQueryString(url.Query);
            Assert.Equal("https://www.googleapis.com/auth/drive.file", query["scope"]);
            Assert.Equal("S256", query["code_challenge_method"]);
            scene.Google.Challenge = query["code_challenge"];
            var state = query["state"]!;
            var cookie = started.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("notes_drive_flow=", StringComparison.Ordinal));
            Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);

            // Another browser (no cookie) or a wrong state: nothing happens, and that sign-in stays usable for its own browser.
            Assert.Contains("drive/failed", await CallbackAsync(scene, state, cookie: null));
            Assert.Contains("drive/failed", await CallbackAsync(scene, "falscher-state", cookie: "notes_drive_flow=falscher-state"));
            Assert.DoesNotContain(scene.Google.Calls, call => call.Contains("/token", StringComparison.Ordinal));

            Assert.Contains("drive/connected", await CallbackAsync(scene, state, cookie: $"notes_drive_flow={state}"));
            // Once only.
            Assert.Contains("drive/failed", await CallbackAsync(scene, state, cookie: $"notes_drive_flow={state}"));

            var view = await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")));
            Assert.True(view.GetProperty("drive").GetProperty("connected").GetBoolean());
            Assert.DoesNotContain("refresh-of-the-test", view.GetRawText() + await scene.SettingsTextAsync(), StringComparison.Ordinal);
            Assert.Contains("Google Drive", (await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups")))).GetProperty("destinations").GetRawText(), StringComparison.Ordinal);
            Assert.Equal(1, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.drive_connected'"));

            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Delete, "/backups/drive"))).StatusCode);
            Assert.Contains(scene.Google.Calls, call => call.Contains("/revoke", StringComparison.Ordinal));
            Assert.False((await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")))).GetProperty("drive").GetProperty("connected").GetBoolean());
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task When_Google_does_not_answer_in_time_the_browser_sees_the_failed_page_and_the_security_log_has_the_entry()
        {
            await using var scene = await StartAsync();
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","driveClientId":"client-id","driveClientSecret":"client-secret-of-the-test"}""")).StatusCode);

            async Task<string> StartAndComeBackAsync()
            {
                var started = await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/drive/connect", $$"""{"code":"{{scene.Factor.Next(scene.Ada)}}"}"""));
                var query = HttpUtility.ParseQueryString(new Uri((await ReadAsync(started)).GetProperty("url").GetString()!).Query);
                scene.Google.Challenge = query["code_challenge"];
                return await CallbackAsync(scene, query["state"]!, cookie: $"notes_drive_flow={query["state"]}");
            }

            scene.Google.TimesOut = true;
            Assert.Contains("drive/failed", await StartAndComeBackAsync());
            Assert.Equal(1, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.drive_connect_failed'"));

            scene.Google.TimesOut = false;
            Assert.Contains("drive/connected", await StartAndComeBackAsync());

            // Disconnecting while Google does not answer: the access is forgotten here all the same, and the log says so.
            scene.Google.TimesOut = true;
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Delete, "/backups/drive"))).StatusCode);
            Assert.False((await ReadAsync(await scene.AdaClient.SendAsync(Admin(HttpMethod.Get, "/backups/settings")))).GetProperty("drive").GetProperty("connected").GetBoolean());
            Assert.Equal(1, await CountAsync(scene, "select count(*) from account_audit where event = 'backup.drive_disconnected'"));
        }

        // A restore from the copy the settings page set up: the encrypted copy is decrypted with the passphrase typed on the page and read back with pg_restore into an
        // empty database, and the notes are there. Needs pg_dump and pg_restore of the server's version (in the CI; on a machine with an older one it fails there).
        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task A_copy_made_with_the_settings_of_the_page_restores_into_an_empty_database()
        {
            await using var scene = await StartAsync(pgDump: PostgresTools.PgDump);
            await using (var row = scene.Database.Data.CreateCommand("insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id) values ('notebook', '00000000-0000-0000-0000-0000000000b1', null, '{\"title\":\"Wiederhergestellt\"}', false, nextval('change_seq'), $1)"))
            {
                row.Parameters.AddWithValue(scene.Ada);
                await row.ExecuteNonQueryAsync();
            }

            var nas = Directory.CreateDirectory(Path.Combine(_folder, "nas")).FullName;
            Assert.Equal(HttpStatusCode.NoContent, (await scene.SaveAsync($$"""{"code":"{{scene.Factor.Next(scene.Ada)}}","nasPath":"{{nas}}","passphrase":"{{Passphrase}}"}""")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.AdaClient.SendAsync(Admin(HttpMethod.Post, "/backups/run"))).StatusCode);

            var copy = Assert.Single(Directory.GetFiles(nas), file => file.EndsWith(".dump.enc", StringComparison.Ordinal));
            var plain = Path.Combine(_folder, "restore.dump");
            await BackupCrypto.DecryptAsync(copy, plain, Passphrase, CancellationToken.None);

            await using var target = await TestDatabase.CreateAsync();
            var connection = new NpgsqlConnectionStringBuilder(target.ConnectionString);
            var start = new System.Diagnostics.ProcessStartInfo(PostgresTools.PgRestore) { RedirectStandardError = true };
            foreach (var argument in new[] { "--no-owner", "--no-privileges", "--clean", "--if-exists", $"--host={connection.Host}", $"--port={connection.Port}", $"--username={connection.Username}", $"--dbname={connection.Database}", plain })
            {
                start.ArgumentList.Add(argument);
            }

            start.Environment["PGPASSWORD"] = connection.Password;
            using var process = System.Diagnostics.Process.Start(start)!;
            var errors = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, errors);
            await using var check = target.Data.CreateCommand("select payload->>'title' from entities where id = '00000000-0000-0000-0000-0000000000b1'");
            Assert.Equal("Wiederhergestellt", await check.ExecuteScalarAsync());
        }

        private static async Task<string> CallbackAsync(Scene scene, string state, string? cookie)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/backup-drive/callback?code=good-code&state={Uri.EscapeDataString(state)}", UriKind.Relative));
            if (cookie is not null)
            {
                request.Headers.Add("Cookie", cookie.Split(';')[0]);
            }

            var response = await scene.Host.Browser().SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        private static async Task<long> CountAsync(Scene scene, string sql)
        {
            await using var command = scene.Database.Data.CreateCommand(sql);
            return (long)(await command.ExecuteScalarAsync())!;
        }
    }
}
