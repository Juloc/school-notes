using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Deleting a person never leaves notes behind (ARCHITECTURE 10.3, PLAN-1.0 A5). Ada is the administrator, Bea and Cleo are members with notes of their own.
    public sealed class PersonDeleteTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "junotes-persondelete-" + Guid.NewGuid().ToString("N"));

        public PersonDeleteTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, recursive: true);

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

            // The session of a person as the page's own form needs it: the form token.
            public async Task<string> FormTokenAsync(Guid person)
            {
                await using var command = Database.Data.CreateCommand("select form_token from sessions where user_id = $1");
                command.Parameters.AddWithValue(person);
                return (string)(await command.ExecuteScalarAsync())!;
            }

            // A form as the page's own form sends it: this origin and the token of the session of the person who signed in.
            public async Task<HttpResponseMessage> FormAsync(HttpClient client, Guid person, string path, params (string Name, string Value)[] fields)
            {
                var content = new FormUrlEncodedContent(fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)).Append(new("_token", await FormTokenAsync(person))));
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = content };
                request.Headers.Add("Origin", "http://localhost");
                return await client.SendAsync(request);
            }

            // The question "Delete anna?" answered yes: the base's own page, as the administrator presses its button (the form names the purpose, base decisions 465/762: no sign-in again, no fresh proof).
            public async Task<HttpResponseMessage> DeleteAsync(HttpClient admin, Guid administrator, Guid person)
                => await FormAsync(admin, administrator, $"/people/{person}/delete", ("_confirms", "people.delete"));

            public async Task<bool> DeviceRevokedAsync(Guid person)
            {
                await using var command = Database.Data.CreateCommand("select count(*) filter (where revoked_at is not null) = count(*) and count(*) > 0 from device_tokens where person_id = $1");
                command.Parameters.AddWithValue(person);
                return (bool)(await command.ExecuteScalarAsync())!;
            }

            public async Task<long> CountAsync(string sql)
            {
                await using var command = Database.Data.CreateCommand(sql);
                return (long)(await command.ExecuteScalarAsync())!;
            }
        }

        private async Task<Scene> StartAsync()
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var pgDump = Path.Combine(_folder, "pg_dump");
            await File.WriteAllTextAsync(pgDump, "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'dump' > \"${a#--file=}\";; esac; done\n");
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

        // STOPGAP for base BeforeDeletePerson (C-14, docs/BASE-MOVE.md): the refusal sits on the delete of a row of users (migration 0017), so every way the base deletes a person meets it.
        [RequiresDatabaseFact]
        public async Task A_person_with_notes_or_files_is_not_deleted_by_the_delete_of_the_base_and_nothing_of_hers_changes()
        {
            await using var scene = await StartAsync();
            await scene.NotebookAsync(scene.Bea);
            var beaDevice = await scene.DeviceAsync(scene.Bea);

            var refused = await scene.DeleteAsync(scene.AdaClient, scene.Ada, scene.Bea);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("person.has_notes", (await ReadAsync(refused)).GetProperty("error").GetString());
            Assert.Equal(1, await scene.CountAsync($"select count(*) from users where id = '{scene.Bea}'"));
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Bea}'"));
            // Refused as a whole: her device still works, it was not revoked half way.
            Assert.False(await scene.DeviceRevokedAsync(scene.Bea));
            Assert.Equal(HttpStatusCode.OK, await PullAsync(scene, beaDevice));

            // Only a file is just as much in the way, and so is a row that was deleted (a deleted row still has its owner).
            var dana = (await scene.Host.SignedInPersonAsync("member")).UserId;
            await scene.FileAsync(dana);
            Assert.Equal(HttpStatusCode.Conflict, (await scene.DeleteAsync(scene.AdaClient, scene.Ada, dana)).StatusCode);
            var emil = (await scene.Host.SignedInPersonAsync("member")).UserId;
            await scene.RowAsync("stroke", Guid.NewGuid(), null, emil, deleted: true);
            Assert.Equal(HttpStatusCode.Conflict, (await scene.DeleteAsync(scene.AdaClient, scene.Ada, emil)).StatusCode);
            Assert.Equal(2, await scene.CountAsync($"select count(*) from users where id in ('{dana}', '{emil}')"));
        }

        // A post that no press confirmed is answered with "Really?" on the same page (base decision 762; there is no /confirm and no kept post any more): it deletes nobody, and the press (the purpose in the form) meets the same refusal.
        [RequiresDatabaseFact]
        public async Task A_delete_without_the_press_deletes_nobody_and_the_press_meets_the_same_refusal_and_a_person_without_notes_is_deleted_by_it()
        {
            await using var scene = await StartAsync();
            await scene.NotebookAsync(scene.Bea);
            var cleo = (await scene.Host.SignedInPersonAsync("member")).UserId;

            // Without the purpose of the button the base asks "Really?" (200) and nothing is deleted, with notes or without.
            var asked = await scene.FormAsync(scene.AdaClient, scene.Ada, $"/people/{scene.Bea}/delete");
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            var askedCleo = await scene.FormAsync(scene.AdaClient, scene.Ada, $"/people/{cleo}/delete");
            Assert.Equal(HttpStatusCode.OK, askedCleo.StatusCode);
            // The press of another step does not confirm this one.
            var other = await scene.FormAsync(scene.AdaClient, scene.Ada, $"/people/{cleo}/delete", ("_confirms", "pairing.code"));
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
            Assert.Equal(2, await scene.CountAsync($"select count(*) from users where id in ('{scene.Bea}', '{cleo}')"));

            // The press for a person with notes meets the veto.
            var replay = await scene.FormAsync(scene.AdaClient, scene.Ada, $"/people/{scene.Bea}/delete", ("_confirms", "people.delete"));
            Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
            Assert.Equal("person.has_notes", (await ReadAsync(replay)).GetProperty("error").GetString());
            Assert.Equal(1, await scene.CountAsync($"select count(*) from users where id = '{scene.Bea}'"));
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Bea}'"));

            // A person without notes is deleted by the press.
            var done = await scene.FormAsync(scene.AdaClient, scene.Ada, $"/people/{cleo}/delete", ("_confirms", "people.delete"));
            Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
            Assert.Equal(0, await scene.CountAsync($"select count(*) from users where id = '{cleo}'"));
        }

        [RequiresDatabaseFact]
        public async Task A_person_without_notes_is_deleted_and_her_device_stops_working_in_the_same_step_while_the_device_of_another_person_keeps_working()
        {
            await using var scene = await StartAsync();
            await scene.NotebookAsync(scene.Bea);
            var beaDevice = await scene.DeviceAsync(scene.Bea);
            var emil = (await scene.Host.SignedInPersonAsync("member")).UserId;
            var emilDevice = await scene.DeviceAsync(emil);
            var store = scene.Host.Services.GetRequiredService<DeviceStore>();
            await store.NewCodeAsync(emil, default);
            Assert.Equal(HttpStatusCode.OK, await PullAsync(scene, emilDevice));
            Assert.Equal(1, await scene.CountAsync($"select count(*) from pairing_codes where person_id = '{emil}'"));

            // Emil has nothing but a device (and a pairing code): a device alone no longer blocks the delete, it is revoked by it.
            var deleted = await scene.DeleteAsync(scene.AdaClient, scene.Ada, emil);
            Assert.Equal(HttpStatusCode.SeeOther, deleted.StatusCode);
            Assert.Equal("/people", deleted.Headers.Location!.OriginalString);
            Assert.Equal(0, await scene.CountAsync($"select count(*) from users where id = '{emil}'"));
            Assert.True(await scene.DeviceRevokedAsync(emil));
            Assert.Equal(0, await scene.CountAsync($"select count(*) from pairing_codes where person_id = '{emil}'"));
            Assert.Equal(HttpStatusCode.Unauthorized, await PullAsync(scene, emilDevice));

            // The device of somebody else is neither revoked nor refused.
            Assert.False(await scene.DeviceRevokedAsync(scene.Bea));
            Assert.Equal(HttpStatusCode.OK, await PullAsync(scene, beaDevice));
        }

        // The start refuses to run without the trigger, and a database without it is told so.
        [RequiresDatabaseFact]
        public async Task The_start_checks_that_the_veto_is_installed()
        {
            await using var scene = await StartAsync();
            await PersonDeleteVeto.EnsureInstalledAsync(scene.Database.Data, default);
            await using (var drop = scene.Database.Data.CreateCommand("drop trigger junotes_before_delete_person on users"))
            {
                await drop.ExecuteNonQueryAsync();
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() => PersonDeleteVeto.EnsureInstalledAsync(scene.Database.Data, default));
        }

        [RequiresDatabaseFact]
        public async Task A_member_learns_nothing_about_the_notes_of_another_person()
        {
            await using var scene = await StartAsync();
            await scene.NotebookAsync(scene.Cleo);

            // The guard of the base answers first: the same 403 for a person with notes and one without, and nothing is deleted.
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.DeleteAsync(scene.BeaClient, scene.Bea, scene.Cleo)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.DeleteAsync(scene.BeaClient, scene.Bea, scene.Ada)).StatusCode);
            Assert.Equal(3, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Cleo}'"));
            Assert.Equal(2, await scene.CountAsync($"select count(*) from users where id in ('{scene.Cleo}', '{scene.Ada}')"));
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

            var notes = scene.Host.Services.GetRequiredService<PersonNotes>();
            var counts = await notes.CountAsync(scene.Bea, default);
            Assert.Equal(3, counts.LiveRows);
            Assert.Equal(1, counts.DeletedRows);
            Assert.Equal(1, counts.Files);
            Assert.Equal(1, counts.Devices);
            Assert.Equal(1, counts.Shares);
            Assert.Equal(1, counts.Rows["page"]);

            // Numbers that are no longer true: nothing happens.
            Assert.Null(await notes.PurgeAsync(scene.Bea, 2, 1, default));
            Assert.Equal(4, await scene.CountAsync($"select count(*) from entities where owner_id = '{scene.Bea}'"));

            Assert.NotNull(await notes.PurgeAsync(scene.Bea, 3, 1, default));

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

            // Now the base may delete her.
            Assert.Equal(HttpStatusCode.SeeOther, (await scene.DeleteAsync(scene.AdaClient, scene.Ada, scene.Bea)).StatusCode);
        }

        private static async Task<HttpStatusCode> PullAsync(Scene scene, string token)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/sync/pull", UriKind.Relative));
            request.Headers.Authorization = new("Bearer", token);
            return (await scene.Host.Browser().SendAsync(request)).StatusCode;
        }
    }
}
