using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JuNotes.Frontend;
using JuNotes.Frontend.Admin;
using JuNotes.Frontend.Devices;
using Base.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The pages that connect an iPad (slice 6, BASE-MOVE.md): /app-login (the app's sign-in window) and /devices. The guard is the base's (session, notes.read, origin, form token, the button as the
    // confirmation); these tests hold what is ours: whose device it is (two people), a code that works once and only with the app's secret, nothing for a signed-out person, and the one
    // address the hand-back may go to. They need the isolated test database (JUNOTES_TEST_DB).
    public sealed partial class PairingPagesTests
    {
        private const string Origin = "http://localhost";

        [GeneratedRegex("name=\"_token\" value=\"([^\"]+)\"")]
        private static partial Regex TokenField();

        [GeneratedRegex("href=\"(junotes://paired\\?code=([A-Z2-7]{10})&amp;state=([A-Za-z0-9_-]+))\"")]
        private static partial Regex HandBackLink();

        private sealed class Scene : IAsyncDisposable
        {
            private readonly FakeCodex _fake;

            private Scene(AdminHost host, TestDatabase database, FakeCodex fake, (Guid Id, HttpClient Client) a, (Guid Id, HttpClient Client) b)
            {
                Host = host;
                Database = database;
                _fake = fake;
                A = a.Id;
                AClient = a.Client;
                B = b.Id;
                BClient = b.Client;
            }

            public AdminHost Host { get; }

            public TestDatabase Database { get; }

            public Guid A { get; }

            public HttpClient AClient { get; }

            public Guid B { get; }

            public HttpClient BClient { get; }

            public static async Task<Scene> StartAsync()
            {
                var database = await TestDatabase.CreateAsync();
                var fake = new FakeCodex("exit 0");
                var host = new AdminHost(database, fake.Executable);
                return new Scene(host, database, fake, await host.SignedInPersonAsync("member"), await host.SignedInPersonAsync("member"));
            }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                _fake.Dispose();
                await Database.DisposeAsync();
            }

            // The form token of the person's session, read from a page of theirs as a browser would.
            public static async Task<string> TokenAsync(HttpClient client)
            {
                var page = await client.GetStringAsync("/devices");
                return TokenField().Match(page).Groups[1].Value;
            }

            // A post of a form of the app's own page: the origin, the session's token and what the form carries.
            public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? token = null, params (string Name, string Value)[] fields)
            {
                var data = new List<KeyValuePair<string, string>>(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
                data.Add(new("_token", token ?? await TokenAsync(client)));
                var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(data) };
                request.Headers.Add("Origin", Origin);
                return await client.SendAsync(request);
            }

            public static string NewVerifier() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).Replace('+', 'A').Replace('/', 'B').TrimEnd('=');

            public static string NewState() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

            // What the app does with a code: POST /api/v1/pair without any token.
            public async Task<HttpResponseMessage> RedeemAsync(string code, string? verifier, string name = "iPad")
            {
                var json = verifier is null ? $$"""{"code":"{{code}}","deviceName":"{{name}}"}""" : $$"""{"code":"{{code}}","deviceName":"{{name}}","verifier":"{{verifier}}"}""";
                return await Host.Browser().SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/v1/pair") { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }

            // A device of the person, made the way the app gets one: a code, redeemed at the door of the app. Returns the id of the device.
            public async Task<Guid> PairAsync(Guid person, string name)
            {
                var (code, _) = await Host.Services.GetRequiredService<DeviceStore>().NewCodeAsync(person, CancellationToken.None);
                Assert.Equal(HttpStatusCode.OK, (await RedeemAsync(code, null, name)).StatusCode);
                await using var find = Database.Data.CreateCommand("select id from device_tokens where person_id = $1 and name = $2 and revoked_at is null");
                find.Parameters.Add(new Npgsql.NpgsqlParameter { Value = person });
                find.Parameters.Add(new Npgsql.NpgsqlParameter { Value = name });
                return (Guid)(await find.ExecuteScalarAsync())!;
            }

            public async Task<bool> IsLiveAsync(Guid device)
            {
                await using var find = Database.Data.CreateCommand("select revoked_at is null from device_tokens where id = $1");
                find.Parameters.Add(new Npgsql.NpgsqlParameter { Value = device });
                return (bool)(await find.ExecuteScalarAsync())!;
            }

            public async Task<long> CodesAsync() => await Database.CountAsync("pairing_codes");
        }

        private static string AppLoginPath(string state, string challenge) => $"/app-login?state={state}&challenge={challenge}";

        // ---------- /devices: whose is a device ----------

        [RequiresDatabaseFact]
        public async Task A_person_sees_only_their_own_devices_and_cannot_remove_those_of_another()
        {
            await using var scene = await Scene.StartAsync();
            var deviceA = await scene.PairAsync(scene.A, "iPad of A");
            var deviceB = await scene.PairAsync(scene.B, "iPad of B");

            var pageA = await scene.AClient.GetStringAsync("/devices");
            Assert.Contains("iPad of A", pageA, StringComparison.Ordinal);
            Assert.DoesNotContain("iPad of B", pageA, StringComparison.Ordinal);
            Assert.DoesNotContain(deviceB.ToString(), pageA, StringComparison.OrdinalIgnoreCase);
            var pageB = await scene.BClient.GetStringAsync("/devices");
            Assert.Contains("iPad of B", pageB, StringComparison.Ordinal);
            Assert.DoesNotContain("iPad of A", pageB, StringComparison.Ordinal);

            // The question and the post for B's device, asked by A: a 404 both times, as for an id that does not exist, and B's device still works.
            Assert.Equal(HttpStatusCode.NotFound, (await scene.AClient.GetAsync($"/devices/{deviceB}/remove")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Scene.PostAsync(scene.AClient, $"/devices/{deviceB}/remove")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Scene.PostAsync(scene.AClient, $"/devices/{Guid.NewGuid()}/remove")).StatusCode);
            Assert.True(await scene.IsLiveAsync(deviceB));

            // Remove all by A ends A's devices only.
            Assert.Equal(HttpStatusCode.SeeOther, (await Scene.PostAsync(scene.AClient, "/devices/remove-all")).StatusCode);
            Assert.False(await scene.IsLiveAsync(deviceA));
            Assert.True(await scene.IsLiveAsync(deviceB));
        }

        [RequiresDatabaseFact]
        public async Task Removing_an_own_device_is_one_press_of_the_button_and_ends_its_key()
        {
            await using var scene = await Scene.StartAsync();
            var device = await scene.PairAsync(scene.A, "iPad of A");
            var other = await scene.PairAsync(scene.A, "iPhone of A");

            Assert.Equal(HttpStatusCode.OK, (await scene.AClient.GetAsync($"/devices/{device}/remove")).StatusCode);
            var removed = await Scene.PostAsync(scene.AClient, $"/devices/{device}/remove");

            Assert.Equal(HttpStatusCode.SeeOther, removed.StatusCode);
            Assert.False(await scene.IsLiveAsync(device));
            Assert.True(await scene.IsLiveAsync(other));
        }

        [RequiresDatabaseFact]
        public async Task A_remove_without_the_token_or_from_another_origin_changes_nothing()
        {
            await using var scene = await Scene.StartAsync();
            var device = await scene.PairAsync(scene.A, "iPad of A");
            var token = await Scene.TokenAsync(scene.AClient);

            var noToken = new HttpRequestMessage(HttpMethod.Post, $"/devices/{device}/remove") { Content = new FormUrlEncodedContent([]) };
            noToken.Headers.Add("Origin", Origin);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.AClient.SendAsync(noToken)).StatusCode);
            var foreign = new HttpRequestMessage(HttpMethod.Post, $"/devices/{device}/remove") { Content = new FormUrlEncodedContent([new("_token", token)]) };
            foreign.Headers.Add("Origin", "http://evil.example");
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.AClient.SendAsync(foreign)).StatusCode);

            Assert.True(await scene.IsLiveAsync(device));
        }

        // ---------- /devices: the code to type ----------

        [RequiresDatabaseFact]
        public async Task The_code_to_type_is_made_by_the_button_shown_once_with_the_address_and_works_once()
        {
            await using var scene = await Scene.StartAsync();
            var token = await Scene.TokenAsync(scene.AClient);

            // Without the button's purpose the base answers the same page with "Really?" (200, base decision 762) and makes nothing (no second way in): no code stands in the answer.
            var plain = await Scene.PostAsync(scene.AClient, "/devices", token);
            Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
            Assert.False(Regex.IsMatch(await plain.Content.ReadAsStringAsync(), "[A-Z2-7]{5}-[A-Z2-7]{5}"), "no code in the question");
            Assert.Equal(0, await scene.CodesAsync());

            var made = await Scene.PostAsync(scene.AClient, "/devices", token, ("_confirms", MakePairingCode.Purpose));
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
            Assert.Contains("no-store", made.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
            var body = await made.Content.ReadAsStringAsync();
            var code = Regex.Match(body, "([A-Z2-7]{5})-([A-Z2-7]{5})");
            Assert.True(code.Success, "the code is shown");
            Assert.Contains("http://localhost", body.Replace("<wbr>", ""), StringComparison.Ordinal);   // the base lets a long address break (<wbr>)
            Assert.Equal(1, await scene.CodesAsync());

            // It is not shown again: a visit shows no code.
            Assert.DoesNotContain(code.Groups[1].Value, await scene.AClient.GetStringAsync("/devices"), StringComparison.Ordinal);

            var plainCode = code.Groups[1].Value + code.Groups[2].Value;
            Assert.Equal(HttpStatusCode.OK, (await scene.RedeemAsync(plainCode, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.RedeemAsync(plainCode, null)).StatusCode);
        }

        // ---------- /app-login ----------

        [RequiresDatabaseFact]
        public async Task The_app_login_code_redeems_once_with_the_right_verifier_and_never_with_a_wrong_one()
        {
            await using var scene = await Scene.StartAsync();
            var verifier = Scene.NewVerifier();
            var state = Scene.NewState();
            var path = AppLoginPath(state, DeviceStore.Challenge(verifier));

            var asked = await scene.AClient.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            var form = await asked.Content.ReadAsStringAsync();
            Assert.Contains("value=\"pairing.app\"", form, StringComparison.Ordinal);
            Assert.DoesNotContain("junotes://", form, StringComparison.Ordinal);
            Assert.Equal(0, await scene.CodesAsync());

            var pressed = await Scene.PostAsync(scene.AClient, path, null, ("_confirms", MakeAppPairingCode.Purpose));
            Assert.Equal(HttpStatusCode.OK, pressed.StatusCode);
            Assert.Contains("no-store", pressed.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
            var body = await pressed.Content.ReadAsStringAsync();
            var link = HandBackLink().Match(body);
            Assert.True(link.Success, "the page has the link to the app");
            var code = link.Groups[2].Value;
            Assert.Equal(state, link.Groups[3].Value);

            // The page moves on by itself to exactly that address and no other.
            var refresh = Assert.Single(pressed.Headers.GetValues("Refresh"));
            Assert.Equal($"0; url=junotes://paired?code={code}&state={state}", refresh);
            Assert.Equal($"junotes://paired?code={code}&amp;state={state}", link.Groups[1].Value);

            // A wrong verifier (and none) is refused and does not spend the code; the right one works once.
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.RedeemAsync(code, Scene.NewVerifier())).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.RedeemAsync(code, null)).StatusCode);
            var good = await scene.RedeemAsync(code, verifier, "iPad of A");
            Assert.Equal(HttpStatusCode.OK, good.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.RedeemAsync(code, verifier)).StatusCode);

            // The key belongs to A, not to B.
            Assert.Contains("iPad of A", await scene.AClient.GetStringAsync("/devices"), StringComparison.Ordinal);
            Assert.DoesNotContain("iPad of A", await scene.BClient.GetStringAsync("/devices"), StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task A_visit_to_the_app_login_makes_no_code_and_a_post_without_the_button_or_token_makes_none_either()
        {
            await using var scene = await Scene.StartAsync();
            var path = AppLoginPath(Scene.NewState(), DeviceStore.Challenge(Scene.NewVerifier()));

            Assert.Equal(HttpStatusCode.OK, (await scene.AClient.GetAsync(path)).StatusCode);
            // No purpose in the post: the base asks "Really?" on the same page (200) and hands nothing back.
            var withoutButton = await Scene.PostAsync(scene.AClient, path);
            Assert.Equal(HttpStatusCode.OK, withoutButton.StatusCode);
            Assert.False(withoutButton.Headers.Contains("Refresh"));
            Assert.DoesNotContain("junotes://", await withoutButton.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            // No token, and a foreign origin, with the purpose named.
            var noToken = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent([new("_confirms", MakeAppPairingCode.Purpose)]) };
            noToken.Headers.Add("Origin", Origin);
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.AClient.SendAsync(noToken)).StatusCode);
            var foreign = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent([new("_confirms", MakeAppPairingCode.Purpose), new("_token", await Scene.TokenAsync(scene.AClient))]) };
            foreign.Headers.Add("Origin", "http://evil.example");
            Assert.Equal(HttpStatusCode.Forbidden, (await scene.AClient.SendAsync(foreign)).StatusCode);

            Assert.Equal(0, await scene.CodesAsync());
        }

        [RequiresDatabaseFact]
        public async Task A_signed_out_visit_goes_to_the_sign_in_and_a_signed_out_post_makes_no_code()
        {
            await using var scene = await Scene.StartAsync();
            var path = AppLoginPath(Scene.NewState(), DeviceStore.Challenge(Scene.NewVerifier()));
            using var stranger = scene.Host.Browser();

            // A visit that may arrive from another site is bounced once (the page is marked BounceCrossSite; the cookie is SameSite=Strict): a page that moves on, no form, no code.
            var bounced = await stranger.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, bounced.StatusCode);
            Assert.DoesNotContain("pairing.app", await bounced.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            // And then, with no session, the sign-in, which comes back to this very page (the mark of the bounce is dropped).
            var visit = await stranger.GetAsync(path + "&_bounced=1");
            Assert.Equal(HttpStatusCode.SeeOther, visit.StatusCode);
            var next = visit.Headers.Location!.OriginalString;
            Assert.StartsWith("/sign-in?next=", next, StringComparison.Ordinal);
            Assert.Equal(path, Uri.UnescapeDataString(next["/sign-in?next=".Length..]));

            var post = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent([new("_confirms", MakeAppPairingCode.Purpose), new("_token", await Scene.TokenAsync(scene.AClient))]) };
            post.Headers.Add("Origin", Origin);
            var answer = await stranger.SendAsync(post);
            Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
            Assert.False(answer.Headers.Contains("Refresh"));
            Assert.Equal(0, await scene.CodesAsync());
        }

        [RequiresDatabaseFact]
        public async Task Bad_parameters_give_a_refusal_page_and_never_a_form_or_a_code()
        {
            await using var scene = await Scene.StartAsync();
            var challenge = DeviceStore.Challenge(Scene.NewVerifier());
            var state = Scene.NewState();
            var bad = new[]
            {
                "/app-login",
                $"/app-login?state={state}",
                $"/app-login?challenge={challenge}",
                $"/app-login?state={state}&challenge=short",
                $"/app-login?state={state}&challenge={challenge}x",
                $"/app-login?state=a&challenge={challenge}",
                $"/app-login?state={state}%26x%3D1&challenge={challenge}",
                $"/app-login?state={state}%2Fa&challenge={challenge}",
                $"/app-login?state={state}&state={state}&challenge={challenge}",
                $"/app-login?state={state}&challenge={challenge}&challenge={challenge}",
            };
            foreach (var path in bad)
            {
                var visit = await scene.AClient.GetAsync(path);
                Assert.Equal(HttpStatusCode.BadRequest, visit.StatusCode);
                Assert.DoesNotContain("pairing.app", await visit.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                var post = await Scene.PostAsync(scene.AClient, path, null, ("_confirms", MakeAppPairingCode.Purpose));
                Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
                Assert.False(post.Headers.Contains("Refresh"));
            }

            Assert.Equal(0, await scene.CodesAsync());
        }

        [RequiresDatabaseFact]
        public async Task A_code_made_for_the_app_is_not_the_code_of_another_person_and_a_new_code_replaces_the_old()
        {
            await using var scene = await Scene.StartAsync();
            var first = Scene.NewVerifier();
            var second = Scene.NewVerifier();
            var pathOne = AppLoginPath(Scene.NewState(), DeviceStore.Challenge(first));
            var pathTwo = AppLoginPath(Scene.NewState(), DeviceStore.Challenge(second));

            var one = HandBackLink().Match(await (await Scene.PostAsync(scene.AClient, pathOne, null, ("_confirms", MakeAppPairingCode.Purpose))).Content.ReadAsStringAsync());
            var two = HandBackLink().Match(await (await Scene.PostAsync(scene.BClient, pathTwo, null, ("_confirms", MakeAppPairingCode.Purpose))).Content.ReadAsStringAsync());

            // B's press does not touch A's code (one live code per person), and each code stands for its own person.
            Assert.Equal(2, await scene.CodesAsync());
            Assert.Equal(HttpStatusCode.OK, (await scene.RedeemAsync(two.Groups[2].Value, second, "iPad of B")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.RedeemAsync(one.Groups[2].Value, first, "iPad of A")).StatusCode);
            Assert.DoesNotContain("iPad of B", await scene.AClient.GetStringAsync("/devices"), StringComparison.Ordinal);
            Assert.DoesNotContain("iPad of A", await scene.BClient.GetStringAsync("/devices"), StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task The_same_person_pressing_twice_ends_the_first_code()
        {
            await using var scene = await Scene.StartAsync();
            var first = Scene.NewVerifier();
            var second = Scene.NewVerifier();
            var one = HandBackLink().Match(await (await Scene.PostAsync(scene.AClient, AppLoginPath(Scene.NewState(), DeviceStore.Challenge(first)), null, ("_confirms", MakeAppPairingCode.Purpose))).Content.ReadAsStringAsync());
            var two = HandBackLink().Match(await (await Scene.PostAsync(scene.AClient, AppLoginPath(Scene.NewState(), DeviceStore.Challenge(second)), null, ("_confirms", MakeAppPairingCode.Purpose))).Content.ReadAsStringAsync());

            Assert.Equal(1, await scene.CodesAsync());
            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.RedeemAsync(one.Groups[2].Value, first)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await scene.RedeemAsync(two.Groups[2].Value, second)).StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task A_press_for_the_other_purpose_confirms_nothing_and_makes_no_code()
        {
            await using var scene = await Scene.StartAsync();
            var path = AppLoginPath(Scene.NewState(), DeviceStore.Challenge(Scene.NewVerifier()));

            // The button of the typed code does not confirm the app sign-in, and the other way round: both are answered with "Really?" (200), no hand-back, no code.
            var onAppLogin = await Scene.PostAsync(scene.AClient, path, null, ("_confirms", MakePairingCode.Purpose));
            Assert.Equal(HttpStatusCode.OK, onAppLogin.StatusCode);
            Assert.False(onAppLogin.Headers.Contains("Refresh"));
            Assert.DoesNotContain("junotes://", await onAppLogin.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            var onDevices = await Scene.PostAsync(scene.AClient, "/devices", null, ("_confirms", MakeAppPairingCode.Purpose));
            Assert.Equal(HttpStatusCode.OK, onDevices.StatusCode);
            Assert.False(Regex.IsMatch(await onDevices.Content.ReadAsStringAsync(), "[A-Z2-7]{5}-[A-Z2-7]{5}"), "no code in the question");

            Assert.Equal(0, await scene.CodesAsync());
        }

        [RequiresDatabaseFact]
        public async Task An_expired_code_is_refused_and_the_right_verifier_does_not_help()
        {
            await using var scene = await Scene.StartAsync();
            var verifier = Scene.NewVerifier();
            var made = await Scene.PostAsync(scene.AClient, AppLoginPath(Scene.NewState(), DeviceStore.Challenge(verifier)), null, ("_confirms", MakeAppPairingCode.Purpose));
            var code = HandBackLink().Match(await made.Content.ReadAsStringAsync()).Groups[2].Value;

            // The clock of the host is not moved: the code's end is put into the past in the database, which is what ten minutes later look like to the store.
            await using (var expire = scene.Database.Data.CreateCommand("update pairing_codes set expires_at = now() - interval '1 second'"))
            {
                Assert.Equal(1, await expire.ExecuteNonQueryAsync());
            }

            Assert.Equal(HttpStatusCode.Unauthorized, (await scene.RedeemAsync(code, verifier)).StatusCode);
        }

        // ---------- the hand-back and the list of pages ----------

        [Fact]
        public void The_hand_back_goes_only_to_junotes_paired_with_a_code_and_a_state_of_the_right_shape()
        {
            Assert.Equal("junotes://paired?code=ABCDE23456&state=S7ate-_1234567890", AppHandBack.Url("ABCDE23456", "S7ate-_1234567890"));
            Assert.Throws<ArgumentException>(() => AppHandBack.Url("ABCDE2345", "S7ate-_1234567890"));
            Assert.Throws<ArgumentException>(() => AppHandBack.Url("abcde23456", "S7ate-_1234567890"));
            foreach (var state in new[] { "short", "S7ate-_1234567890&x=1", "S7ate-_1234567890/..", "S7ate-_1234567890#", "S7ate-_1234567890\n", "https://evil.example/aaaaaaaa" })
            {
                Assert.Throws<ArgumentException>(() => AppHandBack.Url("ABCDE23456", state));
            }
        }

        [Fact]
        public void The_pages_of_pairing_name_notes_read_and_the_app_login_is_never_framed()
        {
            var pages = typeof(Perm).Assembly.GetTypes()
                .Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(Page)) && type.Namespace == typeof(MakePairingCode).Namespace)
                .ToDictionary(type => ((PageAttribute)Attribute.GetCustomAttribute(type, typeof(PageAttribute))!).Route, type => (PageAttribute)Attribute.GetCustomAttribute(type, typeof(PageAttribute))!);

            Assert.Equal(["/app-login", "/devices", "/devices/remove-all", "/devices/{id:guid}/remove"], pages.Keys.Order(StringComparer.Ordinal));
            Assert.All(pages.Values, page => Assert.Equal(Perm.Read, page.Permission));
            Assert.True(pages["/app-login"].NeverFramed);
        }
    }
}
