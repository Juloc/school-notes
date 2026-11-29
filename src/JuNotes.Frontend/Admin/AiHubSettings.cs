using System.Text.Json;
using Base.Accounts;
using Base.Web;
using Base.Web.Settings;
using JuNotes.Backend.Ai;

namespace JuNotes.Frontend.Admin
{
    // What the settings page shows of the AI through the hub; the key itself never leaves the server.
    public sealed record HubView(string? Url, bool KeySet, bool Switch, string Mode, string? Suggested);

    // The settings of the AI through the hub (PLAN-1.0 E): the address of the hub, the key of this app (encrypted with SecretBox, never returned, typed by the administrator and
    // never taken from the environment) and the switch. The mode is the hub when the address, the key and the switch are all there, else the own bridge: one rule, shown on the
    // page. Stored in the instance settings of the base under keys of our own.
    public sealed class AiHubSettings(SettingsStore store, SecretBox box, HubSettingsStore hub) : IHubSettings
    {
        public const string UrlKey = "notes.ai.hub_url";
        public const string KeyKey = "notes.ai.hub_key";
        public const string SwitchKey = "notes.ai.hub_on";

        private static readonly Guid KeyOwner = new("7d1f4e0a-2b6c-4c1e-9a3f-5e8b0c2d4a64");

        public async Task<HubAccess?> ActiveAsync(CancellationToken ct)
        {
            var (url, key, on) = await ReadAsync(ct);
            return on && url is { Length: > 0 } && key is { Length: > 0 } ? new HubAccess(url, key) : null;
        }

        public async Task<HubView> ViewAsync(CancellationToken ct)
        {
            var (url, key, on) = await ReadAsync(ct);
            var active = on && url is { Length: > 0 } && key is { Length: > 0 };
            return new HubView(url, !string.IsNullOrEmpty(key), on, active ? "hub" : "codex", (await hub.GetAsync(ct)).Url);
        }

        // The address as typed, without a trailing "/api/ai/v1" (the form the hub shows for its AI gateway). An address that is not http or https is no address: null.
        public static string? CleanUrl(string? input)
        {
            var text = (input ?? string.Empty).Trim().TrimEnd('/');
            if (text.EndsWith("/api/ai/v1", StringComparison.OrdinalIgnoreCase))
            {
                text = text[..^"/api/ai/v1".Length];
            }

            return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo) && uri.Host.Length > 0 ? text : null;
        }

        // Null: unchanged. An empty key is not saved (clearing the key is its own call). Returns an error code or null.
        public async Task<string?> SaveAsync(string? url, string? key, bool? on, CancellationToken ct)
        {
            if (url is not null && CleanUrl(url) is not { } clean)
            {
                return "ai.hub_url";
            }
            else if (url is not null)
            {
                await store.SetInstanceAsync(UrlKey, JsonSerializer.Serialize(CleanUrl(url)), ct);
            }

            if (key is { Length: > 0 })
            {
                await store.SetInstanceAsync(KeyKey, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(key.Trim(), KeyOwner))), ct);
            }

            if (on is { } value)
            {
                await store.SetInstanceAsync(SwitchKey, JsonSerializer.Serialize(value), ct);
            }

            return null;
        }

        public async Task ClearKeyAsync(CancellationToken ct) => await store.DeleteInstanceAsync(KeyKey, ct);

        private async Task<(string? Url, string? Key, bool On)> ReadAsync(CancellationToken ct)
        {
            var all = await store.GetInstanceAsync(ct);
            string? text = null;
            if (all.TryGetValue(UrlKey, out var urlJson) && JsonElement.Parse(urlJson) is { ValueKind: JsonValueKind.String } element)
            {
                text = element.GetString();
            }

            string? key = null;
            if (all.TryGetValue(KeyKey, out var keyJson) && JsonElement.Parse(keyJson) is { ValueKind: JsonValueKind.String } sealedElement && sealedElement.GetString() is { Length: > 0 } sealedValue)
            {
                try
                {
                    key = box.Decrypt(Convert.FromBase64String(sealedValue), KeyOwner);
                }
                catch (FormatException)
                {
                }
            }

            return (text, key, all.TryGetValue(SwitchKey, out var on) && on == "true");
        }
    }
}
