using System.Net;
using System.Text.RegularExpressions;
using JuNotes.Frontend.Devices;

namespace JuNotes.Backend.Tests
{
    // What a person does on the pages, as a browser does it (session cookie, form token, origin): the steps that several test classes need to set up their scene.
    internal static partial class PageSteps
    {
        private const string Origin = "http://localhost";

        [GeneratedRegex("name=\"_token\" value=\"([^\"]+)\"")]
        private static partial Regex TokenField();

        [GeneratedRegex("([A-Z2-7]{5})-([A-Z2-7]{5})")]
        private static partial Regex ShownCode();

        // The form token of the person's session, read from a page of theirs.
        public static async Task<string> FormTokenAsync(HttpClient client) => TokenField().Match(await client.GetStringAsync(new Uri("/devices", UriKind.Relative))).Groups[1].Value;

        // A form of the app's own pages. `token`: the form token of somebody else, for a client that has no session of its own.
        public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? token = null, string? confirms = null)
        {
            var data = new List<KeyValuePair<string, string>> { new("_token", token ?? await FormTokenAsync(client)) };
            if (confirms is not null)
            {
                data.Add(new("_confirms", confirms));
            }

            var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = new FormUrlEncodedContent(data) };
            request.Headers.Add("Origin", Origin);
            return await client.SendAsync(request);
        }

        // The code to type into the iPad, made by the button on /devices; without the dash.
        public static async Task<string> MakePairingCodeAsync(HttpClient client)
        {
            var response = await PostAsync(client, "/devices", confirms: MakePairingCode.Purpose);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var code = ShownCode().Match(await response.Content.ReadAsStringAsync());
            Assert.True(code.Success, "the page shows a code");
            return code.Groups[1].Value + code.Groups[2].Value;
        }

        // What a request without a session gets from a page or a file address: 401, or the way to the sign-in.
        public static bool IsSignedOut(HttpResponseMessage response) =>
            response.StatusCode == HttpStatusCode.Unauthorized
            || (response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString.StartsWith("/sign-in", StringComparison.Ordinal) == true);
    }
}
