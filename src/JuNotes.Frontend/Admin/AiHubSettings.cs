using System.Text.Json;
using Base.Accounts;
using Base.Web;
using Base.Web.Settings;
using JuNotes.Backend.Ai;

// STOPGAP (agent rules C-14): the address and key of the hub kept here are this app's own until it syncs to base v0.5.0; then switch to its HubKeyStore (address rule, key
// storage) and HubAi (the call, with AiCodes for the errors) and remove this class.
namespace JuNotes.Frontend.Admin
{
    // What the settings page shows of the AI through the hub; the key itself never leaves the server.
    public sealed record HubView(string? Url, bool KeySet, bool Switch, string Mode, string? Suggested, bool KeyUnreadable);

    // The settings of the AI through the hub (PLAN-1.0 E): the address of the hub, the key of this app (encrypted with SecretBox, never returned, typed by the administrator and
    // never taken from the environment) and the switch. The mode is the hub when the address, the key and the switch are all there, else the own bridge: one rule, shown on the
    // page. Stored in the instance settings of the base under keys of our own.
    public sealed class AiHubSettings(SettingsStore store, SecretBox box, HubSettingsStore hub, AuditStore audit, TimeProvider time) : IHubSettings
    {
        public const string UrlKey = "notes.ai.hub_url";
        public const string KeyKey = "notes.ai.hub_key";
        public const string SwitchKey = "notes.ai.hub_on";

        private static readonly Guid KeyOwner = new("7d1f4e0a-2b6c-4c1e-9a3f-5e8b0c2d4a64");

        private long _lastLogged;

        // A key that is stored but cannot be read (the key of the server changed, e.g. after a restore) is still the hub, "not available": never a quiet fall back to the own bridge
        // (PLAN-1.0 decision 7). The security log hears of it at most once an hour.
        public async Task<HubAccess?> ActiveAsync(CancellationToken ct)
        {
            var (url, key, on, unreadable) = await ReadAsync(ct);
            if (!on || url is not { Length: > 0 })
            {
                return null;
            }

            if (key is { Length: > 0 })
            {
                return new HubAccess(url, key);
            }

            if (!unreadable)
            {
                return null;
            }

            var now = time.GetUtcNow().UtcTicks;
            var last = Interlocked.Read(ref _lastLogged);
            if ((last == 0 || now - last >= TimeSpan.TicksPerHour) && Interlocked.CompareExchange(ref _lastLogged, now, last) == last)
            {
                await audit.AddAsync("server", "ai.hub_key_unreadable", null, "the stored hub key cannot be decrypted (key of the server changed?): AI calls answer \"not available\"", ct);
            }

            return new HubAccess(url, string.Empty, KeyUnreadable: true);
        }

        public async Task<HubView> ViewAsync(CancellationToken ct)
        {
            var (url, key, on, unreadable) = await ReadAsync(ct);
            var active = on && url is { Length: > 0 } && (key is { Length: > 0 } || unreadable);
            return new HubView(url, !string.IsNullOrEmpty(key), on, active ? "hub" : "codex", (await hub.GetAsync(ct)).Url, unreadable);
        }

        // The address of the hub, kept as scheme, host and port only (no path, query, fragment or user: the call adds its own path, and nothing else of what was typed may reach the
        // request), without a trailing "/api/ai/v1". https to any host; plain http only inside the own network (this machine, a private address, a name without a dot), as the rule of
        // the base's HubKeys.NormalizeInnerUrl. Anything else is no address: null.
        public static string? CleanUrl(string? input)
        {
            var text = (input ?? string.Empty).Trim().TrimEnd('/');
            if (text.EndsWith("/api/ai/v1", StringComparison.OrdinalIgnoreCase))
            {
                text = text[..^"/api/ai/v1".Length];
            }

            if (text.Length is 0 or > 200 || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || uri.Host.Length == 0)
            {
                return null;
            }

            if (uri.Scheme == "https")
            {
                return uri.GetLeftPart(UriPartial.Authority);
            }

            if (uri.Scheme != "http")
            {
                return null;
            }

            var host = uri.Host.Trim('[', ']');
            var inside = uri.IsLoopback || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || (System.Net.IPAddress.TryParse(host, out var ip) ? Private(ip) : !host.Contains('.', StringComparison.Ordinal));
            return inside ? uri.GetLeftPart(UriPartial.Authority) : null;
        }

        private static bool Private(System.Net.IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            if (System.Net.IPAddress.IsLoopback(ip))
            {
                return true;
            }

            var b = ip.GetAddressBytes();
            return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                ? b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)
                : (b[0] & 0xfe) == 0xfc;
        }

        // Null: unchanged; an empty address removes it. An empty key is not saved (clearing the key is its own call). Returns an error code or null.
        public async Task<string?> SaveAsync(string? url, string? key, bool? on, CancellationToken ct)
        {
            // an empty address means "remove it"; anything else must be an address
            var removeUrl = url is not null && string.IsNullOrWhiteSpace(url);
            var clean = removeUrl ? null : CleanUrl(url);
            if (url is not null && !removeUrl && clean is null)
            {
                return "ai.hub_url";
            }

            if (removeUrl)
            {
                await store.DeleteInstanceAsync(UrlKey, ct);
            }
            else if (clean is not null)
            {
                await store.SetInstanceAsync(UrlKey, JsonSerializer.Serialize(clean), ct);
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

        private async Task<(string? Url, string? Key, bool On, bool Unreadable)> ReadAsync(CancellationToken ct)
        {
            var all = await store.GetInstanceAsync(ct);
            string? text = null;
            if (all.TryGetValue(UrlKey, out var urlJson) && JsonElement.Parse(urlJson) is { ValueKind: JsonValueKind.String } element)
            {
                text = CleanUrl(element.GetString());   // also what an older version stored with a path
            }

            string? key = null;
            var unreadable = false;
            if (all.TryGetValue(KeyKey, out var keyJson) && JsonElement.Parse(keyJson) is { ValueKind: JsonValueKind.String } sealedElement && sealedElement.GetString() is { Length: > 0 } sealedValue)
            {
                try
                {
                    key = box.Decrypt(Convert.FromBase64String(sealedValue), KeyOwner);
                }
                catch (FormatException)
                {
                }

                unreadable = string.IsNullOrEmpty(key);
            }

            return (text, key, all.TryGetValue(SwitchKey, out var on) && on == "true", unreadable);
        }
    }
}
