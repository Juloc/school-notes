using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Service;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The search in the handwriting that the iPad read (PLAN-1.0 G1): only the person's own pages and those of notebooks shared with her, never somebody else's.
    public sealed class HandwritingSearchTests
    {
        private static readonly Guid Notebook = Guid.Parse("70000000-0000-0000-0000-000000000001");
        private static readonly Guid Page = Guid.Parse("70000000-0000-0000-0000-000000000002");
        private static readonly Guid Locked = Guid.Parse("70000000-0000-0000-0000-000000000003");
        private static readonly Guid LockedPage = Guid.Parse("70000000-0000-0000-0000-000000000004");
        private static readonly Guid Trashed = Guid.Parse("70000000-0000-0000-0000-000000000005");
        private static readonly Guid TrashedPage = Guid.Parse("70000000-0000-0000-0000-000000000006");
        private static readonly Guid CleoBook = Guid.Parse("70000000-0000-0000-0000-000000000007");
        private static readonly Guid CleoPage = Guid.Parse("70000000-0000-0000-0000-000000000008");

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }

        private static async Task<List<JsonElement>> SearchAsync(HttpClient client, string term) =>
            [.. (await ReadAsync(await client.GetAsync(new Uri("/api/web/v1/search?q=" + Uri.EscapeDataString(term), UriKind.Relative)))).GetProperty("pages").EnumerateArray()];

        private sealed class Scene(AdminHost host, TestDatabase database, FakeCodex fake) : IAsyncDisposable
        {
            public AdminHost Host { get; } = host;

            public Guid Ada { get; set; }

            public Guid Bea { get; set; }

            public HttpClient AdaClient { get; set; } = null!;

            public HttpClient BeaClient { get; set; } = null!;

            public HttpClient CleoClient { get; set; } = null!;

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
            (scene.Ada, scene.AdaClient) = await host.SignedInPersonAsync();
            (scene.Bea, scene.BeaClient) = await host.SignedInPersonAsync("member");
            Guid cleo;
            (cleo, scene.CleoClient) = await host.SignedInPersonAsync("member");
            var sync = host.Services.GetRequiredService<SyncService>();
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", Notebook, null, """{"title":"Brüche","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z"}"""),
                Row("page", Page, Notebook, """{"sort":"a","recognizedText":"Ein Bruch hat einen Zähler und einen Nenner. Wir erweitern 100% und 3_4 und kürzen."}"""),
                Row("notebook", Locked, null, """{"title":"Gesperrt","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z","locked":true}"""),
                Row("page", LockedPage, Locked, """{"sort":"a","recognizedText":"Zähler im gesperrten Heft"}"""),
                Row("notebook", Trashed, null, """{"title":"Alt","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z","trashedAt":"2026-11-20T08:00:00Z"}"""),
                Row("page", TrashedPage, Trashed, """{"sort":"a","recognizedText":"Zähler im Papierkorb"}"""),
            ]), new SyncOwner(scene.Ada, "ada", "test"), null, default);
            await sync.PushAsync(new PushRequest(
            [
                Row("notebook", CleoBook, null, """{"title":"Cleo","type":"pages","template":"grid","createdAt":"2026-11-10T08:00:00Z"}"""),
                Row("page", CleoPage, CleoBook, """{"sort":"a","recognizedText":"Zähler von Cleo, geheim"}"""),
            ]), new SyncOwner(cleo, "cleo", "test"), null, default);
            return scene;
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task The_search_finds_the_handwriting_of_the_person_with_the_words_around_it_and_nobody_elses()
        {
            await using var scene = await StartAsync();

            var hits = await SearchAsync(scene.AdaClient, "zähler");
            var hit = Assert.Single(hits);                                             // not the locked one, not the one in the trash, not Cleo's
            Assert.Equal(Page.ToString(), hit.GetProperty("pageId").GetString());
            Assert.Equal("Brüche", hit.GetProperty("notebookTitle").GetString());
            Assert.Equal("Zähler", hit.GetProperty("match").GetString());               // as it stands in the text, not as it was typed
            Assert.EndsWith("einen ", hit.GetProperty("before").GetString(), StringComparison.Ordinal);
            Assert.StartsWith(" und einen Nenner", hit.GetProperty("after").GetString(), StringComparison.Ordinal);
            Assert.False(hit.TryGetProperty("shared", out var shared) && shared.GetBoolean());

            // Cleo sees her own and none of Ada's; Bea has no handwriting at all
            Assert.Equal(CleoPage.ToString(), Assert.Single(await SearchAsync(scene.CleoClient, "Zähler")).GetProperty("pageId").GetString());
            Assert.Empty(await SearchAsync(scene.BeaClient, "Zähler"));
            Assert.Empty(await SearchAsync(scene.AdaClient, "geheim"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task A_term_is_plain_text_and_not_a_pattern()
        {
            await using var scene = await StartAsync();
            Assert.Single(await SearchAsync(scene.AdaClient, "100%"));
            Assert.Single(await SearchAsync(scene.AdaClient, "3_4"));
            Assert.Empty(await SearchAsync(scene.AdaClient, "%%"));                      // as a pattern this would match everything
            Assert.Empty(await SearchAsync(scene.AdaClient, "z_hler"));                  // and "_" would stand for any one letter
            Assert.Empty(await SearchAsync(scene.AdaClient, "100\\"));
            Assert.Empty(await SearchAsync(scene.AdaClient, new string('a', 101)));
            Assert.Empty(await SearchAsync(scene.AdaClient, "   "));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task A_notebook_shared_for_reading_is_searched_for_the_recipient_until_the_share_is_taken_back()
        {
            await using var scene = await StartAsync();
            Assert.Empty(await SearchAsync(scene.BeaClient, "Nenner"));

            var share = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/web/v1/notebooks/{Notebook}/shares", UriKind.Relative)) { Content = new StringContent($$"""{"recipientId":"{{scene.Bea}}"}""", Encoding.UTF8, "application/json") };
            share.Headers.Add("X-Base", "1");
            share.Headers.Add("Origin", "http://localhost");
            var made = await scene.AdaClient.SendAsync(share);
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
            var shareId = (await ReadAsync(made)).GetProperty("id").GetString();

            var hit = Assert.Single(await SearchAsync(scene.BeaClient, "Nenner"));
            Assert.True(hit.GetProperty("shared").GetBoolean());
            Assert.Equal(Page.ToString(), hit.GetProperty("pageId").GetString());
            // the notebooks Ada did not share stay hers, and Cleo (no share) finds nothing of it
            Assert.Empty(await SearchAsync(scene.CleoClient, "Nenner"));
            Assert.Single(await SearchAsync(scene.BeaClient, "Nenner"));

            var revoke = new HttpRequestMessage(HttpMethod.Delete, new Uri($"/api/web/v1/shares/{shareId}", UriKind.Relative));
            revoke.Headers.Add("X-Base", "1");
            revoke.Headers.Add("Origin", "http://localhost");
            Assert.Equal(HttpStatusCode.NoContent, (await scene.AdaClient.SendAsync(revoke)).StatusCode);
            Assert.Empty(await SearchAsync(scene.BeaClient, "Nenner"));
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task The_handwriting_of_a_blocked_owner_is_not_found_through_a_share_and_is_found_again_when_she_is_unblocked()
        {
            await using var scene = await StartAsync();
            var share = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/web/v1/notebooks/{Notebook}/shares", UriKind.Relative)) { Content = new StringContent($$"""{"recipientId":"{{scene.Bea}}"}""", Encoding.UTF8, "application/json") };
            share.Headers.Add("X-Base", "1");
            share.Headers.Add("Origin", "http://localhost");
            Assert.Equal(HttpStatusCode.OK, (await scene.AdaClient.SendAsync(share)).StatusCode);
            Assert.Single(await SearchAsync(scene.BeaClient, "Nenner"));

            var users = scene.Host.Services.GetRequiredService<UserStore>();
            await users.SetStateAsync(scene.Ada, PersonState.Blocked);
            Assert.Empty(await SearchAsync(scene.BeaClient, "Nenner"));

            await users.SetStateAsync(scene.Ada, PersonState.Active);
            Assert.Single(await SearchAsync(scene.BeaClient, "Nenner"));
        }
    }
}
