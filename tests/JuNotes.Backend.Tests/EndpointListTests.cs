using Base.Service;
using Base.Ui;
using Base.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using JuNotes.Frontend.Api;

namespace JuNotes.Backend.Tests
{
    // Security first (BASE-MOVE.md, slice 2): in 1.x a mapped endpoint that is not a page or a service of the base is NOT guarded (no session check, no origin check, no form token).
    // So the host may map only: the pages and parts of the base (and of the app, which go through the same pipeline), the services that carry [ServiceEndpoint], the raw doors
    // of the base (RawDoors), the live streams, the files of the kit, the door of the app (/api/v1, which protects itself, SEC-07), and what is named in AllowedOutsideTheBase below, each
    // with its reason. Anything else makes this test red. The model is HubPageTests.The_endpoints_that_are_not_pages_are_exactly_the_list_of_raw_doors of the base.
    public sealed class EndpointListTests
    {
        // What this app maps by itself beside the base. A new entry needs a reason a reviewer can weigh; a guarded one belongs in a service of the base's kind instead.
        internal static readonly IReadOnlyDictionary<string, string> AllowedOutsideTheBase = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GET /Notes"] = "address of the 1.x web app: a plain redirect to /, no data, no session",
            ["GET /Admin"] = "address of the 1.x web app: a plain redirect to /admin, no data, no session",
            ["GET /Admin/Profiles"] = "address of the 1.x web app: a plain redirect to /admin, no data, no session",
            ["GET /Admin/Backups"] = "address of the 1.x web app: a plain redirect to /admin, no data, no session",
            ["GET /Notes/{id:guid}"] = "address of a notebook in the 1.x web app: a plain redirect to /, reads nothing",
            ["GET /health/live"] = "liveness of the container (Dockerfile, Compose): answers 200 and nothing else",
            ["GET /health/ready"] = "readiness of the container: answers 200 or 503 from the database check, no data",
            // STOPGAP for base file answer (C-14, BASE-MOVE.md): five GETs mapped by FileAnswer.MapFile. The base has no non-JSON answer behind the session, and a path outside every door is not guarded in 1.x,
            // so FileAnswer reads the session with the base's own RequestScope and asks scope.Allows("notes.read") before any reader runs; the reader checks the owner (another person's file is a 404).
            ["GET /files/assets/{id:guid}"] = "file answer (stopgap): a file of a page, own or shared to the person; session and notes.read in FileAnswer, owner check in the reader, 404 for another person's",
            ["GET /files/pages/{id:guid}"] = "file answer (stopgap): the picture of a page as an SVG that loads nothing; session and notes.read in FileAnswer, own page or shared notebook only",
            ["GET /files/notebooks/{id:guid}/cover"] = "file answer (stopgap): the cover of a notebook (her picture or the SVG of CoverArt), own or shared; session and notes.read in FileAnswer, owner check in the reader",
            ["GET /files/notebooks/{id:guid}/face"] = "file answer (stopgap): the face of a notebook for the library (her picture, or the cover drawn by CoverArt as an SVG that loads nothing); session and notes.read in FileAnswer, own or shared notebook only",
            ["GET /files/notebooks/{id:guid}/export"] = "file answer (stopgap): the ZIP of one own notebook; session and notes.read in FileAnswer, one export per person at a time, 2 GB cap",
            ["GET /files/export"] = "file answer (stopgap): the ZIP of the person's own notebooks; session and notes.read in FileAnswer, one export per person at a time, 2 GB cap",
        };

        private static readonly string[] PairingPages =
        [
            "GET /app-login", "POST /app-login", "GET /devices", "POST /devices", "GET /devices/{id:guid}/remove", "POST /devices/{id:guid}/remove", "GET /devices/remove-all", "POST /devices/remove-all",
        ];

