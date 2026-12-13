using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Files;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The file answer on the real host (BASE-MOVE.md, slice 4; DATA-03, two people and a third): Ada owns the notebooks and the files, Bea is the person a notebook is shared with, Cleo is
    // somebody else (she owns one file that Ada's page names). Every address is asked of the one who must not get in as well. These need the isolated test database (JUNOTES_TEST_DB).
    public class FileAnswerDatabaseTests
    {
        private static readonly Guid Subject = Guid.Parse("80000000-0000-0000-0000-000000000001");
        private static readonly Guid Shared = Guid.Parse("80000000-0000-0000-0000-000000000011");
        private static readonly Guid Private = Guid.Parse("80000000-0000-0000-0000-000000000012");
        private static readonly Guid PageDrawn = Guid.Parse("80000000-0000-0000-0000-000000000021");
        private static readonly Guid PagePrivate = Guid.Parse("80000000-0000-0000-0000-000000000023");
        private static readonly Guid ObjectPicture = Guid.Parse("80000000-0000-0000-0000-000000000031");
        private static readonly Guid ObjectForeign = Guid.Parse("80000000-0000-0000-0000-000000000032");
        private static readonly Guid ObjectPrivate = Guid.Parse("80000000-0000-0000-0000-000000000033");
        private static readonly Guid Stroke = Guid.Parse("80000000-0000-0000-0000-000000000041");
        private static readonly Guid FileCover = Guid.Parse("80000000-0000-0000-0000-0000000000d1");
        private static readonly Guid FilePicture = Guid.Parse("80000000-0000-0000-0000-0000000000d3");
        private static readonly Guid FilePrivate = Guid.Parse("80000000-0000-0000-0000-0000000000d5");
        private static readonly Guid FileCleo = Guid.Parse("80000000-0000-0000-0000-0000000000d6");

        private static byte[] Jpeg(byte tag) => [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, tag, 0, 0, 1, 0, 1];

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private static string Name(Guid id) => id.ToString("N");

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

            // Ada: a folder, a notebook with a cover picture (file 1), a drawn page with a picture of hers (file 3) and one that is Cleo's, and a stroke; and a private notebook with its own page and file.
            // Cleo: one file, which Ada's page names.
            private async Task SeedAsync()
            {
                var assets = Host.Services.GetRequiredService<AssetService>();
                foreach (var (file, owner, tag) in new[] { (FileCover, Ada, (byte)1), (FilePicture, Ada, (byte)3), (FilePrivate, Ada, (byte)5), (FileCleo, Cleo, (byte)6) })
                {
                    Assert.True(await assets.SaveAsync(file, new MemoryStream(Jpeg(tag)), owner, default));
                }

                await Host.Services.GetRequiredService<SyncService>().PushAsync(new PushRequest(
                [
                    Row("subject", Subject, null, """{"name":"Mathe"}"""),
                    Row("notebook", Shared, Subject, $$$"""{"title":"Brüche","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z","cover":{"style":"image","colorA":"#112233","colorB":"#112233","assetID":"{{{FileCover}}}"}}"""),
                    Row("notebook", Private, Subject, """{"title":"Privat","type":"pages","template":"ruled","createdAt":"2026-11-02T08:00:00Z"}"""),
                    Row("page", PageDrawn, Shared, """{"sort":"a","heading":"Seite eins"}"""),
                    Row("page", PagePrivate, Private, """{"sort":"a","heading":"Geheim"}"""),
                    Row("object", ObjectPicture, PageDrawn, $$"""{"type":"image","assetID":"{{FilePicture}}","x":10,"y":10,"width":100,"height":100}"""),
                    Row("object", ObjectForeign, PageDrawn, $$"""{"type":"image","assetID":"{{FileCleo}}","x":10,"y":120,"width":100,"height":100}"""),
                    Row("object", ObjectPrivate, PagePrivate, $$"""{"type":"image","assetID":"{{FilePrivate}}","x":10,"y":10,"width":100,"height":100}"""),
                    Row("stroke", Stroke, PageDrawn, """{"tool":"pen","color":"#1d3a8a","width":2.5,"points":[{"x":20,"y":20},{"x":80,"y":90}]}"""),
                ]), new SyncOwner(Ada, "ada", "test"), null, default);
            }

            public async Task<Guid> ShareAsync(Guid notebook, Guid recipient)
            {
                var (outcome, share) = await Host.Services.GetRequiredService<ShareStore>().CreateAsync(Ada, notebook, recipient, ShareModes.Read, default);
                Assert.Equal(ShareOutcome.Created, outcome);
                return share!.Id;
            }

            public static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) => client.GetAsync("/files" + path);

            // the status codes of the same path for the three people and a signed-out request, in the order Ada, Bea, Cleo, nobody
            public async Task<string> CodesAsync(string path)
            {
                var codes = new List<string>();
                foreach (var client in new[] { AdaClient, BeaClient, CleoClient, Host.Browser() })
                {
                    codes.Add(((int)(await GetAsync(client, path)).StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                return string.Join(',', codes);
            }
        }

        private static void AssertHeaders(HttpResponseMessage response, string type, string csp, string disposition)
        {
            Assert.Equal(type, response.Content.Headers.ContentType!.ToString());
            Assert.Equal("nosniff", string.Join(',', response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal(csp, string.Join(',', response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("private, no-store", string.Join(',', response.Headers.NonValidated["Cache-Control"]));
            Assert.Equal(disposition, string.Join(',', response.Content.Headers.GetValues("Content-Disposition")));
        }

        // ---------- a file of a page ----------

        [RequiresDatabaseFact]
        public async Task Her_own_file_is_200_with_the_exact_headers_and_nobody_else_gets_it()
        {
            await using var scene = await Scene.StartAsync();

            var response = await Scene.GetAsync(scene.AdaClient, $"/assets/{FilePicture}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertHeaders(response, "image/jpeg", FileAnswer.Csp, $"inline; filename=\"asset-{Name(FilePicture)}.jpg\"");
            Assert.Equal(Jpeg(3), await response.Content.ReadAsByteArrayAsync());
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/assets/{FilePicture}"));
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/assets/{FilePrivate}"));
        }

        [RequiresDatabaseFact]
        public async Task A_file_in_a_notebook_shared_to_Bea_is_200_for_Bea_only_while_the_share_lasts()
        {
            await using var scene = await Scene.StartAsync();
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/assets/{FilePicture}"));

            var share = await scene.ShareAsync(Shared, scene.Bea);

            var response = await Scene.GetAsync(scene.BeaClient, $"/assets/{FilePicture}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertHeaders(response, "image/jpeg", FileAnswer.Csp, $"inline; filename=\"asset-{Name(FilePicture)}.jpg\"");
            Assert.Equal(Jpeg(3), await response.Content.ReadAsByteArrayAsync());
            Assert.Equal("200,200,404,401", await scene.CodesAsync($"/assets/{FilePicture}"));
            Assert.Equal("200,200,404,401", await scene.CodesAsync($"/assets/{FileCover}"));

            Assert.NotNull(await scene.Host.Services.GetRequiredService<ShareStore>().RevokeAsync(scene.Ada, share, default));
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/assets/{FilePicture}"));
        }

        [RequiresDatabaseFact]
        public async Task Ada_s_private_file_and_a_file_the_shared_notebook_names_but_that_is_not_hers_are_404_for_Bea()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);

            // FilePrivate lies only in the notebook that is not shared; FileCleo is named by Ada's shared page but belongs to Cleo; the last one is not a file at all.
            foreach (var path in new[] { $"/assets/{FilePrivate}", $"/assets/{FileCleo}", $"/assets/{Guid.NewGuid()}" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await Scene.GetAsync(scene.BeaClient, path)).StatusCode);
            }

            // Cleo's file is Cleo's alone, and Ada, who names it in her page, does not get it either.
            Assert.Equal("404,404,200,401", await scene.CodesAsync($"/assets/{FileCleo}"));
        }

        // ---------- the picture of a page ----------

        [RequiresDatabaseFact]
        public async Task The_page_picture_has_no_script_no_outside_url_and_its_pictures_inside_and_Cleo_s_file_is_a_grey_box()
        {
            await using var scene = await Scene.StartAsync();

            var response = await Scene.GetAsync(scene.AdaClient, $"/pages/{PageDrawn}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertHeaders(response, "image/svg+xml", FileAnswer.SvgCsp, $"inline; filename=\"page-{Name(PageDrawn)}.svg\"");
            var svg = await response.Content.ReadAsStringAsync();
            Assert.True(PagePicture.LoadsNothing(svg));
            Assert.Contains("data:image/jpeg;base64," + Convert.ToBase64String(Jpeg(3)), svg, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToBase64String(Jpeg(6)), svg, StringComparison.Ordinal);
            Assert.DoesNotContain("/api/", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("fill=\"#eeeeee\"", svg, StringComparison.Ordinal);
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/pages/{PageDrawn}"));
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/pages/{PagePrivate}"));
        }

        [RequiresDatabaseFact]
        public async Task A_page_of_a_shared_notebook_is_200_for_Bea_and_the_page_of_the_notebook_that_is_not_shared_stays_404()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);

            Assert.Equal("200,200,404,401", await scene.CodesAsync($"/pages/{PageDrawn}"));
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/pages/{PagePrivate}"));
            var svg = await (await Scene.GetAsync(scene.BeaClient, $"/pages/{PageDrawn}")).Content.ReadAsStringAsync();
            Assert.Contains("data:image/jpeg;base64," + Convert.ToBase64String(Jpeg(3)), svg, StringComparison.Ordinal);
        }

        // ---------- the cover ----------

        [RequiresDatabaseFact]
        public async Task The_cover_picture_is_200_for_the_owner_and_for_Bea_after_the_share_and_a_notebook_without_one_is_404()
        {
            await using var scene = await Scene.StartAsync();
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/notebooks/{Shared}/cover"));

            await scene.ShareAsync(Shared, scene.Bea);

            var response = await Scene.GetAsync(scene.BeaClient, $"/notebooks/{Shared}/cover");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertHeaders(response, "image/jpeg", FileAnswer.Csp, $"inline; filename=\"cover-{Name(Shared)}.jpg\"");
            Assert.Equal(Jpeg(1), await response.Content.ReadAsByteArrayAsync());
            Assert.Equal("200,200,404,401", await scene.CodesAsync($"/notebooks/{Shared}/cover"));
            Assert.Equal("404,404,404,401", await scene.CodesAsync($"/notebooks/{Private}/cover"));
        }

        // ---------- the export ----------

        private static async Task<(JsonElement Manifest, List<string> Entries)> ReadZipAsync(HttpResponseMessage response)
        {
            using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
            var manifest = zip.GetEntry("manifest.json")!;
            using var reader = new StreamReader(manifest.Open(), Encoding.UTF8);
            using var document = JsonDocument.Parse(await reader.ReadToEndAsync());
            return (document.RootElement.Clone(), zip.Entries.Select(entry => entry.FullName).ToList());
        }

        [RequiresDatabaseFact]
        public async Task The_export_is_the_persons_own_notebooks_as_a_ZIP_attachment_and_Bea_gets_none_of_Ada_s_even_when_one_is_shared()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);

            var response = await Scene.GetAsync(scene.AdaClient, "/export");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/zip", response.Content.Headers.ContentType!.ToString());
            Assert.Equal("nosniff", string.Join(',', response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal(FileAnswer.Csp, string.Join(',', response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("private, no-store", string.Join(',', response.Headers.NonValidated["Cache-Control"]));
            Assert.Matches(@"^attachment; filename=""school-notes-\d{4}-\d{2}-\d{2}\.zip""$", string.Join(',', response.Content.Headers.GetValues("Content-Disposition")));
            var (manifest, entries) = await ReadZipAsync(response);
            Assert.Equal(["Brüche", "Privat"], manifest.GetProperty("notebooks").EnumerateArray().Select(notebook => notebook.GetProperty("title").GetString()!).Order().ToArray());
            Assert.Contains(entries, entry => entry.EndsWith(".svg", StringComparison.Ordinal));

            var bea = await ReadZipAsync(await Scene.GetAsync(scene.BeaClient, "/export"));
            Assert.Empty(bea.Manifest.GetProperty("notebooks").EnumerateArray());
            Assert.DoesNotContain(bea.Entries, entry => entry.StartsWith("notebooks/", StringComparison.Ordinal));
            Assert.Equal(HttpStatusCode.Unauthorized, (await Scene.GetAsync(scene.Host.Browser(), "/export")).StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task One_notebook_is_exported_only_by_its_owner_and_a_shared_one_is_not_exported_by_its_reader()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea);

            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/notebooks/{Shared}/export"));
            Assert.Equal("200,404,404,401", await scene.CodesAsync($"/notebooks/{Private}/export"));
            var one = await ReadZipAsync(await Scene.GetAsync(scene.AdaClient, $"/notebooks/{Shared}/export"));
            Assert.Equal(["Brüche"], one.Manifest.GetProperty("notebooks").EnumerateArray().Select(notebook => notebook.GetProperty("title").GetString()!).ToArray());
        }

        [RequiresDatabaseFact]
        public async Task A_second_export_of_the_same_person_while_the_first_runs_is_refused_and_another_person_is_not_held_up()
        {
            await using var scene = await Scene.StartAsync();
            Assert.True(FileEndpoints.Exporting.TryAdd(scene.Ada, true));
            try
            {
                var refused = await Scene.GetAsync(scene.AdaClient, "/export");

                Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
                Assert.Contains("export.running", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                Assert.Equal(HttpStatusCode.OK, (await Scene.GetAsync(scene.BeaClient, "/export")).StatusCode);
            }
            finally
            {
                FileEndpoints.Exporting.TryRemove(scene.Ada, out _);
            }

            // after an export the person's place is free again
            Assert.Equal(HttpStatusCode.OK, (await Scene.GetAsync(scene.AdaClient, "/export")).StatusCode);
            for (var wait = 0; wait < 40 && FileEndpoints.Exporting.ContainsKey(scene.Ada); wait++)
            {
                await Task.Delay(50);
            }

            Assert.False(FileEndpoints.Exporting.ContainsKey(scene.Ada));
        }
    }
}
