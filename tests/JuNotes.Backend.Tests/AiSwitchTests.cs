using System.Net;
using System.Text;
using System.Text.Json;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The switch for all AI functions (PLAN-1.0 D3). Ada is the administrator, Bea a member; each has a device of their own.
    public sealed class AiSwitchTests
    {
        private static HttpRequestMessage Web(HttpMethod method, string path, string? json = null)
        {
            var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Base", "1");
            request.Headers.Add("Origin", "http://localhost");
            return request;
        }

        private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }

        private static async Task<HttpResponseMessage> DeviceAsync(AdminHost host, string token, HttpMethod method, string path, string? json = null)
        {
            var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new("Bearer", token);
            return await host.Browser().SendAsync(request);
        }

        [RequiresDatabaseFact(Skip = "old web API, waits for its rewrite: docs/TESTS-OLD-WEB.md")]
        public async Task Switching_the_AI_off_closes_it_for_that_person_only_in_app_and_web_and_the_administrator_sees_who_has_it_off()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);
            var (ada, adaWeb) = await host.SignedInPersonAsync();
            var (bea, _) = await host.SignedInPersonAsync("member");
            var devices = host.Services.GetRequiredService<DeviceStore>();
            var adaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(ada, default)).Code, "iPad", "198.51.100.1", default))!.Token;
            var beaDevice = (await devices.RedeemAsync((await devices.NewCodeAsync(bea, default)).Code, "iPad", "198.51.100.2", default))!.Token;

            // on unless it was switched off
            Assert.True((await ReadAsync(await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/me/ai"))).GetProperty("enabled").GetBoolean());
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);

            var off = await DeviceAsync(host, adaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":false}""");
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            Assert.False((await ReadAsync(off)).GetProperty("enabled").GetBoolean());

            // closed: every AI path of the door, and the web shows it
            var closed = await DeviceAsync(host, adaDevice, HttpMethod.Post, "/api/v1/ai/quiz", """{"text":"x"}""");
            Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
            Assert.Contains("ausgeschaltet", await closed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Forbidden, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);
            Assert.False((await ReadAsync(await adaWeb.SendAsync(Web(HttpMethod.Get, "/api/web/v1/me/ai")))).GetProperty("enabled").GetBoolean());

            // another person is not touched, and cannot set it for her
            Assert.True((await ReadAsync(await DeviceAsync(host, beaDevice, HttpMethod.Get, "/api/v1/me/ai"))).GetProperty("enabled").GetBoolean());
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, beaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":true}""")).StatusCode);
            Assert.False((await ReadAsync(await adaWeb.SendAsync(Web(HttpMethod.Get, "/api/web/v1/me/ai")))).GetProperty("enabled").GetBoolean());

            // the administrator sees the state of each person
            var list = await ReadAsync(await adaWeb.SendAsync(Web(HttpMethod.Get, "/api/web/v1/admin/devices")));
            var states = list.GetProperty("people").EnumerateArray().ToDictionary(person => person.GetProperty("id").GetString()!, person => person.GetProperty("aiEnabled").GetBoolean());
            Assert.False(states[ada.ToString()]);
            Assert.True(states[bea.ToString()]);

            // and she can switch it on again, from the web as well
            var on = await adaWeb.SendAsync(Web(HttpMethod.Put, "/api/web/v1/me/ai", """{"enabled":true}"""));
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await adaWeb.SendAsync(Web(HttpMethod.Put, "/api/web/v1/me/ai", "{}"))).StatusCode);
        }
    }
}
