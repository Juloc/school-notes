using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using JuNotes.Backend.Data.Sync;

namespace JuNotes.Backend.Tests
{
    // The reading view of a notebook (the document view): the page it is opened at, the window of a long notebook, the outline, the address of a page, and what keeps its old view.
    // Whose is a row is held in LibraryPagesTests (two people, share and revoke, a locked notebook of somebody else), which asks these addresses too.
    public partial class LibraryPagesTests
    {
        private static async Task<string> LeadsToAsync(HttpClient client, string path)
        {
            var response = await client.GetAsync(Url(path));
            Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
            return response.Headers.Location!.OriginalString;
        }

        private static Guid Page(int n) => Guid.Parse($"63000000-0000-0000-0000-{n:D12}");

        private static readonly Guid LongBook = Guid.Parse("63000000-0000-0000-0000-0000000000f0");

        // the numbers of the page pictures the document view holds, in order
        private static List<int> Shown(string body) =>
            Regex.Matches(body, "class=\"dv-img\" id=\"nb-p[0-9]+\" src=\"/files/pages/63000000-0000-0000-0000-([0-9]{12})\"").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();

        private static async Task LongNotebookAsync(Scene scene, int pages)
        {
            var rows = new List<SyncChange> { Row("notebook", LongBook, null, """{"title":"Heft-Lang","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}""") };
            rows.AddRange(Enumerable.Range(1, pages).Select(n => Row("page", Page(n), LongBook, n switch
            {
                2 => $$"""{"sort":"{{n:D4}}","bookmarked":true,"bookmarkTitle":"Marke-Zwei"}""",
                3 => $$"""{"sort":"{{n:D4}}","heading":"Ueberschrift-Drei"}""",
                _ => $$"""{"sort":"{{n:D4}}"}""",
            })));
            await PushAsync(scene, scene.A, "ada", [.. rows]);
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_opens_at_the_page_changed_last_and_a_page_address_leads_to_it_there()
        {
            var scene = await StartAsync();
            try
            {
                await LongNotebookAsync(scene, 12);
                await PushAsync(scene, scene.A, "ada", Row("stroke", Guid.NewGuid(), Page(7), """{"tool":"pen","color":"#000000","width":2,"points":[{"x":1,"y":1},{"x":9,"y":9}]}"""));

                Assert.Equal($"/notebooks/{LongBook}?page=7#nb-p7", await LeadsToAsync(scene.AClient, $"/notebooks/{LongBook}"));
                Assert.Equal($"/notebooks/{LongBook}/full?page=7#nb-p7", await LeadsToAsync(scene.AClient, $"/notebooks/{LongBook}/full"));
                Assert.Equal($"/notebooks/{LongBook}?page=4#nb-p4", await LeadsToAsync(scene.AClient, $"/pages/{Page(4)}"));

                var body = await BodyAsync(scene.AClient, $"/notebooks/{LongBook}?page=4");
                Assert.Equal(Enumerable.Range(1, 12), Shown(body));
                Assert.Contains($"/notebooks/{LongBook}/full?page=4#nb-p4", body, StringComparison.Ordinal);
                Assert.Contains($"/files/notebooks/{LongBook}/export", body, StringComparison.Ordinal);
                Assert.Contains("Marke-Zwei", body, StringComparison.Ordinal);
                Assert.Contains("Ueberschrift-Drei", body, StringComparison.Ordinal);
                Assert.Contains($"/notebooks/{LongBook}?page=4#nb-p4", await BodyAsync(scene.AClient, $"/notebooks/{LongBook}/full?page=4"), StringComparison.Ordinal);

                // a page that is not there is the nearest one that is
                Assert.Contains("/full?page=12#nb-p12", await BodyAsync(scene.AClient, $"/notebooks/{LongBook}?page=999"), StringComparison.Ordinal);
                Assert.Contains("/full?page=1#nb-p1", await BodyAsync(scene.AClient, $"/notebooks/{LongBook}?page=0"), StringComparison.Ordinal);
                // and the picture holds its own white paper
                Assert.Contains("fill=\"#ffffff\"", await BodyAsync(scene.AClient, $"/files/pages/{Page(1)}"), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task A_notebook_of_more_pages_than_the_document_view_holds_shows_the_sixty_around_the_current_page()
        {
            var scene = await StartAsync();
            try
            {
                await LongNotebookAsync(scene, 150);

                var first = await BodyAsync(scene.AClient, $"/notebooks/{LongBook}?page=1");
                Assert.Equal(Enumerable.Range(1, 60), Shown(first));
                Assert.Contains($"/notebooks/{LongBook}?page=91#nb-p31", first, StringComparison.Ordinal);

                var middle = await BodyAsync(scene.AClient, $"/notebooks/{LongBook}?page=91");
                Assert.Equal(Enumerable.Range(61, 60), Shown(middle));
                Assert.Contains($"/notebooks/{LongBook}/full?page=91#nb-p31", middle, StringComparison.Ordinal);
                // a bookmark outside the window leads to the window around it
                Assert.Contains($"/notebooks/{LongBook}?page=2#nb-p2", middle, StringComparison.Ordinal);

                var last = await BodyAsync(scene.AClient, $"/notebooks/{LongBook}/full?page=150");
                Assert.Equal(Enumerable.Range(91, 60), Shown(last));
                Assert.Equal($"/notebooks/{LongBook}?page=100#nb-p31", await LeadsToAsync(scene.AClient, $"/pages/{Page(100)}"));
            }
            finally
            {
                await EndAsync(scene);
            }
        }

        [RequiresDatabaseFact]
        public async Task A_whiteboard_keeps_its_tiles_and_its_page_address_and_an_empty_notebook_has_no_full_screen()
        {
            var scene = await StartAsync();
            try
            {
                var board = Guid.Parse("63000000-0000-0000-0000-0000000000e1");
                var boardPage = Guid.Parse("63000000-0000-0000-0000-0000000000e2");
                var empty = Guid.Parse("63000000-0000-0000-0000-0000000000e3");
                await PushAsync(scene, scene.A, "ada", Row("notebook", board, null, """{"title":"Tafel","type":"whiteboard","template":"blank","createdAt":"2026-11-12T08:00:00Z"}"""),
                    Row("page", boardPage, board, """{"sort":"a"}"""), Row("notebook", empty, null, """{"title":"Leer","type":"pages","template":"ruled","createdAt":"2026-11-12T08:00:00Z"}"""));

                var tiles = await BodyAsync(scene.AClient, $"/notebooks/{board}");
                Assert.Contains($"/pages/{boardPage}", tiles, StringComparison.Ordinal);
                Assert.DoesNotContain("dv-img", tiles, StringComparison.Ordinal);
                Assert.Contains($"/files/pages/{boardPage}", await BodyAsync(scene.AClient, $"/pages/{boardPage}"), StringComparison.Ordinal);
                Assert.Equal($"/notebooks/{board}", await LeadsToAsync(scene.AClient, $"/notebooks/{board}/full"));
                Assert.Equal($"/notebooks/{empty}", await LeadsToAsync(scene.AClient, $"/notebooks/{empty}/full"));
                Assert.DoesNotContain("dv-img", await BodyAsync(scene.AClient, $"/notebooks/{empty}"), StringComparison.Ordinal);
            }
            finally
            {
                await EndAsync(scene);
            }
        }
    }
}
