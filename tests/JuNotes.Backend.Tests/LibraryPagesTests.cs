using JuNotes.Backend.Assets;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using Base.Accounts;
using JuNotes.Frontend;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Security of the library pages (CLAUDE.md rule 6): two people, A and B. Each has a subject, a notebook and a page with handwriting text. What one person's pages show of the other
    // is nothing; an id of the other is a 404 like one that does not exist; a notebook shared with A shows and after the revoke it is gone again.
    public partial class LibraryPagesTests
    {
        private static readonly Guid SubjectA = Guid.Parse("60000000-0000-0000-0000-00000000000a");
        private static readonly Guid NotebookA = Guid.Parse("60000000-0000-0000-0000-0000000000a1");
        private static readonly Guid PageA = Guid.Parse("60000000-0000-0000-0000-0000000000a2");
        private static readonly Guid SubjectB = Guid.Parse("60000000-0000-0000-0000-00000000000b");
        private static readonly Guid NotebookB = Guid.Parse("60000000-0000-0000-0000-0000000000b1");
        private static readonly Guid PageB = Guid.Parse("60000000-0000-0000-0000-0000000000b2");

        private static Uri Url(string path) => new(path, UriKind.Relative);

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private sealed record Scene(AdminHost Host, TestDatabase Database, FakeCodex Fake, Guid A, HttpClient AClient, Guid B, HttpClient BClient);

        private static async Task<Scene> StartAsync()
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var host = new AdminHost(database, fake.Executable);
            var (a, aClient) = await host.SignedInPersonAsync("member");
            var (b, bClient) = await host.SignedInPersonAsync("member");
            var sync = host.Services.GetRequiredService<SyncService>();
            await sync.PushAsync(new PushRequest(
            [
                Row("subject", SubjectA, null, """{"name":"Fach-Alpha","color":"#0a84ff","symbol":"book","sort":0}"""),
                Row("notebook", NotebookA, SubjectA, """{"title":"Heft-Alpha","type":"pages","template":"ruled","createdAt":"2026-11-10T08:00:00Z"}"""),
                Row("page", PageA, NotebookA, """{"sort":"a","recognizedText":"das Wort Wasserfall steht hier"}"""),
            ]), new SyncOwner(a, "ada", "test"), null, default);
            await sync.PushAsync(new PushRequest(
            [
                Row("subject", SubjectB, null, """{"name":"Fach-Beta","color":"#ff9f0a","symbol":"book","sort":0}"""),
                Row("notebook", NotebookB, SubjectB, """{"title":"Heft-Beta","type":"pages","template":"ruled","createdAt":"2026-11-11T08:00:00Z"}"""),
                Row("page", PageB, NotebookB, """{"sort":"a","recognizedText":"das Wort Wasserstoff steht hier"}"""),
            ]), new SyncOwner(b, "ben", "test"), null, default);
            return new Scene(host, database, fake, a, aClient, b, bClient);
        }

        private static async Task EndAsync(Scene scene)
        {
            scene.Host.Dispose();
            scene.Fake.Dispose();
            await scene.Database.DisposeAsync();
        }

        private static async Task<string> BodyAsync(HttpClient client, string path)
        {
            var response = await client.GetAsync(Url(path));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        private static async Task NotFoundAsync(HttpClient client, params string[] paths)
        {
            foreach (var path in paths)
            {
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url(path))).StatusCode);
            }
        }

        [RequiresDatabaseFact]
        public async Task Every_person_sees_only_their_own_start_page_subject_notebook_page_and_search()
        {
            var scene = await StartAsync();
            try
            {
                var start = await BodyAsync(scene.AClient, "/");
                Assert.Contains("Heft-Alpha", start, StringComparison.Ordinal);
                Assert.Contains("Fach-Alpha", start, StringComparison.Ordinal);
                Assert.DoesNotContain("Beta", start, StringComparison.Ordinal);

                Assert.Contains("Heft-Alpha", await BodyAsync(scene.AClient, $"/subjects/{SubjectA}"), StringComparison.Ordinal);
                Assert.Contains($"/files/pages/{PageA}", await BodyAsync(scene.AClient, $"/notebooks/{NotebookA}"), StringComparison.Ordinal);
                Assert.Equal($"/notebooks/{NotebookA}?page=1#nb-p1", await LeadsToAsync(scene.AClient, $"/pages/{PageA}"));

                var other = await BodyAsync(scene.BClient, "/");
                Assert.Contains("Heft-Beta", other, StringComparison.Ordinal);
                Assert.DoesNotContain("Alpha", other, StringComparison.Ordinal);

                // the handwriting search and the names: A finds A's, never B's
                var hits = await BodyAsync(scene.AClient, "/search?q=Wasser");
                Assert.Contains($"/pages/{PageA}", hits, StringComparison.Ordinal);
                Assert.DoesNotContain(PageB.ToString(), hits, StringComparison.Ordinal);
                var names = await BodyAsync(scene.AClient, "/search?q=Beta");
                Assert.DoesNotContain(NotebookB.ToString(), names, StringComparison.Ordinal);
                Assert.DoesNotContain(SubjectB.ToString(), names, StringComparison.Ordinal);
                Assert.Contains("Heft-Beta", await BodyAsync(scene.BClient, "/search?q=Beta"), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task The_id_of_somebody_elses_subject_notebook_or_page_is_a_404_like_one_that_is_not_there()
        {
            var scene = await StartAsync();
            try
            {
                await NotFoundAsync(scene.AClient, $"/subjects/{SubjectB}", $"/notebooks/{NotebookB}", $"/notebooks/{NotebookB}/full", $"/pages/{PageB}", $"/files/pages/{PageB}", $"/files/notebooks/{NotebookB}/face",
                    $"/subjects/{Guid.NewGuid()}", $"/notebooks/{Guid.NewGuid()}", $"/pages/{Guid.NewGuid()}");
                await NotFoundAsync(scene.BClient, $"/subjects/{SubjectA}", $"/notebooks/{NotebookA}", $"/pages/{PageA}", $"/files/notebooks/{NotebookA}/face");
                // a notebook of one's own has a face: a picture the file answer sends
                var face = await scene.AClient.GetAsync(Url($"/files/notebooks/{NotebookA}/face"));
                Assert.Equal(HttpStatusCode.OK, face.StatusCode);
                Assert.Equal("image/svg+xml", face.Content.Headers.ContentType?.MediaType);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_shared_with_a_person_shows_for_them_and_is_a_404_again_after_the_revoke()
        {
            var scene = await StartAsync();
            try
            {
                var shares = scene.Host.Services.GetRequiredService<ShareStore>();
                var (_, share) = await shares.CreateAsync(scene.B, NotebookB, scene.A, ShareModes.Read, default);
                Assert.NotNull(share);

                var start = await BodyAsync(scene.AClient, "/");
                Assert.Contains("href=\"/shared\"", start, StringComparison.Ordinal);
                Assert.DoesNotContain("Fach-Beta", start, StringComparison.Ordinal);
                Assert.Contains("Heft-Beta", await BodyAsync(scene.AClient, "/shared"), StringComparison.Ordinal);
                Assert.Contains($"/files/pages/{PageB}", await BodyAsync(scene.AClient, $"/notebooks/{NotebookB}"), StringComparison.Ordinal);
                // the full screen of a shared notebook, without the download (only the owner exports)
                var full = await BodyAsync(scene.AClient, $"/notebooks/{NotebookB}/full");
                Assert.Contains($"/files/pages/{PageB}", full, StringComparison.Ordinal);
                Assert.DoesNotContain("/export", full, StringComparison.Ordinal);
                Assert.Equal($"/notebooks/{NotebookB}?page=1#nb-p1", await LeadsToAsync(scene.AClient, $"/pages/{PageB}"));
                Assert.Contains($"/pages/{PageB}", await BodyAsync(scene.AClient, "/search?q=Wasserstoff"), StringComparison.Ordinal);
                Assert.Equal(HttpStatusCode.OK, (await scene.AClient.GetAsync(Url($"/files/notebooks/{NotebookB}/face"))).StatusCode);
                // a share is for the notebook only: B's subject stays closed
                await NotFoundAsync(scene.AClient, $"/subjects/{SubjectB}");

                Assert.NotNull(await shares.RevokeAsync(scene.B, share!.Id, default));

                Assert.DoesNotContain("href=\"/shared\"", await BodyAsync(scene.AClient, "/"), StringComparison.Ordinal);
                Assert.DoesNotContain("Heft-Beta", await BodyAsync(scene.AClient, "/shared"), StringComparison.Ordinal);
                await NotFoundAsync(scene.AClient, $"/notebooks/{NotebookB}", $"/notebooks/{NotebookB}/full", $"/notebooks/{NotebookB}?page=1", $"/pages/{PageB}", $"/files/pages/{PageB}", $"/files/notebooks/{NotebookB}/face");
                Assert.DoesNotContain(PageB.ToString(), await BodyAsync(scene.AClient, "/search?q=Wasserstoff"), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task The_text_of_a_title_never_becomes_markup_and_a_person_without_a_session_gets_no_page()
        {
            var scene = await StartAsync();
            try
            {
                await scene.Host.Services.GetRequiredService<SyncService>().PushAsync(new PushRequest(
                [
                    Row("notebook", Guid.Parse("60000000-0000-0000-0000-0000000000a3"), null, """{"title":"<script>x()</script>","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z","cover":{"style":"color","colorA":"#12345\"/><script>","colorB":"#000000"}}"""),
                ]), new SyncOwner(scene.A, "ada", "test"), null, default);
                var start = await BodyAsync(scene.AClient, "/");
                Assert.DoesNotContain("<script>x()", start, StringComparison.Ordinal);
                var face = await (await scene.AClient.GetAsync(Url("/files/notebooks/60000000-0000-0000-0000-0000000000a3/face"))).Content.ReadAsStringAsync();
                Assert.DoesNotContain("<script", face, StringComparison.Ordinal);
                Assert.DoesNotContain("x()</script>", face, StringComparison.Ordinal);

                using var anonymous = scene.Host.Browser();
                foreach (var path in new[] { "/", "/search?q=a", $"/notebooks/{NotebookA}", $"/pages/{PageA}", $"/subjects/{SubjectA}" })
                {
                    var answer = await anonymous.GetAsync(Url(path));
                    Assert.NotEqual(HttpStatusCode.OK, answer.StatusCode);
                }

                Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url($"/files/notebooks/{NotebookA}/face"))).StatusCode);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        private static async Task PushAsync(Scene scene, Guid person, string name, params SyncChange[] rows) =>
            await scene.Host.Services.GetRequiredService<SyncService>().PushAsync(new PushRequest(rows), new SyncOwner(person, name, "test"), null, default);

        [RequiresDatabaseFact]
        public async Task A_locked_notebook_is_a_tile_with_a_lock_for_its_owner_and_nothing_for_anybody_else()
        {
            var scene = await StartAsync();
            try
            {
                var locked = Guid.Parse("60000000-0000-0000-0000-0000000000a5");
                var lockedPage = Guid.Parse("60000000-0000-0000-0000-0000000000a6");
                var lockedB = Guid.Parse("60000000-0000-0000-0000-0000000000b5");
                var lockedPageB = Guid.Parse("60000000-0000-0000-0000-0000000000b6");
                await PushAsync(scene, scene.A, "ada", Row("notebook", locked, null, """{"title":"Heft-Gesperrt","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z","locked":true}"""),
                    Row("page", lockedPage, locked, """{"sort":"a","recognizedText":"Geheimnis"}"""));
                await PushAsync(scene, scene.B, "ben", Row("notebook", lockedB, null, """{"title":"Beta-Gesperrt","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z","locked":true}"""),
                    Row("page", lockedPageB, lockedB, """{"sort":"a"}"""));

                // the owner: the title, no picture, a plain locked page, no page pictures, no files
                var start = await BodyAsync(scene.AClient, "/");
                Assert.Contains("Heft-Gesperrt", start, StringComparison.Ordinal);
                Assert.DoesNotContain($"/files/notebooks/{locked}/face", start, StringComparison.Ordinal);
                var notebook = await BodyAsync(scene.AClient, $"/notebooks/{locked}");
                Assert.Contains("locked-note", notebook, StringComparison.Ordinal);
                Assert.DoesNotContain("/files/pages/", notebook, StringComparison.Ordinal);
                var page = await BodyAsync(scene.AClient, $"/pages/{lockedPage}");
                Assert.Contains("locked-note", page, StringComparison.Ordinal);
                Assert.DoesNotContain("/files/pages/", page, StringComparison.Ordinal);
                await NotFoundAsync(scene.AClient, $"/files/pages/{lockedPage}", $"/files/notebooks/{locked}/face", $"/files/notebooks/{locked}/cover");
                Assert.DoesNotContain(locked.ToString(), await BodyAsync(scene.AClient, "/search?q=Gesperrt"), StringComparison.Ordinal);
                Assert.DoesNotContain(lockedPage.ToString(), await BodyAsync(scene.AClient, "/search?q=Geheimnis"), StringComparison.Ordinal);

                // shared with somebody else: it does not exist for them
                var shares = scene.Host.Services.GetRequiredService<ShareStore>();
                Assert.NotNull((await shares.CreateAsync(scene.B, lockedB, scene.A, ShareModes.Read, default)).Share);
                Assert.DoesNotContain("Beta-Gesperrt", await BodyAsync(scene.AClient, "/"), StringComparison.Ordinal);
                Assert.DoesNotContain("Beta-Gesperrt", await BodyAsync(scene.AClient, "/shared"), StringComparison.Ordinal);
                await NotFoundAsync(scene.AClient, $"/notebooks/{lockedB}", $"/notebooks/{lockedB}/full", $"/pages/{lockedPageB}", $"/files/pages/{lockedPageB}", $"/files/notebooks/{lockedB}/face");
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task The_loose_shared_and_subject_lists_show_only_what_is_the_persons_own_or_shared_with_them_now()
        {
            var scene = await StartAsync();
            try
            {
                var looseA = Guid.Parse("60000000-0000-0000-0000-0000000000c1");
                var looseB = Guid.Parse("60000000-0000-0000-0000-0000000000c2");
                await PushAsync(scene, scene.A, "ada", Row("notebook", looseA, null, """{"title":"Lose-Alpha","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""));
                await PushAsync(scene, scene.B, "ben", Row("notebook", looseB, null, """{"title":"Lose-Beta","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""));

                var loose = await BodyAsync(scene.BClient, "/loose");
                Assert.Contains("Lose-Beta", loose, StringComparison.Ordinal);
                Assert.DoesNotContain("Alpha", loose, StringComparison.Ordinal);
                await NotFoundAsync(scene.BClient, $"/subjects/{SubjectA}");
                Assert.DoesNotContain("Alpha", await BodyAsync(scene.BClient, "/shared"), StringComparison.Ordinal);

                // B shares one of two notebooks with A; A's /shared shows exactly that one, and nothing after the revoke
                var shares = scene.Host.Services.GetRequiredService<ShareStore>();
                var (_, share) = await shares.CreateAsync(scene.B, looseB, scene.A, ShareModes.Read, default);
                Assert.NotNull(share);
                var shared = await BodyAsync(scene.AClient, "/shared");
                Assert.Contains("Lose-Beta", shared, StringComparison.Ordinal);
                Assert.DoesNotContain("Heft-Beta", shared, StringComparison.Ordinal);
                Assert.DoesNotContain("Lose-Beta", await BodyAsync(scene.AClient, "/loose"), StringComparison.Ordinal);
                Assert.NotNull(await shares.RevokeAsync(scene.B, share!.Id, default));
                Assert.DoesNotContain("Lose-Beta", await BodyAsync(scene.AClient, "/shared"), StringComparison.Ordinal);

                using var anonymous = scene.Host.Browser();
                foreach (var path in new[] { "/loose", "/shared" })
                {
                    Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync(Url(path))).StatusCode);
                }
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task Another_persons_id_as_the_cursor_of_a_list_starts_at_the_top_of_the_own_list_and_shows_none_of_theirs()
        {
            var scene = await StartAsync();
            try
            {
                var looseA = Guid.Parse("62000000-0000-0000-0000-0000000000a1");
                var looseB = Guid.Parse("62000000-0000-0000-0000-0000000000b1");
                var sharedB = Guid.Parse("62000000-0000-0000-0000-0000000000b2");
                await PushAsync(scene, scene.A, "ada", Row("notebook", looseA, null, """{"title":"Lose-Eigen","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""));
                await PushAsync(scene, scene.B, "ben", Row("notebook", looseB, null, """{"title":"Lose-Fremd","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""),
                    Row("notebook", sharedB, null, """{"title":"Geteilt-Fremd","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""));
                var (_, share) = await scene.Host.Services.GetRequiredService<ShareStore>().CreateAsync(scene.B, sharedB, scene.A, ShareModes.Read, default);
                Assert.NotNull(share);

                // B's notebook ids, and one of A's own lists' ids on another list, are not in the list asked: the list starts at the top
                var loose = await BodyAsync(scene.AClient, $"/loose?after={looseB}");
                Assert.Contains("Lose-Eigen", loose, StringComparison.Ordinal);
                Assert.DoesNotContain("Lose-Fremd", loose, StringComparison.Ordinal);
                var shared = await BodyAsync(scene.AClient, $"/shared?after={looseB}");
                Assert.Contains("Geteilt-Fremd", shared, StringComparison.Ordinal);
                Assert.DoesNotContain("Lose-Fremd", shared, StringComparison.Ordinal);
                var subject = await BodyAsync(scene.AClient, $"/subjects/{SubjectA}?after={NotebookB}");
                Assert.Contains("Heft-Alpha", subject, StringComparison.Ordinal);
                Assert.DoesNotContain("Heft-Beta", subject, StringComparison.Ordinal);
                Assert.DoesNotContain("Lose-Eigen", await BodyAsync(scene.AClient, $"/shared?after={looseA}"), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task Fifty_loose_notebooks_come_out_over_three_pages_without_loss_or_repeat_and_the_start_page_links_to_all()
        {
            var scene = await StartAsync();
            try
            {
                var rows = Enumerable.Range(0, 50).Select(n => Row("notebook", Guid.Parse($"61000000-0000-0000-0000-{n:D12}"), null, $$"""{"title":"Los-{{n:D2}}","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}""")).ToArray();
                await PushAsync(scene, scene.A, "ada", rows);

                var seen = new List<string>();
                var path = "/loose";
                var pages = 0;
                while (path is not null)
                {
                    var body = await BodyAsync(scene.AClient, path);
                    pages++;
                    var ids = System.Text.RegularExpressions.Regex.Matches(body, "/notebooks/(61000000-0000-0000-0000-[0-9]{12})").Select(m => m.Groups[1].Value).Distinct().ToList();
                    Assert.True(ids.Count <= 24, "more than 24 on a page");
                    seen.AddRange(ids);
                    var next = System.Text.RegularExpressions.Regex.Match(body, "href=\"(/loose\\?after=[0-9a-f-]{36})\"");
                    path = next.Success ? next.Groups[1].Value : null;
                    Assert.True(pages <= 3, "more than three pages");
                }

                Assert.Equal(3, pages);
                Assert.Equal(50, seen.Count);
                Assert.Equal(50, seen.Distinct().Count());

                var start = await BodyAsync(scene.AClient, "/");
                Assert.Contains("href=\"/loose\"", start, StringComparison.Ordinal);
                // the loose ones are a row that leads to /loose; only the 8 of "recently used" are tiles, never the 50
                var tiles = System.Text.RegularExpressions.Regex.Matches(start, "/notebooks/(61000000-0000-0000-0000-[0-9]{12})").Select(m => m.Groups[1].Value).Distinct().Count();
                Assert.InRange(tiles, 1, 8);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1];

        // L2 (DECISIONS 33): a locked notebook gives no content on the web, also not to its owner: no export of it, and a file only locked notebooks use is a 404 by id.
        [RequiresDatabaseFact]
        public async Task A_locked_notebook_is_not_exported_and_a_file_only_locked_notebooks_use_is_a_404_for_its_owner()
        {
            var scene = await StartAsync();
            try
            {
                var lockedBook = Guid.Parse("60000000-0000-0000-0000-0000000000a5");
                var lockedPage = Guid.Parse("60000000-0000-0000-0000-0000000000a6");
                var onlyLocked = Guid.Parse("60000000-0000-0000-0000-0000000000f1");
                var both = Guid.Parse("60000000-0000-0000-0000-0000000000f2");
                var loose = Guid.Parse("60000000-0000-0000-0000-0000000000f3");
                var ofB = Guid.Parse("60000000-0000-0000-0000-0000000000f4");
                var assets = scene.Host.Services.GetRequiredService<AssetService>();
                foreach (var (file, owner) in new[] { (onlyLocked, scene.A), (both, scene.A), (loose, scene.A), (ofB, scene.B) })
                {
                    Assert.True(await assets.SaveAsync(file, new MemoryStream(Jpeg), owner, default));
                }

                await PushAsync(scene, scene.A, "ada",
                    Row("notebook", lockedBook, null, """{"title":"Heft-Gesperrt","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z","locked":true}"""),
                    Row("page", lockedPage, lockedBook, $$$"""{"sort":"a","content":{"type":"scan","assetID":"{{{onlyLocked}}}"}}"""),
                    Row("page", Guid.Parse("60000000-0000-0000-0000-0000000000a8"), lockedBook, $$$"""{"sort":"b","content":{"type":"scan","assetID":"{{{both}}}"}}"""),
                    Row("page", Guid.Parse("60000000-0000-0000-0000-0000000000a9"), NotebookA, $$$"""{"sort":"b","content":{"type":"scan","assetID":"{{{both}}}"}}"""));
                await PushAsync(scene, scene.B, "ben", Row("page", Guid.Parse("60000000-0000-0000-0000-0000000000b8"), NotebookB, $$$"""{"sort":"b","content":{"type":"scan","assetID":"{{{ofB}}}"}}"""));

                async Task<HttpStatusCode> CodeAsync(HttpClient client, string path) => (await client.GetAsync(Url(path))).StatusCode;
                Assert.Equal(HttpStatusCode.NotFound, await CodeAsync(scene.AClient, $"/files/assets/{onlyLocked}"));
                Assert.Equal(HttpStatusCode.OK, await CodeAsync(scene.AClient, $"/files/assets/{both}"));
                Assert.Equal(HttpStatusCode.OK, await CodeAsync(scene.AClient, $"/files/assets/{loose}"));
                // nobody else gets her files, locked or not
                Assert.Equal(HttpStatusCode.NotFound, await CodeAsync(scene.BClient, $"/files/assets/{onlyLocked}"));
                Assert.Equal(HttpStatusCode.OK, await CodeAsync(scene.BClient, $"/files/assets/{ofB}"));

                Assert.Equal(HttpStatusCode.NotFound, await CodeAsync(scene.AClient, $"/files/notebooks/{lockedBook}/export"));
                Assert.Equal(HttpStatusCode.OK, await CodeAsync(scene.AClient, $"/files/notebooks/{NotebookA}/export"));
                var all = await scene.AClient.GetAsync(Url("/files/export"));
                Assert.Equal(HttpStatusCode.OK, all.StatusCode);
                using var zip = new ZipArchive(new MemoryStream(await all.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
                var names = string.Join('\n', zip.Entries.Select(entry => entry.FullName));
                Assert.Contains("notebooks/", names, StringComparison.Ordinal);
                Assert.DoesNotContain("heft-gesperrt", names, StringComparison.Ordinal);
                Assert.DoesNotContain(onlyLocked.ToString("N"), names, StringComparison.Ordinal);
                using var manifest = new StreamReader(zip.GetEntry("manifest.json")!.Open());
                Assert.DoesNotContain("Heft-Gesperrt", await manifest.ReadToEndAsync(), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        // L3: the scan the page was written on is under the strokes in the page picture; a PDF page says on the web page that it is a PDF.
        [RequiresDatabaseFact]
        public async Task The_picture_of_a_scan_page_holds_the_scan_and_a_pdf_page_says_it_is_a_pdf_on_the_ipad()
        {
            var scene = await StartAsync();
            try
            {
                var scanPage = Guid.Parse("60000000-0000-0000-0000-0000000000a3");
                var pdfPage = Guid.Parse("60000000-0000-0000-0000-0000000000a4");
                var scan = Guid.Parse("60000000-0000-0000-0000-0000000000f5");
                Assert.True(await scene.Host.Services.GetRequiredService<AssetService>().SaveAsync(scan, new MemoryStream(Jpeg), scene.A, default));
                await PushAsync(scene, scene.A, "ada",
                    Row("page", scanPage, NotebookA, $$$"""{"sort":"b","content":{"type":"scan","assetID":"{{{scan}}}"}}"""));

                var picture = await BodyAsync(scene.AClient, $"/files/pages/{scanPage}");
                Assert.Contains("href=\"data:image/jpeg;base64," + Convert.ToBase64String(Jpeg) + "\"", picture, StringComparison.Ordinal);
                Assert.DoesNotContain("/api/", picture, StringComparison.Ordinal);
                Assert.DoesNotContain("iPad", await BodyAsync(scene.AClient, $"/notebooks/{NotebookA}?page=1"), StringComparison.Ordinal);
                await PushAsync(scene, scene.A, "ada", Row("page", pdfPage, NotebookA, $$$"""{"sort":"c","content":{"type":"pdf","assetID":"{{{scan}}}","pageIndex":0}}"""));
                Assert.Contains("iPad", await BodyAsync(scene.AClient, $"/notebooks/{NotebookA}?page=1"), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        // L6: a term longer than the limit is cut to it and searched, not answered with nothing.
        [RequiresDatabaseFact]
        public async Task A_search_term_longer_than_the_limit_is_cut_and_searched()
        {
            var scene = await StartAsync();
            try
            {
                var title = new string('q', HandwritingSearch.MaxTerm);
                await PushAsync(scene, scene.A, "ada", Row("notebook", Guid.Parse("60000000-0000-0000-0000-0000000000a3"), null, $$"""{"title":"{{title}}","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""));
                Assert.Contains("/notebooks/60000000-0000-0000-0000-0000000000a3", await BodyAsync(scene.AClient, "/search?q=" + title + new string('q', 50)), StringComparison.Ordinal);
                Assert.DoesNotContain("/notebooks/60000000-0000-0000-0000-0000000000a3", await BodyAsync(scene.BClient, "/search?q=" + title + new string('q', 50)), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [Fact]
        public void The_cover_art_drops_characters_xml_does_not_allow()
        {
            var notebook = new NotebookInfo(Guid.NewGuid(), null, "ABC\u0001DEFGHIJ\U0001F600\U0001F600X", "pages", "ruled", null, new CoverInfo("color", "#336699", "#336699", null, "\u0001\U0001F600", Title: "big"));   // a plain cover draws the title only when a title mode is asked for
            var svg = CoverArt.Svg(notebook.Cover, "#8e8e93", notebook.Title);

            var document = System.Xml.Linq.XDocument.Parse(svg);   // well-formed
            Assert.DoesNotContain('\u0001', svg);
            Assert.Contains("ABCDEFGHIJ", svg, StringComparison.Ordinal);
            Assert.NotNull(document.Root);
        }

        [RequiresDatabaseFact]
        public async Task The_cursor_stays_inside_the_whiteboard_and_a_page_address_goes_when_the_share_goes()
        {
            var scene = await StartAsync();
            try
            {
                var other = Guid.Parse("60000000-0000-0000-0000-0000000000a7");
                var otherPage = Guid.Parse("60000000-0000-0000-0000-0000000000a8");
                var second = Guid.Parse("60000000-0000-0000-0000-0000000000b3");
                await PushAsync(scene, scene.A, "ada", Row("notebook", other, SubjectA, """{"title":"Heft-Zwei","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""), Row("page", otherPage, other, """{"sort":"a"}"""));
                await PushAsync(scene, scene.B, "ben", Row("page", second, NotebookB, """{"sort":"b"}"""));
                var board = Guid.Parse("60000000-0000-0000-0000-0000000000a9");
                var boardPage = Guid.Parse("60000000-0000-0000-0000-0000000000aa");
                await PushAsync(scene, scene.A, "ada", Row("notebook", board, null, """{"title":"Tafel","type":"whiteboard","template":"blank","createdAt":"2026-11-12T08:00:00Z"}"""), Row("page", boardPage, board, """{"sort":"a"}"""));

                // after= names a page of another notebook or of another person: nothing leaks, the list starts at the top
                foreach (var after in new[] { PageB, otherPage, Guid.NewGuid() })
                {
                    var body = await BodyAsync(scene.AClient, $"/notebooks/{board}?after={after}");
                    Assert.Contains($"/pages/{boardPage}", body, StringComparison.Ordinal);
                    Assert.DoesNotContain(PageB.ToString(), body, StringComparison.Ordinal);
                    Assert.DoesNotContain(otherPage.ToString(), body, StringComparison.Ordinal);
                }

                var shares = scene.Host.Services.GetRequiredService<ShareStore>();
                var (_, share) = await shares.CreateAsync(scene.B, NotebookB, scene.A, ShareModes.Read, default);
                Assert.Equal($"/notebooks/{NotebookB}?page=2#nb-p2", await LeadsToAsync(scene.AClient, $"/pages/{second}"));
                Assert.NotNull(await shares.RevokeAsync(scene.B, share!.Id, default));
                await NotFoundAsync(scene.AClient, $"/pages/{PageB}", $"/pages/{second}", $"/files/pages/{second}");
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task A_share_of_a_blocked_owner_shows_nothing_and_percent_and_underscore_in_a_search_mean_themselves()
        {
            var scene = await StartAsync();
            try
            {
                var shares = scene.Host.Services.GetRequiredService<ShareStore>();
                Assert.NotNull((await shares.CreateAsync(scene.B, NotebookB, scene.A, ShareModes.Read, default)).Share);
                Assert.Contains("Heft-Beta", await BodyAsync(scene.AClient, "/shared"), StringComparison.Ordinal);
                await scene.Host.Services.GetRequiredService<UserStore>().SetStateAsync(scene.B, PersonState.Blocked);
                Assert.DoesNotContain("href=\"/shared\"", await BodyAsync(scene.AClient, "/"), StringComparison.Ordinal);
                Assert.DoesNotContain("Heft-Beta", await BodyAsync(scene.AClient, "/shared"), StringComparison.Ordinal);
                await NotFoundAsync(scene.AClient, $"/notebooks/{NotebookB}", $"/pages/{PageB}", $"/files/pages/{PageB}");
                Assert.DoesNotContain(PageB.ToString(), await BodyAsync(scene.AClient, "/search?q=Wasserstoff"), StringComparison.Ordinal);

                var percent = Guid.Parse("60000000-0000-0000-0000-0000000000c1");
                var plain = Guid.Parse("60000000-0000-0000-0000-0000000000c2");
                var under = Guid.Parse("60000000-0000-0000-0000-0000000000c3");
                var other = Guid.Parse("60000000-0000-0000-0000-0000000000c4");
                await PushAsync(scene, scene.A, "ada", Row("page", percent, NotebookA, """{"sort":"b","recognizedText":"Zinsen 5% pro Jahr"}"""), Row("page", plain, NotebookA, """{"sort":"c","recognizedText":"Zinsen 5x pro Jahr"}"""),
                    Row("page", under, NotebookA, """{"sort":"d","recognizedText":"Feld a_b hier"}"""), Row("page", other, NotebookA, """{"sort":"e","recognizedText":"Feld axb hier"}"""));
                var withPercent = await BodyAsync(scene.AClient, "/search?q=5%25");
                Assert.Contains($"/pages/{percent}", withPercent, StringComparison.Ordinal);
                Assert.DoesNotContain($"/pages/{plain}", withPercent, StringComparison.Ordinal);
                var withUnderscore = await BodyAsync(scene.AClient, "/search?q=a_b");
                Assert.Contains($"/pages/{under}", withUnderscore, StringComparison.Ordinal);
                Assert.DoesNotContain($"/pages/{other}", withUnderscore, StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }
    }
}
