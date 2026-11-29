using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using JuNotes.Integrations.Codex;

namespace JuNotes.Backend.Ai
{
    // Where the AI gateway of the hub is and the key of this app. Null while the hub is not the way (no address, no key, or the switch is off): then the own bridge answers.
    public sealed record HubAccess(string Url, string Key);

    // Read for every call, so a change on the settings page counts for the next request (PLAN-1.0 E).
    public interface IHubSettings
    {
        Task<HubAccess?> ActiveAsync(CancellationToken ct);
    }

    // The http client of the hub, wrapped so a test can put a stand-in in its place.
    public sealed record HubHttp(HttpClient Client);

    // The hub did not answer a call because the budget of this app is used up for now (or it is rate limited); `ResetsAt` is when it comes back, when the hub said.
    public sealed class AiBudgetException(string message, DateTimeOffset? resetsAt) : Exception(message)
    {
        public DateTimeOffset? ResetsAt { get; } = resetsAt;
    }

    // The way through the hub (POST /api/ai/v1/chat with the key of this app, as the calendar app uses it): the instruction and the shape of the answer go in as the system
    // text, the material as the user text, and the answer must be one JSON object. Nothing here logs a text or repeats the key; the caller's cancellation cancels the call, so a
    // person who leaves the page stops it (PLAN-1.0 E).
    public sealed class HubRunner(HubHttp http)
    {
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
                    model = string.IsNullOrWhiteSpace(request.Model) ? "default" : request.Model,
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

            return status >= 500 || code is "ai_disabled" or "provider_off" or "provider_unverified" or "provider_not_ready" or "not_signed_in" or "provider_unavailable" or "provider_error" or "timeout"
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
            => settings is not null && await settings.ActiveAsync(ct) is { } access ? await hub.RunAsync(access, request, ct) : await codex.RunAsync(request, ct);
    }
}
