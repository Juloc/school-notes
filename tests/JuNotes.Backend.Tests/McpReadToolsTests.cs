using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Service.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The six read tools of the tool door (POST /api/mcp/v1, TOOL-01), as people use them: with an access token. Three people: A and B and a third, C. A has notebooks in folders (one of them marked as holding data
    // about children, one lying in a marked folder), B has one shared with A... and the other way round; C's notebook is nobody's but C's. Every tool: own rows readable, a shared notebook readable by the recipient, a
    // third person's notebook is "not_found", the AI switch off answers ai_off, and a notebook of children's data never gives text.
    public sealed class McpReadToolsTests
    {
        private static readonly Guid FolderA = Guid.Parse("70000000-0000-0000-0000-00000000000a");
        private static readonly Guid FolderKids = Guid.Parse("70000000-0000-0000-0000-00000000000c");
        private static readonly Guid NotebookA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");
        private static readonly Guid PageA1 = Guid.Parse("70000000-0000-0000-0000-0000000000a2");
        private static readonly Guid PageA2 = Guid.Parse("70000000-0000-0000-0000-0000000000a3");
        private static readonly Guid NotebookKid = Guid.Parse("70000000-0000-0000-0000-0000000000c1");
        private static readonly Guid PageKid = Guid.Parse("70000000-0000-0000-0000-0000000000c2");
        private static readonly Guid NotebookInKidsFolder = Guid.Parse("70000000-0000-0000-0000-0000000000d1");
        private static readonly Guid PageInKidsFolder = Guid.Parse("70000000-0000-0000-0000-0000000000d2");
        private static readonly Guid NotebookB = Guid.Parse("70000000-0000-0000-0000-0000000000b1");
        private static readonly Guid PageB = Guid.Parse("70000000-0000-0000-0000-0000000000b2");
        private static readonly Guid NotebookC = Guid.Parse("70000000-0000-0000-0000-0000000000e1");
        private static readonly Guid PageC = Guid.Parse("70000000-0000-0000-0000-0000000000e2");

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private sealed record Scene(AdminHost Host, TestDatabase Database, FakeCodex Fake, Guid A, string AToken, Guid B, string BToken, Guid C, string CToken) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                Fake.Dispose();
                await Database.DisposeAsync();
            }
        }

        private static async Task<string> TokenAsync(AdminHost host, Guid person)
        {
            var data = host.Services.GetRequiredService<DataSources>();
            await using var tx = await SqlTx.BeginAsync(data.Write, default);
            var made = await host.Services.GetRequiredService<AccessTokenStore>().CreateAsync(tx, person, person, "tests", 30, readOnly: true, DateTimeOffset.UtcNow, default);
            await tx.CommitAsync(default);
            return made!.Token;
        }

        private static async Task<Scene> StartAsync()
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var host = new AdminHost(database, fake.Executable);
            var (a, _) = await host.SignedInPersonAsync("member");
            var (b, _) = await host.SignedInPersonAsync("member");
            var (c, _) = await host.SignedInPersonAsync("member");
            var sync = host.Services.GetRequiredService<SyncService>();
            await sync.PushAsync(new PushRequest(
            [
                Row("subject", FolderA, null, """{"name":"Fach-Alpha","color":"#0a84ff","symbol":"book","sort":0}"""),
                Row("subject", FolderKids, null, """{"name":"Klasse-Kinder","color":"#ff9f0a","symbol":"book","sort":1,"sensitive":true}"""),
                Row("notebook", NotebookA, FolderA, """{"title":"Heft-Alpha","type":"pages","template":"ruled","createdAt":"2026-11-10T08:00:00Z","tags":["klausur"],"favorite":true}"""),
                Row("page", PageA1, NotebookA, """{"sort":"a","heading":"Anfang","bookmarked":true,"bookmarkTitle":"Start","recognizedText":"das Wort Wasserfall steht hier"}"""),
                Row("page", PageA2, NotebookA, """{"sort":"b","printedText":"Gedruckter Text"}"""),
                Row("object", Guid.Parse("70000000-0000-0000-0000-0000000000a4"), PageA2, """{"type":"text","x":10,"y":10,"width":100,"height":20,"text":"Textfeld-Alpha"}"""),
                Row("notebook", NotebookKid, FolderA, """{"title":"Heft-Kind","type":"pages","template":"ruled","createdAt":"2026-11-11T08:00:00Z","sensitive":true,"tags":["klausur"],"favorite":true}"""),
                Row("page", PageKid, NotebookKid, """{"sort":"a","recognizedText":"Geheimwort Wasserfall des Kindes"}"""),
                Row("notebook", NotebookInKidsFolder, FolderKids, """{"title":"Heft-in-Kinderordner","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""),
                Row("page", PageInKidsFolder, NotebookInKidsFolder, """{"sort":"a","recognizedText":"Geheimwort Wasserfall im Ordner"}"""),
            ]), new SyncOwner(a, "ada", "test"), null, default);
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", NotebookB, null, """{"title":"Heft-Beta","type":"pages","template":"ruled","createdAt":"2026-11-13T08:00:00Z"}"""),
                Row("page", PageB, NotebookB, """{"sort":"a","recognizedText":"Wasserstoff aus Beta"}"""),
            ]), new SyncOwner(b, "ben", "test"), null, default);
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", NotebookC, null, """{"title":"Heft-Gamma","type":"pages","template":"ruled","createdAt":"2026-11-14T08:00:00Z"}"""),
                Row("page", PageC, NotebookC, """{"sort":"a","recognizedText":"Wasserdampf aus Gamma"}"""),
            ]), new SyncOwner(c, "cy", "test"), null, default);
            return new Scene(host, database, fake, a, await TokenAsync(host, a), b, await TokenAsync(host, b), c, await TokenAsync(host, c));
        }

        private static async Task ShareAsync(Scene scene, Guid owner, Guid notebook, Guid recipient) =>
            Assert.Equal(JuNotes.Backend.Library.ShareOutcome.Created, (await scene.Host.Services.GetRequiredService<ShareStore>().CreateAsync(owner, notebook, recipient, ShareModes.Read, default)).Outcome);

        /// <summary>Calls a tool as the person of the token: the answer text as JSON (an error as {"error":code}).</summary>
        private static async Task<JsonElement> CallAsync(Scene scene, string token, string tool, object? arguments = null)
        {
            using var client = scene.Host.CreateClient();
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/mcp/v1", UriKind.Relative))
            {
                Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments = arguments ?? new { } } }), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new("Bearer", token);
            var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return JsonDocument.Parse(document.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement.Clone();
        }

        // a null is left out of the answer
        private static string? NextOf(JsonElement answer) => answer.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;

        private static string ErrorOf(JsonElement answer) => answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("error", out var code) ? code.GetString()! : string.Empty;

        [RequiresDatabaseFact]
        public async Task The_six_read_tools_are_in_the_catalogue_and_a_person_reads_their_own_notes_with_each()
        {
            await using var scene = await StartAsync();
            var folders = await CallAsync(scene, scene.AToken, "list_folders");
            Assert.Contains(folders.GetProperty("folders").EnumerateArray(), f => f.GetProperty("id").GetGuid() == FolderA && f.GetProperty("notebooks").GetInt32() == 2);
            Assert.DoesNotContain("Beta", folders.GetRawText(), StringComparison.Ordinal);

            var list = await CallAsync(scene, scene.AToken, "list_notebooks");
            Assert.Equal(3, list.GetProperty("total").GetInt32());
            Assert.DoesNotContain(NotebookB.ToString(), list.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain(NotebookC.ToString(), list.GetRawText(), StringComparison.Ordinal);

            var notebook = await CallAsync(scene, scene.AToken, "read_notebook", new { id = NotebookA });
            Assert.Equal("Heft-Alpha", notebook.GetProperty("stub").GetProperty("title").GetString());
            Assert.Equal(2, notebook.GetProperty("pages").GetInt32());
            Assert.Equal("Start", notebook.GetProperty("outline")[0].GetProperty("heading").GetString());

            var first = await CallAsync(scene, scene.AToken, "read_page_text", new { id = PageA1 });
            Assert.Contains("Wasserfall", first.GetProperty("text").GetString(), StringComparison.Ordinal);
            var second = await CallAsync(scene, scene.AToken, "read_page_text", new { id = PageA2 });
            Assert.Equal("Gedruckter Text\n\nTextfeld-Alpha", second.GetProperty("text").GetString());

            var search = await CallAsync(scene, scene.AToken, "search_notes", new { term = "Wasser" });
            Assert.Contains(search.GetProperty("pages").EnumerateArray(), hit => hit.GetProperty("pageId").GetGuid() == PageA1);
            Assert.DoesNotContain(PageB.ToString(), search.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain(PageC.ToString(), search.GetRawText(), StringComparison.Ordinal);

            var export = await CallAsync(scene, scene.AToken, "export_notebook_text", new { id = NotebookA });
            Assert.Equal(2, export.GetProperty("pages").GetArrayLength());
            Assert.Contains("Textfeld-Alpha", export.GetRawText(), StringComparison.Ordinal);
            Assert.Null(NextOf(export));
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_shared_with_another_person_is_readable_by_them_with_every_tool_and_a_third_persons_is_not_found()
        {
            await using var scene = await StartAsync();
            await ShareAsync(scene, scene.A, NotebookA, scene.B);

            var listed = await CallAsync(scene, scene.BToken, "list_notebooks", new { shared = true });
            Assert.Equal(NotebookA, listed.GetProperty("items")[0].GetProperty("id").GetGuid());
            Assert.Equal(1, (await CallAsync(scene, scene.BToken, "list_folders")).GetProperty("shared").GetInt32());
            Assert.Equal("Heft-Alpha", (await CallAsync(scene, scene.BToken, "read_notebook", new { id = NotebookA })).GetProperty("stub").GetProperty("title").GetString());
            Assert.Contains("Wasserfall", (await CallAsync(scene, scene.BToken, "read_page_text", new { id = PageA1 })).GetProperty("text").GetString(), StringComparison.Ordinal);
            Assert.Contains(PageA1.ToString(), (await CallAsync(scene, scene.BToken, "search_notes", new { term = "Wasserfall" })).GetRawText(), StringComparison.Ordinal);
            Assert.Equal(2, (await CallAsync(scene, scene.BToken, "export_notebook_text", new { id = NotebookA })).GetProperty("pages").GetArrayLength());

            // the share is for this notebook alone, with nothing of the others of A, and C (no share) sees nothing of A at all
            Assert.Equal("not_found", ErrorOf(await CallAsync(scene, scene.BToken, "read_notebook", new { id = NotebookKid })));
            foreach (var (tool, arguments) in new (string, object)[] { ("read_notebook", new { id = NotebookA }), ("export_notebook_text", new { id = NotebookA }), ("read_page_text", new { id = PageA1 }), ("read_notebook", new { id = NotebookB }), ("read_page_text", new { id = PageB }) })
            {
                Assert.Equal("not_found", ErrorOf(await CallAsync(scene, scene.CToken, tool, arguments)));
            }

            Assert.DoesNotContain("Alpha", (await CallAsync(scene, scene.CToken, "list_notebooks")).GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("Wasserfall", (await CallAsync(scene, scene.CToken, "search_notes", new { term = "Wasser" })).GetRawText(), StringComparison.Ordinal);
            // an id of somebody else's folder is the same not_found as one that is not there
            Assert.Equal("not_found", ErrorOf(await CallAsync(scene, scene.CToken, "list_notebooks", new { folder = FolderA })));
            Assert.Equal("not_found", ErrorOf(await CallAsync(scene, scene.CToken, "list_notebooks", new { folder = Guid.NewGuid() })));

            // revoked at once
            var shares = scene.Host.Services.GetRequiredService<ShareStore>();
            await shares.RevokeAsync(scene.A, (await shares.ForRecipientAsync(scene.B, default)).Single().Id, default);
            Assert.Equal("not_found", ErrorOf(await CallAsync(scene, scene.BToken, "read_notebook", new { id = NotebookA })));
        }

        [RequiresDatabaseFact]
        public async Task With_the_AI_switch_off_every_tool_answers_ai_off_for_that_person_only()
        {
            await using var scene = await StartAsync();
            await scene.Host.Services.GetRequiredService<AiSwitch>().SetAsync(scene.A, false, default);
            foreach (var (tool, arguments) in new (string, object)[] { ("list_folders", new { }), ("list_notebooks", new { }), ("read_notebook", new { id = NotebookA }), ("read_page_text", new { id = PageA1 }), ("search_notes", new { term = "Wasser" }), ("export_notebook_text", new { id = NotebookA }) })
            {
                Assert.Equal("ai_off", ErrorOf(await CallAsync(scene, scene.AToken, tool, arguments)));
            }

            Assert.Contains(PageB.ToString(), (await CallAsync(scene, scene.BToken, "search_notes", new { term = "Wasser" })).GetRawText(), StringComparison.Ordinal);
            Assert.Equal(1, (await CallAsync(scene, scene.BToken, "list_notebooks")).GetProperty("total").GetInt32());
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_of_childrens_data_or_in_a_marked_folder_gives_no_text_through_any_tool_not_even_shared()
        {
            await using var scene = await StartAsync();
            await ShareAsync(scene, scene.A, NotebookKid, scene.B);
            await ShareAsync(scene, scene.A, NotebookInKidsFolder, scene.B);
            foreach (var token in new[] { scene.AToken, scene.BToken })
            {
                var seen = new StringBuilder();
                foreach (var (notebook, page) in new[] { (NotebookKid, PageKid), (NotebookInKidsFolder, PageInKidsFolder) })
                {
                    var read = await CallAsync(scene, token, "read_notebook", new { id = notebook });
                    Assert.True(read.GetProperty("stub").GetProperty("childrenData").GetBoolean());
                    Assert.Equal(0, read.GetProperty("pages").GetInt32());
                    var text = await CallAsync(scene, token, "read_page_text", new { id = page });
                    Assert.True(text.GetProperty("notebook").GetProperty("childrenData").GetBoolean());
                    Assert.Equal(string.Empty, text.GetProperty("text").GetString());
                    var export = await CallAsync(scene, token, "export_notebook_text", new { id = notebook });
                    Assert.Equal(0, export.GetProperty("pages").GetArrayLength());
                    seen.Append(read.GetRawText()).Append(text.GetRawText()).Append(export.GetRawText());
                }

                // the list and the search show id, title and the flag; the filters on tag and favourite do not tell about them either
                var list = await CallAsync(scene, token, "list_notebooks");
                seen.Append(list.GetRawText());
                Assert.Contains(list.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == NotebookKid && item.GetProperty("childrenData").GetBoolean() && (!item.TryGetProperty("tags", out var tags) || tags.ValueKind == JsonValueKind.Null));
                seen.Append((await CallAsync(scene, token, "search_notes", new { term = "Wasserfall" })).GetRawText());
                seen.Append((await CallAsync(scene, token, "search_notes", new { term = "Heft" })).GetRawText());
                Assert.DoesNotContain("Geheimwort", seen.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain(NotebookKid.ToString(), (await CallAsync(scene, token, "list_notebooks", new { tag = "klausur" })).GetRawText(), StringComparison.Ordinal);
                Assert.DoesNotContain(NotebookKid.ToString(), (await CallAsync(scene, token, "list_notebooks", new { favourite = true })).GetRawText(), StringComparison.Ordinal);
            }

            // the plain notebook next to them still reads
            Assert.Contains("Wasserfall", (await CallAsync(scene, scene.AToken, "read_page_text", new { id = PageA1 })).GetProperty("text").GetString(), StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task The_list_pages_by_cursor_in_a_stable_order_and_a_bad_cursor_is_refused()
        {
            await using var scene = await StartAsync();
            var all = new List<Guid>();
            string? cursor = null;
            var pages = 0;
            do
            {
                var answer = await CallAsync(scene, scene.AToken, "list_notebooks", cursor is null ? new { limit = 1 } : new { limit = 1, after = cursor });
                var items = answer.GetProperty("items");
                Assert.Equal(1, items.GetArrayLength());
                all.Add(items[0].GetProperty("id").GetGuid());
                cursor = NextOf(answer);
                pages++;
            }
            while (cursor is not null && pages < 10);

            Assert.Equal(3, pages);
            Assert.Equal(3, all.Distinct().Count());
            var whole = (await CallAsync(scene, scene.AToken, "list_notebooks", new { limit = 100 })).GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToList();
            Assert.Equal(whole, all);   // the pages one by one are the whole list in the same order
            Assert.Equal("bad_cursor", ErrorOf(await CallAsync(scene, scene.AToken, "list_notebooks", new { after = "not-a-cursor" })));
        }

        [RequiresDatabaseFact]
        public async Task The_export_holds_to_its_size_and_goes_on_with_the_cursor_until_every_page_came_once()
        {
            await using var scene = await StartAsync();
            var sync = scene.Host.Services.GetRequiredService<SyncService>();
            var notebook = Guid.Parse("70000000-0000-0000-0000-0000000000f1");
            var rows = new List<SyncChange> { Row("notebook", notebook, null, """{"title":"Heft-Lang","type":"pages","template":"ruled","createdAt":"2026-11-15T08:00:00Z"}""") };
            var pages = Enumerable.Range(1, 5).Select(number => Guid.Parse($"70000000-0000-0000-0000-0000000001{number:00}")).ToList();
            for (var i = 0; i < pages.Count; i++)
            {
                rows.Add(Row("page", pages[i], notebook, JsonSerializer.Serialize(new { sort = "a" + i, recognizedText = new string((char)('a' + i), 9000) })));
            }

            await sync.PushAsync(new PushRequest(rows), new SyncOwner(scene.A, "ada", "test"), null, default);
            var seen = new List<Guid>();
            string? cursor = null;
            var calls = 0;
            do
            {
                var answer = await CallAsync(scene, scene.AToken, "export_notebook_text", cursor is null ? new { id = notebook } : new { id = notebook, after = cursor });
                var chunk = answer.GetProperty("pages").EnumerateArray().ToList();
                Assert.InRange(chunk.Sum(page => page.GetProperty("text").GetString()!.Length), 1, PageTexts.ExportChars);
                Assert.Equal(seen.Count + 1, chunk[0].GetProperty("number").GetInt32());
                seen.AddRange(chunk.Select(page => page.GetProperty("id").GetGuid()));
                cursor = NextOf(answer);
                calls++;
            }
            while (cursor is not null && calls < 10);

            Assert.Equal(pages, seen);
            Assert.Equal(3, calls);   // 2 + 2 + 1 pages of 9000 characters under a cap of 20000
        }

        [Fact]
        public void The_text_of_a_page_is_the_printed_text_then_the_text_boxes_top_down_then_the_handwriting_and_is_cut_at_its_limit()
        {
            var page = new PageInfo(Guid.NewGuid(), Guid.NewGuid(), "a", null, "drawing", null, 0, null, "  Gedruckt ", null, [], RecognizedText: "Handschrift");
            var objects = new[]
            {
                new ObjectInfo(Guid.NewGuid(), "text", 10, 300, 100, 20, 0, "unten", null, null, 16, 0),
                new ObjectInfo(Guid.NewGuid(), "image", 10, 0, 100, 20, 0, "kein Text", null, null, 16, 0),
                new ObjectInfo(Guid.NewGuid(), "text", 200, 10, 100, 20, 0, "oben rechts", null, null, 16, 0),
                new ObjectInfo(Guid.NewGuid(), "text", 10, 12, 100, 20, 0, "oben links", null, null, 16, 0),
                new ObjectInfo(Guid.NewGuid(), "text", 10, 100, 100, 20, 0, "  ", null, null, 16, 0),
            };
            var (text, cut) = PageTexts.Compose(page, objects);
            Assert.Equal("Gedruckt\n\noben links\n\noben rechts\n\nunten\n\nHandschrift", text);
            Assert.False(cut);

            var (long_, cutLong) = PageTexts.Compose(page with { RecognizedText = new string('x', PageTexts.MaxChars * 2) }, []);
            Assert.True(cutLong);
            Assert.Equal(PageTexts.MaxChars, long_.Length);
        }

        [Fact]
        public void An_export_answer_takes_the_first_page_always_and_the_others_only_within_the_size_and_the_page_limit()
        {
            Assert.True(PageTexts.Fits(0, 0, PageTexts.MaxChars, 20));                                  // the first always
            Assert.True(PageTexts.Fits(10_000, 1, 10_000, 20));                                         // exactly the cap
            Assert.False(PageTexts.Fits(10_000, 1, 10_001, 20));                                        // one over
            Assert.False(PageTexts.Fits(100, 3, 100, 3));                                               // the page limit
            Assert.True(PageTexts.Fits(100, 2, 100, 3));
        }
    }
}
