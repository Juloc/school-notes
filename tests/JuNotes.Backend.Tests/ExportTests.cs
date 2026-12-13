using System.IO.Compression;
using System.Net;
using System.Text.Json;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The open format (PLAN-1.0 F2): a ZIP of notebooks, pages as SVG and the files, only of the person who asks.
    public sealed class ExportTests
    {
        private static readonly Guid Folder = Guid.Parse("60000000-0000-0000-0000-000000000001");
        private static readonly Guid AdaBook = Guid.Parse("60000000-0000-0000-0000-000000000002");
        private static readonly Guid AdaPage = Guid.Parse("60000000-0000-0000-0000-000000000003");
        private static readonly Guid AdaScan = Guid.Parse("60000000-0000-0000-0000-000000000004");
        private static readonly Guid BeaBook = Guid.Parse("60000000-0000-0000-0000-000000000005");
        private static readonly Guid BeaPage = Guid.Parse("60000000-0000-0000-0000-000000000006");
        private static readonly Guid AdaFile = Guid.Parse("60000000-0000-0000-0000-0000000000f1");
        private static readonly Guid BeaFile = Guid.Parse("60000000-0000-0000-0000-0000000000f2");
        private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1];

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex fake) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public Guid AdaId { get; set; }

            public HttpClient Ada { get; set; } = null!;

            public HttpClient Bea { get; set; } = null!;

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                fake.Dispose();
                await database.DisposeAsync();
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
            scene.AdaId = ada;
            scene.Ada = adaClient;
            scene.Bea = beaClient;
            var sync = host.Services.GetRequiredService<SyncService>();
            await sync.PushAsync(new PushRequest(
            [
                Row("subject", Folder, null, """{"name":"Mathe","color":"#0a84ff","symbol":"function","sort":0}"""),
                Row("notebook", AdaBook, Folder, """{"title":"Brüche: Übung 1","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z","pageSize":"a5","landscape":true}"""),
                Row("page", AdaPage, AdaBook, """{"sort":"a","heading":"Do","printedText":"1/2 + 1/3","solution":"5/6"}"""),
                Row("page", AdaScan, AdaBook, $$$"""{"sort":"b","content":{"type":"scan","assetID":"{{{AdaFile}}}"}}"""),
                Row("stroke", Guid.NewGuid(), AdaPage, """{"tool":"pen","color":"#1d3a8a","width":2.5,"points":[{"x":10,"y":20},{"x":30,"y":40}]}"""),
                Row("object", Guid.NewGuid(), AdaPage, $$$"""{"type":"image","x":10,"y":10,"width":50,"height":50,"assetID":"{{{AdaFile}}}"}"""),
                // a notebook can name any id: this one names the file of somebody else
                Row("object", Guid.NewGuid(), AdaPage, $$$"""{"type":"image","x":70,"y":10,"width":50,"height":50,"assetID":"{{{BeaFile}}}"}"""),
            ]), new SyncOwner(ada, "ada", "test"), null, default);
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", BeaBook, null, """{"title":"Bea privat","type":"pages","template":"ruled","createdAt":"2026-11-11T08:00:00Z"}"""),
                Row("page", BeaPage, BeaBook, """{"sort":"a","heading":"Geheim"}"""),
            ]), new SyncOwner(bea, "bea", "test"), null, default);
            var service = host.Services.GetRequiredService<AssetService>();
            await service.SaveAsync(AdaFile, new MemoryStream(Jpeg), ada, default);
            await service.SaveAsync(BeaFile, new MemoryStream(Jpeg), bea, default);
            return scene;
        }

        private static async Task<ZipArchive> ReadZipAsync(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("attachment", response.Content.Headers.ContentDisposition?.ToString(), StringComparison.Ordinal);
            return new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        }

        private static string Text(ZipArchive zip, string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }

        [RequiresDatabaseFact]
        public async Task A_person_gets_her_notebooks_as_json_svg_and_files_and_nothing_of_anybody_else()
        {
            await using var scene = await StartAsync();

            using var zip = await ReadZipAsync(await scene.Ada.GetAsync(new Uri("/api/web/v1/export", UriKind.Relative)));
            var names = zip.Entries.Select(entry => entry.FullName).Order().ToList();
            var book = names.Single(name => name.EndsWith("/notebook.json", StringComparison.Ordinal));
            var path = book[..^"/notebook.json".Length];
            Assert.StartsWith("notebooks/brueche-uebung-1-", path, StringComparison.Ordinal);
            Assert.Contains("manifest.json", names);
            Assert.Contains("README.txt", names);
            Assert.Contains($"{path}/pages/0001.svg", names);
            Assert.Contains($"{path}/pages/0002.svg", names);
            Assert.Contains($"{path}/files/{AdaFile:N}.jpg", names);
            Assert.DoesNotContain(names, name => name.Contains(BeaFile.ToString("N"), StringComparison.Ordinal) || name.Contains("bea", StringComparison.OrdinalIgnoreCase));

            using var notebook = JsonDocument.Parse(Text(zip, book));
            Assert.Equal("school-notes-export", notebook.RootElement.GetProperty("format").GetString());
            Assert.Equal("a5", notebook.RootElement.GetProperty("pageSize").GetString());
            Assert.Equal("Mathe", notebook.RootElement.GetProperty("folder")[0].GetString());
            var pages = notebook.RootElement.GetProperty("pages");
            Assert.Equal(2, pages.GetArrayLength());
            Assert.Equal(595, pages[0].GetProperty("width").GetDouble());
            Assert.Equal(420, pages[0].GetProperty("height").GetDouble());
            Assert.Equal("5/6", pages[0].GetProperty("solution").GetString());
            Assert.Equal($"files/{AdaFile:N}.jpg", pages[1].GetProperty("content").GetProperty("file").GetString());

            var svg = Text(zip, $"{path}/pages/0001.svg");
            Assert.Contains("viewBox=\"0 0 595 420\"", svg, StringComparison.Ordinal);
            Assert.Contains($"href=\"../files/{AdaFile:N}.jpg\"", svg, StringComparison.Ordinal);
            Assert.DoesNotContain(BeaFile.ToString("N"), svg, StringComparison.Ordinal);

            // every picture an SVG names is a file of the ZIP (a link that leads nowhere is a broken export)
            var hrefs = 0;
            foreach (var entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".svg", StringComparison.Ordinal)))
            {
                foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(Text(zip, entry.FullName), "href=\"([^\"]*)\""))
                {
                    var href = match.Groups[1].Value;
                    Assert.StartsWith("../files/", href, StringComparison.Ordinal);
                    Assert.NotNull(zip.GetEntry($"{path}/{href[3..]}"));
                    hrefs++;
                }
            }

            // the scan page of Ada has the scan under its strokes (the object on page one and the scan page: at least two pictures)
            Assert.True(hrefs >= 2, $"{hrefs} pictures");
            Assert.Contains($"x=\"0\" y=\"0\" width=\"595\" height=\"420\" preserveAspectRatio=\"xMidYMid meet\"", Text(zip, $"{path}/pages/0002.svg"), StringComparison.Ordinal);
            Assert.Contains("<path", svg, StringComparison.Ordinal);
            Assert.DoesNotContain(BeaFile.ToString(), Text(zip, "manifest.json") + Text(zip, book), StringComparison.Ordinal);

            Assert.DoesNotContain("Geheim", string.Join("\n", names.Where(name => name.EndsWith(".json", StringComparison.Ordinal) || name.EndsWith(".svg", StringComparison.Ordinal)).Select(name => Text(zip, name))), StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task One_notebook_can_be_asked_for_by_its_owner_only()
        {
            await using var scene = await StartAsync();

            using var mine = await ReadZipAsync(await scene.Bea.GetAsync(new Uri($"/api/web/v1/notebooks/{BeaBook}/export", UriKind.Relative)));
            var manifest = JsonElement.Parse(Text(mine, "manifest.json"));
            Assert.Equal(1, manifest.GetProperty("notebooks").GetArrayLength());
            Assert.Equal("Bea privat", manifest.GetProperty("notebooks")[0].GetProperty("title").GetString());

            // Ada asks for Bea's notebook, an unknown one, and Bea for Ada's: the same answer as for nothing
            foreach (var (client, id) in new[] { (scene.Ada, BeaBook), (scene.Ada, Guid.NewGuid()), (scene.Bea, AdaBook) })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/api/web/v1/notebooks/{id}/export", UriKind.Relative))).StatusCode);
            }

            // Bea's whole export holds only hers
            using var all = await ReadZipAsync(await scene.Bea.GetAsync(new Uri("/api/web/v1/export", UriKind.Relative)));
            Assert.DoesNotContain(all.Entries, entry => entry.FullName.Contains("brueche", StringComparison.Ordinal));
        }

        [RequiresDatabaseFact]
        public async Task One_export_at_a_time_for_a_person_and_another_person_is_not_held_up()
        {
            await using var scene = await StartAsync();
            var userId = scene.AdaId;

            Assert.True(JuNotes.Frontend.Api.WebApi.Exporting.TryAdd(userId, true));
            try
            {
                var second = await scene.Ada.GetAsync(new Uri("/api/web/v1/export", UriKind.Relative));
                Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
                Assert.Contains("Export", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);

                using var other = await ReadZipAsync(await scene.Bea.GetAsync(new Uri("/api/web/v1/export", UriKind.Relative)));
                Assert.NotNull(other.GetEntry("manifest.json"));
            }
            finally
            {
                JuNotes.Frontend.Api.WebApi.Exporting.TryRemove(userId, out _);
            }

            using var again = await ReadZipAsync(await scene.Ada.GetAsync(new Uri("/api/web/v1/export", UriKind.Relative)));
            Assert.NotNull(again.GetEntry("manifest.json"));
        }

        [RequiresDatabaseFact]
        public async Task An_export_over_the_size_limit_stops_and_writes_nothing_more()
        {
            await using var scene = await StartAsync();
            var export = scene.Host.Services.GetRequiredService<OpenFormatExport>();
            var userId = scene.AdaId;

            using var output = new MemoryStream();
            await Assert.ThrowsAsync<ExportTooLargeException>(() => export.WriteAsync(output, userId, null, 10, default));
        }

        [Fact]
        public void Control_characters_never_reach_the_svg_text()
        {
            var item = new ObjectInfo(Guid.NewGuid(), "text", 10, 10, 100, 30, 0, "a\u0000b\u0008c\u001Fd\ne\tf", null, "#336699", 14, 1);
            var svg = PageRenderer.Svg("pages", "blank", [], [item]);
            Assert.Contains(">abcd\ne\tf<", svg, StringComparison.Ordinal);
            Assert.DoesNotContain(svg, character => character < ' ' && character is not ('\n' or '\t'));
            System.Xml.Linq.XDocument.Parse(svg);
        }

        [Fact]
        public void Characters_xml_does_not_allow_are_dropped_and_an_emoji_stays()
        {
            var item = new ObjectInfo(Guid.NewGuid(), "text", 10, 10, 100, 30, 0, "a\uFFFEb\uFFFFc\uD800d\U0001F600e", null, "#336699", 14, 1);
            var svg = PageRenderer.Svg("pages", "blank", [], [item]);
            Assert.Contains(">abcd\U0001F600e<", svg, StringComparison.Ordinal);
            System.Xml.Linq.XDocument.Parse(svg);
        }

        [Fact]
        public void The_folder_path_of_a_notebook_walks_up_and_stops_at_a_gap_or_a_circle()
        {
            var top = new SubjectInfo(Guid.NewGuid(), "Schule", "#000000", "book", 0, null, false);
            var sub = top with { Id = Guid.NewGuid(), Name = "Mathe", ParentId = top.Id };
            var lost = top with { Id = Guid.NewGuid(), Name = "Verwaist", ParentId = Guid.NewGuid() };
            var byId = new[] { top, sub, lost }.ToDictionary(item => item.Id);
            Assert.Equal(["Schule", "Mathe"], FolderPath.Names(byId, sub.Id));
            Assert.Equal(["Verwaist"], FolderPath.Names(byId, lost.Id));
            Assert.Empty(FolderPath.Names(byId, null));
            Assert.Empty(FolderPath.Names(byId, Guid.NewGuid()));
            Assert.Equal("Schule / Mathe", FolderPath.Of(sub, byId));
            byId[top.Id] = top with { ParentId = sub.Id };
            Assert.Equal(["Schule", "Mathe"], FolderPath.Names(byId, sub.Id));
        }

        private sealed class FixedTime(DateTimeOffset now) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => now;
        }

        [RequiresDatabaseFact]
        public async Task The_manifest_takes_its_time_from_the_clock_of_the_app()
        {
            await using var scene = await StartAsync();
            var services = scene.Host.Services;
            var export = new OpenFormatExport(services.GetRequiredService<Libraries>(), services.GetRequiredService<AssetService>(), new FixedTime(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
            using var output = new MemoryStream();
            Assert.True(await export.WriteAsync(output, scene.AdaId, null, default));
            output.Position = 0;
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Contains("2026-01-02T03:04:05", Text(zip, "manifest.json"), StringComparison.Ordinal);
        }

        [Fact]
        public void A_name_for_a_folder_never_leaves_the_folder_and_is_never_empty()
        {
            Assert.Equal("brueche-uebung-1", OpenFormatExport.Slug("Brüche: Übung 1"));
            Assert.Equal("heft", OpenFormatExport.Slug("../../etc/passwd  "[..0]));
            Assert.DoesNotContain("/", OpenFormatExport.Slug("../../etc/passwd"), StringComparison.Ordinal);
            Assert.DoesNotContain("..", OpenFormatExport.Slug("a..b\\c"), StringComparison.Ordinal);
            Assert.Equal(40, OpenFormatExport.Slug(new string('a', 100)).Length);
            Assert.Equal("school-notes-2026-11-29.zip", OpenFormatExport.FileName(null, new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero)));
        }
    }
}
