using System.Net;
using System.Text;
using System.Text.Json;
using Base.Web;
using Base.Web.Settings;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The switch for all AI functions of a person (PLAN-1.0 D3), now the base's own (ai.enabled). Ada and Bea are both administrators (the AI door is held for them and for the
    // shared token); each has a device of her own.
    public sealed class AiSwitchTests
    {
        private static async Task<HttpResponseMessage> DeviceAsync(AdminHost host, string token, HttpMethod method, string path, string? json = null)
        {
            var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative)) { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new("Bearer", token);
            return await host.Browser().SendAsync(request);
        }

        private static async Task<bool> EnabledAsync(HttpResponseMessage response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.GetProperty("enabled").GetBoolean();
        }

        private static async Task<string> DeviceOfAsync(AdminHost host, Guid person, string address)
        {
            var devices = host.Services.GetRequiredService<DeviceStore>();
            return (await devices.RedeemAsync((await devices.NewCodeAsync(person, default)).Code, "iPad", address, default))!.Token;
        }

        private static async Task<string?> StoredAsync(AdminHost host, Guid person) =>
            (await host.Services.GetRequiredService<SettingsStore>().GetAllAsync(person, default)).GetValueOrDefault(HubAi.EnabledKey);

        [RequiresDatabaseFact]
        public async Task Switching_the_AI_off_closes_every_AI_path_for_that_person_only_and_nobody_can_set_it_for_somebody_else()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var host = new AdminHost(database);
            var (ada, _) = await host.SignedInPersonAsync();
            var (bea, _) = await host.SignedInPersonAsync();
            var adaDevice = await DeviceOfAsync(host, ada, "198.51.100.1");
            var beaDevice = await DeviceOfAsync(host, bea, "198.51.100.2");

            Assert.True(await EnabledAsync(await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/me/ai")));
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);

            var off = await DeviceAsync(host, adaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":false}""");
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            Assert.False(await EnabledAsync(off));
            Assert.Equal("false", await StoredAsync(host, ada));

            // closed: every AI path of the door, with the same text as ever
            foreach (var (method, path, body) in new[] { (HttpMethod.Post, "/api/v1/ai/quiz", """{"text":"x"}"""), (HttpMethod.Post, "/api/v1/ai/grade", "{}"), (HttpMethod.Get, "/api/v1/ai/profiles", null) })
            {
                var closed = await DeviceAsync(host, adaDevice, method, path, body);
                Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
                Assert.Contains("Die KI ist für dein Konto ausgeschaltet", await closed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }

            Assert.False(await EnabledAsync(await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/me/ai")));

            // Bea is not touched; what she sets is hers only
            Assert.True(await EnabledAsync(await DeviceAsync(host, beaDevice, HttpMethod.Get, "/api/v1/me/ai")));
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, beaDevice, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, beaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":true}""")).StatusCode);
            Assert.Equal("false", await StoredAsync(host, ada));
            Assert.Equal("true", await StoredAsync(host, bea));
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, beaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":false}""")).StatusCode);
            Assert.Equal("false", await StoredAsync(host, ada));

            // she can switch it on again, and the value is the base's (the page /settings/ai shows the same)
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":true}""")).StatusCode);
            Assert.Equal("true", await StoredAsync(host, ada));
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, adaDevice, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await DeviceAsync(host, adaDevice, HttpMethod.Put, "/api/v1/me/ai", "{}")).StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task A_person_who_never_switched_it_on_has_the_AI_off_and_the_profiles_answer_without_a_hub_once_it_is_on()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var host = new AdminHost(database);
            var (ada, _) = await host.SignedInPersonAsync();
            await host.Services.GetRequiredService<SettingsStore>().DeleteAsync(ada, HubAi.EnabledKey, default);
            var device = await DeviceOfAsync(host, ada, "198.51.100.3");

            Assert.False(await EnabledAsync(await DeviceAsync(host, device, HttpMethod.Get, "/api/v1/me/ai")));
            Assert.Equal(HttpStatusCode.Forbidden, (await DeviceAsync(host, device, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);

            await DeviceAsync(host, device, HttpMethod.Put, "/api/v1/me/ai", """{"enabled":true}""");
            // no hub is connected: the list of tasks is still answered, the task itself says it is not set up
            Assert.Equal(HttpStatusCode.OK, (await DeviceAsync(host, device, HttpMethod.Get, "/api/v1/ai/profiles")).StatusCode);
            var task = await DeviceAsync(host, device, HttpMethod.Post, "/api/v1/ai/quiz", """{"text":"x"}""");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, task.StatusCode);
            Assert.Contains("Die KI ist auf dem Server noch nicht eingerichtet.", await task.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }
}
