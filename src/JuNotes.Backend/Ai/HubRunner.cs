using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using JuNotes.Integrations.Codex;

// STOPGAP (agent rules C-14): this client, AiHubSettings and the rules below are this app's own until it syncs to base v0.5.0; then switch to its HubAi (the call and the
// model rule), HubKeyStore (address and key) and AiCodes (the hub's error codes) and remove this part.
namespace JuNotes.Backend.Ai
{
    // Where the AI gateway of the hub is and the key of this app. Null while the hub is not the way (no address, no key, or the switch is off): then the own bridge answers.
    public sealed record HubAccess(string Url, string Key, bool KeyUnreadable = false);

    // Read for every call, so a change on the settings page counts for the next request (PLAN-1.0 E).
    public interface IHubSettings
    {
        Task<HubAccess?> ActiveAsync(CancellationToken ct);
    }

    // The http client of the hub, wrapped so a test can put a stand-in in its place.
    public sealed record HubHttp(HttpClient Client)
    {
        // The real client: no redirect, no proxy from the environment, and never to a link-local address (where cloud metadata lives); the rule of the base's HubDirectory.
        public static HubHttp Create() => new(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = GuardedConnectAsync, ConnectTimeout = TimeSpan.FromSeconds(5) })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        });

        internal static bool Allowed(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6Multicast || address.IsIPv6LinkLocal)
            {
                return false;
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = address.GetAddressBytes();
                if ((bytes[0] == 169 && bytes[1] == 254) || bytes[0] >= 224)
                {
                    return false;
                }
            }

            return true;
        }

        private static async ValueTask<Stream> GuardedConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
        {
            var addresses = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct)).Where(Allowed).ToArray();
            if (addresses.Length == 0)
            {
                throw new HttpRequestException("The address of the hub is not allowed.");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    // The hub did not answer a call because the budget of this app is used up for now (or it is rate limited); `ResetsAt` is when it comes back, when the hub said.
    public sealed class AiBudgetException(string message, DateTimeOffset? resetsAt) : Exception(message)
    {
        public DateTimeOffset? ResetsAt { get; } = resetsAt;
    }

    // The way through the hub (POST /api/ai/v1/chat with the key of this app, as the calendar app uses it): the instruction and the shape of the answer go in as the system
    // text, the material as the user text, and the answer must be one JSON object. Nothing here logs a text or repeats the key; the caller's cancellation cancels the call, so a
    // person who leaves the page stops it (PLAN-1.0 E).
    public sealed partial class HubRunner(HubHttp http)
    {
        // The hub takes "default" or "provider/model" and nothing else (base HubAi.ModelPattern); a model of the own bridge such as a Codex model is not one of them.
        [GeneratedRegex("^(default|[A-Za-z0-9._-]{1,40}/[A-Za-z0-9._:-]{1,80})$")]
        private static partial Regex ModelPattern();

        internal static string ModelFor(string? model) => model is { Length: > 0 } && ModelPattern().IsMatch(model) ? model : "default";

        public const int MaxTokens = 4000;
        public const int MaxAnswerBytes = 400_000;

        public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(4);

        public async Task<CodexResult> RunAsync(HubAccess access, CodexRequest request, CancellationToken ct)
        {
            var system = request.Instruction + "\n\nAntworte nur mit einem einzigen JSON-Objekt, ohne Text davor oder danach und ohne Markdown."
                + (request.SchemaJson is { Length: > 0 } schema ? "\nDas Objekt muss diesem JSON-Schema folgen:\n" + schema : string.Empty);
            using var message = new HttpRequestMessage(HttpMethod.Post, access.Url.TrimEnd('/') + "/api/ai/v1/chat")
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    model = ModelFor(request.Model),
                    effort = string.IsNullOrWhiteSpace(request.Effort) ? "low" : request.Effort,
                    maxTokens = MaxTokens,
                    stream = false,
                    messages = new[] { new { role = "system", content = system }, new { role = "user", content = request.Input } },
                }), Encoding.UTF8, "application/json"),
            };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.Key);

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout);
            string? body;
            int status;
            try
            {
                using var response = await http.Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                status = (int)response.StatusCode;
                body = await ReadCappedAsync(response, limit.Token);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
            {
                throw new CodexUnavailableException("The hub did not answer.");
            }

            if (status is < 200 or >= 300)
            {
                throw Refused(status, body);
            }

            return Parse(body);
        }

        // What the hub counts for this app (GET /api/ai/v1/usage), as it answers, for the administrator to hold against the own count. Null when it does not answer or answers
        // something that is not JSON; the form of the answer is the hub's own and is not interpreted here.
        public async Task<JsonElement?> UsageAsync(HubAccess access, CancellationToken ct)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, access.Url.TrimEnd('/') + "/api/ai/v1/usage");
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.Key);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                using var response = await http.Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                if (!response.IsSuccessStatusCode || await ReadCappedAsync(response, limit.Token) is not { Length: <= 8192 } body)
                {
                    return null;
                }

                using var document = JsonDocument.Parse(body);
                return document.RootElement.Clone();
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException)
            {
                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                return null;
            }
        }

        // The error of the hub as one of ours. A budget that is used up is told as such, never retried and never answered by the own bridge instead.
        internal static Exception Refused(int status, string? body)
        {
            string? code = null;
            DateTimeOffset? resetsAt = null;
            try
            {
                using var document = JsonDocument.Parse(body ?? string.Empty);
                if (document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                {
                    code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    resetsAt = error.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(r.GetString(), null, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;
                }
            }
            catch (JsonException)
            {
            }

            if (code is "budget_exceeded" or "rate_limited" or "too_many_requests" or "plan_limit" || status == 429)
            {
                return new AiBudgetException("The budget of the hub for this app is used up for now.", resetsAt);
            }

            if (code is "bad_request" or "bad_person" or "request_too_large" or "files_not_allowed")
            {
                return new CodexFailedException("The hub did not accept the request.");
            }

            // the app's key or the hub is not ready (the codes of the hub, as base AiCodes.FromHub): nothing the person can do, so "not available", not a failure
            return status is >= 500 or 401 or 403 || code is "missing_key" or "invalid_key" or "app_disabled" or "scope_missing" or "model_not_allowed" or "no_default_model" or "unknown_model" or "ai_disabled" or "provider_off" or "provider_unverified" or "provider_not_ready" or "not_signed_in" or "provider_unavailable" or "provider_error" or "timeout"
                ? new CodexUnavailableException("The hub AI is off or not available.")
                : new CodexFailedException("The hub did not accept the request.");
        }

        // The text of the answer is a JSON object, perhaps wrapped in a code fence or in a sentence: the first complete object is taken.
        internal static CodexResult Parse(string? body)
        {
            string? text = null;
            try
            {
                using var document = JsonDocument.Parse(body ?? string.Empty);
                if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                {
                    text = t.GetString();
                }
            }
            catch (JsonException)
            {
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                throw new CodexFailedException("The hub gave no text.");
            }

            var start = text.IndexOf('{', StringComparison.Ordinal);
            var end = text.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                throw new CodexFailedException("The answer was not JSON.");
            }

            try
            {
                using var answer = JsonDocument.Parse(text[start..(end + 1)]);
                return new CodexResult(text, answer.RootElement.Clone());
            }
            catch (JsonException)
            {
                throw new CodexFailedException("The answer was not JSON.");
            }
        }

        private static async Task<string?> ReadCappedAsync(HttpResponseMessage response, CancellationToken ct)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (memory.Length + read > MaxAnswerBytes)
                {
                    return null;
                }

                memory.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(memory.ToArray());
        }
    }

    // The one runner the learning helper talks to: through the hub when it is set up and switched on, else through the own bridge (Codex). Which one is decided afresh for
    // every call. There is no quiet falling back: a call that went to the hub and failed there is a failure, it is not tried again on the own bridge (two ways would count and
    // bill twice, and nobody would see which one ran). In the mode of the hub the process of Codex is never started.
    public sealed class ModeRunner(ICodexRunner codex, HubRunner hub, IHubSettings? settings = null) : ICodexRunner
    {
        public async Task<CodexResult> RunAsync(CodexRequest request, CancellationToken ct)
        {
            if (settings is null || await settings.ActiveAsync(ct) is not { } access)
            {
                return await codex.RunAsync(request, ct);
            }

            // the key is stored but cannot be read: still the hub's way, and "not available" as any key error of the hub (HubRunner.Refused); the bridge is never started
            return access.KeyUnreadable ? throw new CodexUnavailableException("The hub AI is off or not available.") : await hub.RunAsync(access, request, ct);
        }
    }
}