        // The files of the kit the base maps itself (Pwa.MapPwa, Assets.Map, MapAccent): plain files, nothing private.
        private static readonly string[] KitFiles =
        [
            "GET /a/{id}/{**path}", "GET /accent/{file}", "GET /manifest.webmanifest", "GET /icon.svg", "GET /icon-maskable.svg", "GET /icon-192.png", "GET /icon-512.png",
            "GET /icon-maskable-512.png", "GET /icon-badge-96.png", "GET /apple-touch-icon.png", "GET /sw.js", "GET /offline.html", "GET /favicon.ico", "GET /favicon.svg", "GET /favicon-32.png", "GET /base/app-icons/{name}.svg",
        ];

        // The made-up pictures of the base's own catalogue (CatalogueSamplePages, mapped by Pwa.MapPwa): drawn in code, nothing real, no data and no input, anonymous like the icons. A new sample is no news here,
        // so the shape is accepted instead of the names; it is narrow on purpose: only GET, only this folder, only a fixed .svg name. Anything else under /base/catalog is still found.
        internal static bool IsCatalogueSample(string key)
        {
            const string Folder = "GET /base/catalog/sample/";
            return key.StartsWith(Folder, StringComparison.Ordinal) && key.EndsWith(".svg", StringComparison.Ordinal) && key.IndexOfAny(['/', '{', '*'], Folder.Length) < 0;
        }

        // The door of the app is its declared prefix, as a whole path segment (so /api/v10 is no part of it); it protects itself (SEC-07) and the contract tests hold it.
        internal static bool InTheDoor(string key)
        {
            var path = key[(key.IndexOf(' ') + 1)..];
            return path.Equals(V1Door.Prefix, StringComparison.Ordinal) || path.StartsWith(V1Door.Prefix + "/", StringComparison.Ordinal);
        }

        // The check itself (pure): what is mapped, minus what is accounted for. Everything left over is an endpoint nobody vouched for.
        internal static IReadOnlyList<string> Unaccounted(IEnumerable<string> mapped, IEnumerable<string> accountedFor, Func<string, bool> isDoorOfTheApp)
        {
            var known = new HashSet<string>(accountedFor, StringComparer.Ordinal);
            return [.. mapped.Distinct(StringComparer.Ordinal).Where(key => !known.Contains(key) && !isDoorOfTheApp(key) && !IsCatalogueSample(key)).Order(StringComparer.Ordinal)];
        }

        [Fact]
        public void An_endpoint_that_is_neither_listed_nor_a_door_is_found()
        {
            var accounted = new[] { "GET /people", "POST /people/{id:guid}/delete" };

            Assert.Empty(Unaccounted(["GET /people", "POST /people/{id:guid}/delete", "GET /api/v1/sync/pull", "GET /api/v1/status"], accounted, InTheDoor));
            // A new web endpoint, a verb the list does not know, and a path that only looks like the door: all three are found.
            Assert.Equal(["DELETE /people/{id:guid}/delete", "GET /api/people/{id}", "GET /api/v10/x"], Unaccounted(["GET /people", "DELETE /people/{id:guid}/delete", "GET /api/people/{id}", "GET /api/v10/x"], accounted, InTheDoor));
        }

        [Fact]
        public void Only_a_fixed_svg_of_the_catalogues_sample_folder_is_accepted_by_its_shape()
        {
            Assert.Empty(Unaccounted(["GET /base/catalog/sample/doc-1.svg", "GET /base/catalog/sample/a-later-one.svg"], [], InTheDoor));
            string[] found = ["GET /base/catalog/export", "GET /base/catalog/sample/notes.json", "GET /base/catalog/sample/sub/x.svg", "GET /base/catalog/sample/{name}.svg", "POST /base/catalog/sample/doc-1.svg"];
            Assert.Equal(found, Unaccounted(found, [], InTheDoor));
        }

