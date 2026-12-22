using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Sharing one notebook (milestone 3, slice 3c; PLAN-1.0 H). Three people: Ada owns the notebooks and shares, Bea is the person the notebook is shared with, Cleo is somebody
    // else (and owns one file and one stray row that Ada's notebook must never make readable). Every path is asked of the one who must not get in as well. There is no page for
    // making a share: the tests make one with the store and read through the pages and file addresses. Reading through a share, the files of a shared notebook and the recipient's
    // sync are tested in FileAnswerDatabaseTests, LibraryPagesTests and ShareSyncTests too.
    public class SharesTests
    {
        private static readonly Guid Subject = Guid.Parse("50000000-0000-0000-0000-000000000001");
        private static readonly Guid Shared = Guid.Parse("50000000-0000-0000-0000-000000000011");
        private static readonly Guid Other = Guid.Parse("50000000-0000-0000-0000-000000000012");
        private static readonly Guid PageDrawn = Guid.Parse("50000000-0000-0000-0000-000000000021");
        private static readonly Guid PageScan = Guid.Parse("50000000-0000-0000-0000-000000000022");
        private static readonly Guid PageOther = Guid.Parse("50000000-0000-0000-0000-000000000023");
        private static readonly Guid ObjectPicture = Guid.Parse("50000000-0000-0000-0000-000000000031");
        private static readonly Guid ObjectForeign = Guid.Parse("50000000-0000-0000-0000-000000000032");
        private static readonly Guid ObjectOther = Guid.Parse("50000000-0000-0000-0000-000000000033");
        private static readonly Guid Stroke = Guid.Parse("50000000-0000-0000-0000-000000000041");
        private static readonly Guid FileCover = Guid.Parse("50000000-0000-0000-0000-0000000000d1");
        private static readonly Guid FileScan = Guid.Parse("50000000-0000-0000-0000-0000000000d2");
        private static readonly Guid FilePicture = Guid.Parse("50000000-0000-0000-0000-0000000000d3");
        private static readonly Guid FileLoose = Guid.Parse("50000000-0000-0000-0000-0000000000d4");
        private static readonly Guid FileOtherOnly = Guid.Parse("50000000-0000-0000-0000-0000000000d5");
        private static readonly Guid FileCleo = Guid.Parse("50000000-0000-0000-0000-0000000000d6");

        private static byte[] Jpeg(byte tag) => [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, tag, 0, 0, 1, 0, 1];

        private static Uri Url(string path) => new(path, UriKind.Relative);

        private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

        private static HttpRequestMessage Send(HttpMethod method, string path, string? json = null)
        {
            var request = new HttpRequestMessage(method, Url("/api/web/v1" + path)) { Content = json is null ? null : Json(json) };
            request.Headers.Add("X-Base", "1");
            request.Headers.Add("Origin", "http://localhost");
            return request;
        }

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private static Task<HttpResponseMessage> Get(HttpClient client, string path) => client.GetAsync(Url(path));

        private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path) => (await Get(client, path)).StatusCode;

        private static Task<string> SharedListAsync(HttpClient client) => client.GetStringAsync(Url("/shared"));

        private static string Link(Guid notebook) => $"href=\"/notebooks/{notebook}\"";

        private sealed class Scene : IAsyncDisposable
        {
            private readonly FakeCodex _fake;

            private Scene(AdminHost host, TestDatabase database, FakeCodex fake, (Guid Id, HttpClient Client) ada, (Guid Id, HttpClient Client) bea, (Guid Id, HttpClient Client) cleo)
            {
                Host = host;
                Database = database;
                _fake = fake;
                Ada = ada.Id;
                AdaClient = ada.Client;
                Bea = bea.Id;
                BeaClient = bea.Client;
                Cleo = cleo.Id;
                CleoClient = cleo.Client;
            }

            public AdminHost Host { get; }

            public TestDatabase Database { get; }

            public Guid Ada { get; }

            public HttpClient AdaClient { get; }

            public Guid Bea { get; }

            public HttpClient BeaClient { get; }

            public Guid Cleo { get; }

            public HttpClient CleoClient { get; }

            public SyncService Sync => Host.Services.GetRequiredService<SyncService>();

            public static async Task<Scene> StartAsync()
            {
                var database = await TestDatabase.CreateAsync();
                var fake = new FakeCodex("exit 0");
                var host = new AdminHost(database, fake.Executable);
                var scene = new Scene(host, database, fake, await host.SignedInPersonAsync(), await host.SignedInPersonAsync("member"), await host.SignedInPersonAsync("member"));
                await scene.SeedAsync();
                return scene;
            }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                _fake.Dispose();
                await Database.DisposeAsync();
            }

            public SyncOwner AsAda => new(Ada, "ada", "test");

            public SyncOwner AsCleo => new(Cleo, "cleo", "test");

            // Ada: a folder, a notebook to share (a cover picture, a drawn page with a picture, a stroke and a picture of Cleo's, a scanned page) and one that is not shared (a page with
            // a picture of its own). Cleo: a file, and a page that hangs under Ada's notebook (a parent id that did not exist when she wrote it is accepted: the known gap).
            private async Task SeedAsync()
            {
                var assets = Host.Services.GetRequiredService<AssetService>();
                foreach (var (file, owner, tag) in new[] { (FileCover, Ada, (byte)1), (FileScan, Ada, (byte)2), (FilePicture, Ada, (byte)3), (FileLoose, Ada, (byte)4), (FileOtherOnly, Ada, (byte)5), (FileCleo, Cleo, (byte)6) })
                {
                    Assert.True(await assets.SaveAsync(file, new MemoryStream(Jpeg(tag)), owner, default));
                }

                await Sync.PushAsync(new PushRequest(
                [
                    Row("subject", Subject, null, """{"name":"Mathe"}"""),
                    Row("notebook", Shared, Subject, $$$"""{"title":"Brüche","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z","cover":{"style":"image","colorA":"#112233","colorB":"#112233","assetID":"{{{FileCover.ToString().ToUpperInvariant()}}}"}}"""),
                    Row("notebook", Other, Subject, """{"title":"Privat","type":"pages","template":"ruled","createdAt":"2026-11-02T08:00:00Z"}"""),
                    Row("page", PageDrawn, Shared, """{"sort":"a","heading":"Seite eins","printedText":"Aufgabe 1","solution":"Lösung"}"""),
                    Row("page", PageScan, Shared, $$$"""{"sort":"b","content":{"type":"scan","assetID":"{{{FileScan}}}"}}"""),
                    Row("page", PageOther, Other, """{"sort":"a","heading":"Geheim"}"""),
                    Row("object", ObjectPicture, PageDrawn, $$"""{"type":"image","assetID":"{{FilePicture}}","x":10,"y":10,"width":100,"height":100}"""),
                    Row("object", ObjectForeign, PageDrawn, $$"""{"type":"image","assetID":"{{FileCleo}}","x":10,"y":120,"width":100,"height":100}"""),
                    Row("object", ObjectOther, PageOther, $$"""{"type":"image","assetID":"{{FileOtherOnly}}","x":10,"y":10,"width":100,"height":100}"""),
                    Row("stroke", Stroke, PageDrawn, """{"tool":"pen","color":"#1d3a8a","width":2.5,"points":[{"x":20,"y":20},{"x":80,"y":90}]}"""),
                ]), AsAda, null, default);
            }

            public ShareStore Shares => Host.Services.GetRequiredService<ShareStore>();

            public async Task<Guid> ShareAsync(Guid notebook, Guid recipient)
            {
                var (outcome, share) = await Shares.CreateAsync(Ada, notebook, recipient, ShareModes.Read, default);
                Assert.Equal(ShareOutcome.Created, outcome);
                return share!.Id;
            }

            public async Task<long> CountAsync(string table, string where = "true")
            {
                await using var command = Database.Data.CreateCommand($"select count(*) from {table} where {where}");
                return (long)(await command.ExecuteScalarAsync())!;
            }

            // Every way into the shared notebook that the recipient has, with what it must answer: 200 for a share that is there, 404 for none.
            public static async Task<string> ReadingAsync(HttpClient client)
            {
                var codes = new List<string>();
                foreach (var path in new[] { $"/notebooks/{Shared}", $"/pages/{PageDrawn}", $"/pages/{PageScan}", $"/files/pages/{PageDrawn}", $"/files/assets/{FileCover}", $"/files/assets/{FileScan}", $"/files/assets/{FilePicture}" })
                {
                    codes.Add(((int)(await Get(client, path)).StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                return string.Join(',', codes);
            }
        }

        // ---------- the names list ----------

        [RequiresDatabaseFact]
        public async Task The_names_list_gives_name_and_id_of_the_other_active_people_and_nothing_else()
        {
            await using var scene = await Scene.StartAsync();
            var users = scene.Host.Services.GetRequiredService<UserStore>();
            var blocked = await users.CreateAsync("blocked-" + Guid.NewGuid().ToString("N")[..6], "not-a-hash", "TESTSECRET", confirmed: true, recoveryHashes: [], roles: ["member"], replacePending: false);
            await users.SetStateAsync(blocked.Id, PersonState.Blocked);

            var list = await scene.Shares.PeopleAsync(scene.Bea, default);

            Assert.Equal(new[] { scene.Ada, scene.Cleo }.Order().ToArray(), list.Select(person => person.Id).Order().ToArray());
            Assert.Equal(["Id", "Name"], typeof(PersonName).GetProperties().Select(property => property.Name).ToArray());
        }

        // ---------- what a share opens and what not ----------

        [RequiresDatabaseFact]
        public async Task A_share_opens_one_notebook_and_not_another_of_the_same_owner_nor_the_files_that_are_not_in_it()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);

            foreach (var path in new[] { $"/notebooks/{Other}", $"/pages/{PageOther}", $"/files/pages/{PageOther}", $"/files/assets/{FileOtherOnly}", $"/files/assets/{FileLoose}", $"/files/assets/{FileCleo}", $"/notebooks/{Subject}", $"/subjects/{Subject}", $"/pages/{Stroke}", $"/files/assets/{Guid.NewGuid()}" })
            {
                var status = await StatusAsync(scene.BeaClient, path);
                Assert.True(status == HttpStatusCode.NotFound, $"{path}: {(int)status}");
            }

            var list = await SharedListAsync(scene.BeaClient);
            Assert.Contains(Link(Shared), list, StringComparison.Ordinal);
            Assert.DoesNotContain(Link(Other), list, StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task A_stray_row_of_somebody_else_under_the_shared_notebook_is_not_shown_and_its_files_are_not_given()
        {
            await using var scene = await Scene.StartAsync();
            // Cleo writes a page and an object under ids that Ada's notebook and page already have: the rules refuse foreign parents that exist. So she writes them under ids that
            // do not exist yet, which is accepted (the known gap), and Ada makes those rows into her notebook afterwards.
            var futureNotebook = Guid.NewGuid();
            var strayPage = Guid.NewGuid();
            var strayObject = Guid.NewGuid();
            Assert.Equal(2, (await scene.Sync.PushAsync(new PushRequest(
            [
                Row("page", strayPage, futureNotebook, """{"sort":"z","heading":"Von Cleo"}"""),
                Row("object", strayObject, strayPage, $$"""{"type":"image","assetID":"{{FileCleo}}","x":1,"y":1,"width":10,"height":10}"""),
            ]), scene.AsCleo, null, default)).Accepted);
            await scene.Sync.PushAsync(new PushRequest([Row("notebook", futureNotebook, Subject, """{"title":"Neu","type":"pages","template":"ruled"}""")]), scene.AsAda, null, default);
            await scene.ShareAsync(futureNotebook, scene.Bea);

            var notebook = await Get(scene.BeaClient, $"/notebooks/{futureNotebook}");
            Assert.Equal(HttpStatusCode.OK, notebook.StatusCode);
            Assert.DoesNotContain(strayPage.ToString(), await notebook.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/pages/{strayPage}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/pages/{strayPage}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/assets/{FileCleo}"));
        }

        // ---------- taking a share back ----------

        [RequiresDatabaseFact]
        public async Task Only_the_owner_takes_a_share_back_it_works_with_the_next_request_and_the_share_can_be_made_again()
        {
            await using var scene = await Scene.StartAsync();
            var share = await scene.ShareAsync(Shared, scene.Bea);
            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));

            // Bea and Cleo cannot take Ada's share back (the same answer as for an id that is not there); Ada can.
            Assert.Null(await scene.Shares.RevokeAsync(scene.Bea, share, default));
            Assert.Null(await scene.Shares.RevokeAsync(scene.Cleo, share, default));
            Assert.Null(await scene.Shares.RevokeAsync(scene.Ada, Guid.NewGuid(), default));
            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));

            Assert.NotNull(await scene.Shares.RevokeAsync(scene.Ada, share, default));

            Assert.Equal("404,404,404,404,404,404,404", await Scene.ReadingAsync(scene.BeaClient));
            Assert.DoesNotContain(Link(Shared), await SharedListAsync(scene.BeaClient), StringComparison.Ordinal);
            Assert.Null(await scene.Shares.RevokeAsync(scene.Ada, share, default));
            Assert.Equal(1, await scene.CountAsync("shares", "revoked_at is not null"));

            var again = await scene.ShareAsync(Shared, scene.Bea);
            Assert.NotEqual(share, again);
            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));
        }

        [RequiresDatabaseFact]
        public async Task The_shares_of_a_blocked_owner_are_closed_on_every_path_and_open_again_when_she_is_unblocked()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            var users = scene.Host.Services.GetRequiredService<UserStore>();
            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));

            await users.SetStateAsync(scene.Ada, PersonState.Blocked);

            Assert.Equal("404,404,404,404,404,404,404", await Scene.ReadingAsync(scene.BeaClient));
            Assert.DoesNotContain(Link(Shared), await SharedListAsync(scene.BeaClient), StringComparison.Ordinal);
            Assert.Equal(1, await scene.CountAsync("shares", "revoked_at is null"));

            await users.SetStateAsync(scene.Ada, PersonState.Active);

            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_in_the_trash_or_deleted_is_gone_for_the_recipient_and_comes_back_when_it_does()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            Assert.Contains(Link(Shared), await SharedListAsync(scene.BeaClient), StringComparison.Ordinal);

            await scene.Sync.PushAsync(new PushRequest([Row("notebook", Shared, Subject, $$$"""{"title":"Brüche","type":"pages","template":"ruled","trashedAt":"2026-11-25T08:00:00Z","cover":{"style":"image","colorA":"#112233","colorB":"#112233","assetID":"{{{FileCover}}}"}}""")]), scene.AsAda, null, default);
            Assert.Equal("404,404,404,404,404,404,404", await Scene.ReadingAsync(scene.BeaClient));
            Assert.DoesNotContain(Link(Shared), await SharedListAsync(scene.BeaClient), StringComparison.Ordinal);

            await scene.Sync.PushAsync(new PushRequest([Row("notebook", Shared, Subject, $$$"""{"title":"Brüche","type":"pages","template":"ruled","cover":{"style":"image","colorA":"#112233","colorB":"#112233","assetID":"{{{FileCover}}}"}}""")]), scene.AsAda, null, default);
            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));

            await scene.Sync.PushAsync(new PushRequest([new SyncChange("notebook", Shared, Subject, null, true)]), scene.AsAda, null, default);
            Assert.Equal("404,404,404,404,404,404,404", await Scene.ReadingAsync(scene.BeaClient));
        }

        // L1: the files of a shared notebook that is trashed or locked after the recipient saw them are a 404 on every path that gives a shared file (the web address and the lookup of /api/v1).
        [RequiresDatabaseFact]
        public async Task A_file_the_recipient_saw_is_a_404_after_the_notebook_is_trashed_or_locked_and_comes_back_with_it()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            var open = $$$"""{"title":"Brüche","type":"pages","template":"ruled","cover":{"style":"image","colorA":"#112233","colorB":"#112233","assetID":"{{{FileCover}}}"}""";
            async Task<string> CodesAsync()
            {
                var codes = new List<string>();
                foreach (var file in new[] { FileScan, FilePicture })
                {
                    codes.Add(((int)await StatusAsync(scene.BeaClient, $"/files/assets/{file}")).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                codes.Add(await scene.Shares.OwnerOfSharedAssetAsync(scene.Bea, FileScan, default) is null ? "none" : "owner");
                return string.Join(',', codes);
            }

            Assert.Equal("200,200,owner", await CodesAsync());

            await scene.Sync.PushAsync(new PushRequest([Row("notebook", Shared, Subject, open + ",\"trashedAt\":\"2026-11-25T08:00:00Z\"}")]), scene.AsAda, null, default);
            Assert.Equal("404,404,none", await CodesAsync());

            await scene.Sync.PushAsync(new PushRequest([Row("notebook", Shared, Subject, open + ",\"locked\":true}")]), scene.AsAda, null, default);
            Assert.Equal("404,404,none", await CodesAsync());

            await scene.Sync.PushAsync(new PushRequest([Row("notebook", Shared, Subject, open + "}")]), scene.AsAda, null, default);
            Assert.Equal("200,200,owner", await CodesAsync());
        }

        [RequiresDatabaseFact]
        public async Task A_template_used_as_paper_is_readable_through_the_share_but_only_the_owners_own_file()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            var paperPage = Guid.Parse("50000000-0000-0000-0000-0000000000f1");
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/assets/{FileLoose}"));

            await scene.Sync.PushAsync(new PushRequest([Row("page", paperPage, Shared, $$$"""{"sort":"c","paper":{"assetID":"{{{FileLoose}}}","isPDF":false,"pageIndex":0}}""")]), scene.AsAda, null, default);
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(scene.BeaClient, $"/files/assets/{FileLoose}"));

            // a notebook can name any id as its paper: another person's file stays out of reach
            await scene.Sync.PushAsync(new PushRequest([Row("page", paperPage, Shared, $$$"""{"sort":"c","paper":{"assetID":"{{{FileCleo}}}","isPDF":false,"pageIndex":0}}""")]), scene.AsAda, null, default);
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/assets/{FileCleo}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/assets/{FileLoose}"));
        }

        [RequiresDatabaseFact]
        public async Task A_page_in_the_trash_and_a_file_only_that_page_used_are_gone_for_the_recipient()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(scene.BeaClient, $"/files/assets/{FileScan}"));

            await scene.Sync.PushAsync(new PushRequest([Row("page", PageScan, Shared, $$$"""{"sort":"b","trashedAt":"2026-11-25T08:00:00Z","content":{"type":"scan","assetID":"{{{FileScan}}}"}}""")]), scene.AsAda, null, default);

            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/pages/{PageScan}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/pages/{PageScan}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/files/assets/{FileScan}"));
            var notebook = await scene.BeaClient.GetStringAsync(Url($"/notebooks/{Shared}"));
            Assert.Contains($"/pages/{PageDrawn}", notebook, StringComparison.Ordinal);
            Assert.DoesNotContain($"/pages/{PageScan}", notebook, StringComparison.Ordinal);
        }

        // ---------- who may share ----------

        [RequiresDatabaseFact]
        public async Task Only_the_owner_shares_and_only_a_notebook_that_is_there_with_a_person_who_is_there_and_never_with_oneself()
        {
            await using var scene = await Scene.StartAsync();
            async Task<ShareOutcome> ShareAsync(Guid owner, Guid notebook, Guid recipient) => (await scene.Shares.CreateAsync(owner, notebook, recipient, ShareModes.Read, default)).Outcome;

            // Bea cannot share Ada's notebook (not with herself, not with Cleo): it is not hers, which looks like a notebook that does not exist.
            Assert.Equal(ShareOutcome.NotebookNotFound, await ShareAsync(scene.Bea, Shared, scene.Bea));
            Assert.Equal(ShareOutcome.NotebookNotFound, await ShareAsync(scene.Bea, Shared, scene.Cleo));
            Assert.Equal(ShareOutcome.NotebookNotFound, await ShareAsync(scene.Ada, Guid.NewGuid(), scene.Bea));
            // A folder, a page and a stroke are not notebooks.
            foreach (var id in new[] { Subject, PageDrawn, Stroke })
            {
                Assert.Equal(ShareOutcome.NotebookNotFound, await ShareAsync(scene.Ada, id, scene.Bea));
            }

            Assert.Equal(ShareOutcome.Self, await ShareAsync(scene.Ada, Shared, scene.Ada));
            Assert.Equal(ShareOutcome.RecipientNotFound, await ShareAsync(scene.Ada, Shared, Guid.NewGuid()));

            var users = scene.Host.Services.GetRequiredService<UserStore>();
            await users.SetStateAsync(scene.Cleo, PersonState.Blocked);
            Assert.Equal(ShareOutcome.RecipientNotFound, await ShareAsync(scene.Ada, Shared, scene.Cleo));
            Assert.Equal(0, await scene.CountAsync("shares"));

            // Twice with the same person is one share (the second answer is the first share), and a notebook in the trash is not shared.
            var first = await scene.ShareAsync(Shared, scene.Bea);
            var (again, share) = await scene.Shares.CreateAsync(scene.Ada, Shared, scene.Bea, ShareModes.Read, default);
            Assert.Equal(ShareOutcome.AlreadyShared, again);
            Assert.Equal(first, share!.Id);
            Assert.Equal(1, await scene.CountAsync("shares"));
            await scene.Sync.PushAsync(new PushRequest([Row("notebook", Other, Subject, """{"title":"Privat","type":"pages","template":"ruled","trashedAt":"2026-11-25T08:00:00Z"}""")]), scene.AsAda, null, default);
            Assert.Equal(ShareOutcome.NotebookNotFound, await ShareAsync(scene.Ada, Other, scene.Bea));
        }

        [RequiresDatabaseFact]
        public async Task The_owner_sees_who_has_the_notebook_and_nobody_else_does()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            await scene.ShareAsync(Shared, scene.Cleo);

            var list = await scene.Shares.ForNotebookAsync(scene.Ada, Shared, default);

            Assert.Equal(new[] { scene.Bea, scene.Cleo }.Order().ToArray(), list.Select(share => share.RecipientId).Order().ToArray());
            Assert.Equal(["Id", "RecipientId", "RecipientName", "CreatedAt", "Mode"], typeof(ShareRecipient).GetProperties().Select(property => property.Name).ToArray());
            Assert.Empty(await scene.Shares.ForNotebookAsync(scene.Bea, Shared, default));
        }

        [RequiresDatabaseFact]
        public async Task With_three_people_each_reads_what_was_shared_with_them_and_a_recipient_cannot_pass_it_on()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            await scene.ShareAsync(Other, scene.Cleo);

            // Bea has the first, Cleo the second, and neither can read the other's.
            Assert.Equal("200,200,200,200,200,200,200", await Scene.ReadingAsync(scene.BeaClient));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.BeaClient, $"/notebooks/{Other}"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(scene.CleoClient, $"/notebooks/{Other}"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(scene.CleoClient, $"/files/assets/{FileOtherOnly}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(scene.CleoClient, $"/files/assets/{FileCover}"));
            var cleoList = await SharedListAsync(scene.CleoClient);
            Assert.Contains(Link(Other), cleoList, StringComparison.Ordinal);
            Assert.DoesNotContain(Link(Shared), cleoList, StringComparison.Ordinal);
            var beaList = await SharedListAsync(scene.BeaClient);
            Assert.Contains(Link(Shared), beaList, StringComparison.Ordinal);
            Assert.DoesNotContain(Link(Other), beaList, StringComparison.Ordinal);

            // Bea cannot share what she may read, and Cleo still has nothing of it.
            Assert.Equal(ShareOutcome.NotebookNotFound, (await scene.Shares.CreateAsync(scene.Bea, Shared, scene.Cleo, ShareModes.Read, default)).Outcome);
            Assert.Empty(await scene.Shares.ForNotebookAsync(scene.Bea, Shared, default));
            Assert.Equal("404,404,404,404,404,404,404", await Scene.ReadingAsync(scene.CleoClient));
        }

        // ---------- what a share does not change ----------

        [RequiresDatabaseFact]
        public async Task Through_the_shared_paths_there_is_only_reading_and_the_table_knows_no_mode_but_read_and_write()
        {
            await using var scene = await Scene.StartAsync();
            await using var write = scene.Database.Data.CreateCommand($"insert into shares (id, notebook_id, owner_id, recipient_id, mode) values (gen_random_uuid(), '{Shared}', '{scene.Ada}', '{scene.Bea}', 'admin')");

            await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => write.ExecuteNonQueryAsync());
            // And there is no way to write through the shared paths: only GET exists there.
            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post, HttpMethod.Delete, HttpMethod.Patch })
            {
                var response = await scene.BeaClient.SendAsync(Send(method, $"/shared/notebooks/{Shared}", "{}"));
                Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{method}: {(int)response.StatusCode}");
            }
        }

        [RequiresDatabaseFact]
        public async Task The_app_token_and_a_device_token_open_nothing_of_the_shares_and_nobody_without_a_session_does()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);
            var devices = scene.Host.Services.GetRequiredService<DeviceStore>();
            var deviceToken = (await devices.RedeemAsync((await devices.NewCodeAsync(scene.Bea, default)).Code, "iPad", "198.51.100.1", default))!.Token;
            using var token = scene.Host.Browser();
            token.DefaultRequestHeaders.Authorization = new("Bearer", AdminHost.Token);
            using var device = scene.Host.Browser();
            device.DefaultRequestHeaders.Authorization = new("Bearer", deviceToken);
            using var nobody = scene.Host.Browser();

            foreach (var path in new[] { "/shared", $"/notebooks/{Shared}", $"/pages/{PageDrawn}", $"/files/assets/{FileCover}" })
            {
                foreach (var client in new[] { token, device, nobody })
                {
                    Assert.True(PageSteps.IsSignedOut(await Get(client, path)), path);
                }
            }
        }

        // ---------- the allow list of the server (the page script that repeated it is gone) ----------

        [Fact]
        public void The_server_lets_the_shared_path_of_the_files_through()
        {
            Assert.Contains("href=\"/api/web/v1/shared/assets/60000000-0000-0000-0000-000000000001\"", JuNotes.Backend.Library.SvgAllowList.Clean(JuNotes.Backend.Library.PageRenderer.Svg("pages", "blank", [], [new JuNotes.Backend.Library.ObjectInfo(Guid.NewGuid(), "image", 0, 0, 10, 10, 0, null, Guid.Parse("60000000-0000-0000-0000-000000000001"), null, 16, 0)], "/api/web/v1/shared/assets/")), StringComparison.Ordinal);
            Assert.DoesNotContain("href", JuNotes.Backend.Library.SvgAllowList.Clean(JuNotes.Backend.Library.PageRenderer.Svg("pages", "blank", [], [new JuNotes.Backend.Library.ObjectInfo(Guid.NewGuid(), "image", 0, 0, 10, 10, 0, null, Guid.Parse("60000000-0000-0000-0000-000000000001"), null, 16, 0)], "/api/web/v1/shared/../folders?x=")), StringComparison.Ordinal);
        }
    }
}