        [Fact]
        public void Every_entry_of_the_allow_list_has_a_reason_and_is_not_a_guess_at_a_wide_pattern()
        {
            Assert.All(AllowedOutsideTheBase, entry =>
            {
                Assert.True(entry.Value.Length >= 20, $"{entry.Key} needs a reason");
                Assert.DoesNotContain("{**", entry.Key, StringComparison.Ordinal);   // no catch-all: it would hide a whole tree of endpoints
            });
        }

        // The start loads the texts of the kit, the base and the app together and stops when a key is twice or a language lacks one (I18N-01). This runs without a database, so a clash is found before the host starts.
        [Fact]
        public void The_texts_of_the_kit_the_base_and_the_app_load_together_without_a_clash()
        {
            var sets = Texts.Load(typeof(Page).Assembly, typeof(BaseApp).Assembly, typeof(JuNotes.Frontend.Perm).Assembly);

            Assert.True(sets.ContainsKey("de") && sets.ContainsKey("en"));
        }

        [RequiresDatabaseFact]
        public async Task Every_mapped_endpoint_is_a_page_or_service_of_the_base_the_v1_door_or_named_in_the_allow_list_with_a_reason()
        {
            var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);
            try
            {
                var services = host.Services;
                var options = services.GetRequiredService<BaseAppOptions>();
                var mapped = services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                    .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"]).Select(method => method + " " + endpoint.RoutePattern.RawText))
                    .ToList();
                Assert.NotEmpty(mapped);

                var accounted = new List<string>();
                // The pages and parts, found as the base maps them (PageHost.MapPages): a page answers GET, and POST only when it overrides Post; a part answers GET.
                foreach (var assembly in new[] { typeof(BaseApp).Assembly, options.Assembly }.Distinct())
                {
                    foreach (var type in assembly.GetTypes().Where(type => !type.IsAbstract))
                    {
                        if (type.IsAssignableTo(typeof(Page)) && type.GetCustomAttributes(typeof(PageAttribute), false).FirstOrDefault() is PageAttribute page)
                        {
                            if (!page.PostOnly)
                            {
                                accounted.Add("GET " + page.Route);
                            }

                            if (type.GetMethod(nameof(Page.Post))!.DeclaringType != typeof(Page))
                            {
                                accounted.Add("POST " + page.Route);
                            }
                        }
                        else if (type.IsAssignableTo(typeof(Part)) && type.GetCustomAttributes(typeof(PartAttribute), false).FirstOrDefault() is PartAttribute part)
                        {
                            accounted.Add("GET " + part.Route);
                        }
                    }
                }

                accounted.AddRange(KitFiles);
                accounted.AddRange(RawDoors.Of(options).Select(door => door.Method + " " + door.Path));
                accounted.AddRange(ServiceEndpoints.Declared(services, options.Doors).Select(declared => declared.Method + " " + declared.Path));
                accounted.AddRange(services.GetRequiredService<LiveStreams>().Mapped.Select(stream => stream.Method + " " + stream.Path));
                accounted.AddRange(AllowedOutsideTheBase.Keys);

                Assert.Equal([V1Door.Prefix], options.Doors.Select(door => door.Prefix));

                // The pages that connect an iPad (the app's sign-in window and the devices) are found as pages of the base, with their posts (a page that overrides Post).
                Assert.All(PairingPages,
                    key => { Assert.Contains(key, accounted); Assert.Contains(key, mapped); });

                var stray = Unaccounted(mapped, accounted, InTheDoor);
                Assert.True(stray.Count == 0, "Mapped, but not a page or service of the base, not the /api/v1 door and not in the allow list: " + string.Join("; ", stray));

                // An allow-list entry that is not mapped any more is removed, so the list never grows stale (and never hides a later endpoint of the same name).
                var missing = AllowedOutsideTheBase.Keys.Where(key => !mapped.Contains(key, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();
                Assert.True(missing.Count == 0, "In the allow list but not mapped: " + string.Join("; ", missing));
            }
            finally
            {
                await database.DisposeAsync();
            }
        }
    }
}
