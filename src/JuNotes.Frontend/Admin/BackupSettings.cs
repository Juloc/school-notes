using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Web.Settings;
using JuNotes.Backend.Backup;

namespace JuNotes.Frontend.Admin
{
    // What the settings page shows: where copies go, and whether the secrets are there. A secret itself never leaves the server (AUTH-13).
    public sealed record BackupSettingsView(
        string? NasPath,
        string NasSource,
        bool PassphraseSet,
        string PassphraseSource,
        string? DriveClientId,
        bool DriveSecretSet,
        bool DriveConnected,
        string DriveSource,
        string? CopiesHeld,
        IReadOnlyList<BackupMirror.Result> Results);

    // The backup targets of the settings page (PLAN-1.0 A7), instead of the environment: the NAS folder, the passphrase of the copies, Google Drive (signed in once through
    // Google). Stored in the instance settings of the base under keys of our own that no generic rule knows (so the plain settings API can neither read nor write them);
    // the passphrase, the client secret and the refresh token are encrypted with the key of the server that is not in the database (SecretBox) and never returned.
    // A value the page has not set yet comes from the environment as before, so a running installation keeps its copies until the administrator sets them here.
    // Copies leave the server only encrypted: without a readable passphrase the NAS and Drive get nothing (the mirror is held), the log and the security log say so, and
    // the page shows it; the backup here goes on as always.
    public sealed partial class BackupSettings(SettingsStore store, SecretBox box, BackupOptions environment, AuditStore audit, ILogger<BackupMirror> mirrorLog) : IBackupMirrorSource, IDisposable
    {
        public const string NasKey = "notes.backup.copy_to";
        public const string PassphraseKey = "notes.backup.passphrase";
        public const string ClientIdKey = "notes.backup.drive.client_id";
        public const string ClientSecretKey = "notes.backup.drive.client_secret";
        public const string RefreshKey = "notes.backup.drive.refresh_token";
        public const string FolderKey = "notes.backup.drive.folder_id";
        public const string ResultsKey = "notes.backup.results";
        public const int MinPassphrase = 12;

        // Each secret is bound to an owner id of its own, so a sealed value cannot be moved to another key.
        private static readonly Dictionary<string, Guid> SecretOwners = new(StringComparer.Ordinal)
        {
            [PassphraseKey] = new("7d1f4e0a-2b6c-4c1e-9a3f-5e8b0c2d4a61"),
            [ClientSecretKey] = new("7d1f4e0a-2b6c-4c1e-9a3f-5e8b0c2d4a62"),
            [RefreshKey] = new("7d1f4e0a-2b6c-4c1e-9a3f-5e8b0c2d4a63"),
        };

        private readonly SemaphoreSlim _gate = new(1, 1);
        private BackupMirror? _mirror;
        private bool _built;

        public void Dispose() => _gate.Dispose();

        private sealed record Values(string? Nas, bool NasHere, string? Passphrase, bool PassphraseHere, bool PassphraseUnreadable, DriveOptions Drive, bool DriveHere)
        {
            public bool HasDestinations => !string.IsNullOrWhiteSpace(Nas) || Drive.IsComplete;

            // Why no copy may go out (BackupMirror.Held), or null.
            public string? Held => !HasDestinations || !string.IsNullOrEmpty(Passphrase) ? null : PassphraseUnreadable ? BackupMirror.PassphraseUnreadable : BackupMirror.NoPassphrase;
        }

        public async Task<BackupMirror?> CurrentAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            try
            {
                if (_built)
                {
                    return _mirror;
                }

                var values = await ReadAsync(ct);
                var destinations = new List<IBackupDestination>();
                if (!string.IsNullOrWhiteSpace(values.Nas))
                {
                    destinations.Add(new FolderDestination(values.Nas));
                }

                if (values.Drive.IsComplete)
                {
                    // Uploads can take a while, so this client is not held to the usual hundred seconds.
                    destinations.Add(new GoogleDriveDestination(new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, values.Drive));
                }

                var held = values.Held;
                if (values.PassphraseUnreadable)
                {
                    LogUnreadable(mirrorLog);
                }

                _mirror = destinations.Count == 0 ? null : new BackupMirror(destinations, values.Passphrase, environment.Keep, mirrorLog)
                {
                    Held = held,
                    Finished = async (results, token) =>
                    {
                        await KeepResultsAsync(results, token);
                        if (held is not null)
                        {
                            await audit.AddAsync("server", "backup.copies_held", null, held == BackupMirror.PassphraseUnreadable
                                ? "no copy to NAS or Drive: the stored passphrase cannot be decrypted (key of the server changed?)"
                                : "no copy to NAS or Drive: no passphrase is set", token);
                        }
                    },
                };
                _built = true;
                return _mirror;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<BackupSettingsView> ViewAsync(CancellationToken ct)
        {
            var values = await ReadAsync(ct);
            var all = await store.GetInstanceAsync(ct);
            var results = Text(all, ResultsKey) is { } json ? JsonSerializer.Deserialize<List<BackupMirror.Result>>(json) ?? [] : [];
            return new BackupSettingsView(
                string.IsNullOrWhiteSpace(values.Nas) ? null : values.Nas,
                Source(values.NasHere, !string.IsNullOrWhiteSpace(environment.CopyTo)),
                !string.IsNullOrEmpty(values.Passphrase),
                Source(values.PassphraseHere, !string.IsNullOrEmpty(environment.Passphrase)),
                values.Drive.ClientId,
                !string.IsNullOrEmpty(values.Drive.ClientSecret),
                values.Drive.IsComplete,
                Source(values.DriveHere, environment.Drive.IsComplete),
                values.Held,
                results);
        }

        // The NAS folder: an absolute path to an existing folder, not the server's own backups or files (a mounted share of the NAS). Empty: no copies there, also when
        // the environment names one. Null: unchanged. A value that is only the one of the environment sent back (the page shows it) is unchanged too: saving another field
        // never moves the NAS or Drive from the environment onto the page. Returns an error code or null, and which parts changed (names, never values).
        public async Task<(string? Error, IReadOnlyList<string> Changed)> SaveAsync(string? nasPath, string? passphrase, string? clientId, string? clientSecret, CancellationToken ct)
        {
            var current = await ReadAsync(ct);
            if (!current.NasHere && nasPath is not null && nasPath.Trim() == (environment.CopyTo ?? string.Empty).Trim())
            {
                nasPath = null;
            }

            if (!current.DriveHere && clientId is not null && clientSecret is not { Length: > 0 } && clientId.Trim() == (environment.Drive.ClientId ?? string.Empty).Trim())
            {
                clientId = null;
            }

            if (nasPath is { Length: > 0 } path)
            {
                path = path.Trim();
                if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
                {
                    return ("backup.nas_missing", []);
                }

                var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
                foreach (var own in new[] { environment.Directory, environment.AssetsDirectory }.OfType<string>().Select(own => Path.GetFullPath(own).TrimEnd(Path.DirectorySeparatorChar)))
                {
                    if (full == own || full.StartsWith(own + Path.DirectorySeparatorChar, StringComparison.Ordinal) || own.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    {
                        return ("backup.nas_own", []);
                    }
                }

                nasPath = full;
            }

            if (passphrase is { } phrase && phrase.Length < MinPassphrase)
            {
                return ("backup.passphrase_short", []);
            }

            var changed = new List<string>();
            if (nasPath is not null)
            {
                await store.SetInstanceAsync(NasKey, JsonSerializer.Serialize(nasPath), ct);
                changed.Add("NAS folder");
            }

            if (passphrase is not null)
            {
                await SealAsync(PassphraseKey, passphrase, ct);
                changed.Add("passphrase");
            }

            if (clientId is not null)
            {
                await store.SetInstanceAsync(ClientIdKey, JsonSerializer.Serialize(clientId.Trim()), ct);
            }

            if (clientSecret is { Length: > 0 })
            {
                await SealAsync(ClientSecretKey, clientSecret.Trim(), ct);
            }

            if (clientId is not null || clientSecret is { Length: > 0 })
            {
                changed.Add("Drive client");
            }

            await InvalidateAsync();
            return (null, changed);
        }

        // What the sign-in at Google needs from here: the client of the Google app the administrator made.
        public async Task<(string ClientId, string ClientSecret)?> ClientAsync(CancellationToken ct)
        {
            var values = await ReadAsync(ct);
            return values.Drive is { ClientId: { Length: > 0 } id, ClientSecret: { Length: > 0 } secret } ? (id, secret) : null;
        }

        public async Task ConnectDriveAsync(string refreshToken, string folderId, CancellationToken ct)
        {
            await SealAsync(RefreshKey, refreshToken, ct);
            await store.SetInstanceAsync(FolderKey, JsonSerializer.Serialize(folderId), ct);
            await InvalidateAsync();
        }

        // Forgets the access to Drive (the folder there stays, with its copies); returns the token, so Google can be told.
        public async Task<string?> DisconnectDriveAsync(CancellationToken ct)
        {
            var values = await ReadAsync(ct);
            await store.SetInstanceAsync(RefreshKey, JsonSerializer.Serialize(string.Empty), ct);
            await store.SetInstanceAsync(FolderKey, JsonSerializer.Serialize(string.Empty), ct);
            await InvalidateAsync();
            return values.DriveHere ? values.Drive.RefreshToken : null;
        }

        private async Task KeepResultsAsync(IReadOnlyList<BackupMirror.Result> results, CancellationToken ct) =>
            await store.SetInstanceAsync(ResultsKey, JsonSerializer.Serialize(JsonSerializer.Serialize(results)), ct);

        private async Task InvalidateAsync()
        {
            await _gate.WaitAsync();
            _built = false;
            _mirror = null;
            _gate.Release();
        }

        private async Task SealAsync(string key, string value, CancellationToken ct) =>
            await store.SetInstanceAsync(key, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(value, SecretOwners[key]))), ct);

        private async Task<Values> ReadAsync(CancellationToken ct)
        {
            var all = await store.GetInstanceAsync(ct);
            var nas = Text(all, NasKey);
            var passphrase = Text(all, PassphraseKey);
            var refresh = Text(all, RefreshKey);
            var driveHere = refresh is not null || Text(all, ClientIdKey) is not null;
            var drive = driveHere
                ? new DriveOptions { ClientId = Text(all, ClientIdKey), ClientSecret = Open(all, ClientSecretKey), RefreshToken = Open(all, RefreshKey), FolderId = Text(all, FolderKey) }
                : environment.Drive;
            var opened = passphrase is null ? environment.Passphrase : Open(all, PassphraseKey);
            return new Values(
                nas is null ? environment.CopyTo : nas,
                nas is not null,
                opened,
                passphrase is not null,
                passphrase is { Length: > 0 } && opened is null,
                drive,
                driveHere);
        }

        private string? Open(IReadOnlyDictionary<string, string> all, string key)
        {
            if (Text(all, key) is not { Length: > 0 } sealedValue)
            {
                return null;
            }

            try
            {
                return box.Decrypt(Convert.FromBase64String(sealedValue), SecretOwners[key]);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static string? Text(IReadOnlyDictionary<string, string> all, string key) =>
            all.TryGetValue(key, out var json) && JsonElement.Parse(json) is { ValueKind: JsonValueKind.String } element ? element.GetString() : null;

        private static string Source(bool here, bool environment) => here ? "settings" : environment ? "environment" : "none";

        [LoggerMessage(Level = LogLevel.Warning, Message = "The passphrase of the backups stored on the page cannot be decrypted (was the key of the server replaced?). No copy goes to the NAS or to Google Drive until it is set again on the page of the backups")]
        private static partial void LogUnreadable(ILogger logger);
    }

    // One sign-in at Google that is under way: it belongs to the administrator who started it, lasts ten minutes and is used once. The browser carries the state in a
    // cookie of its own (SameSite=Lax, so it comes back with Google's redirect, which the strict session cookie does not); only its hash is kept here.
    public sealed class DriveSignIns(TimeProvider time)
    {
        public const string Cookie = "notes_drive_flow";
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

        public sealed record Flow(string Verifier, string RedirectUri, string UserName, DateTimeOffset Started);

        private readonly ConcurrentDictionary<string, Flow> _flows = new(StringComparer.Ordinal);

        public (string State, Flow Flow) Start(string redirectUri, string userName)
        {
            foreach (var old in _flows.Where(pair => time.GetUtcNow() - pair.Value.Started > Lifetime).Select(pair => pair.Key).ToList())
            {
                _flows.TryRemove(old, out _);
            }

            var state = GoogleDriveAuth.Base64Url(RandomNumberGenerator.GetBytes(32));
            var flow = new Flow(GoogleDriveAuth.Base64Url(RandomNumberGenerator.GetBytes(32)), redirectUri, userName, time.GetUtcNow());
            _flows[Hash(state)] = flow;
            return (state, flow);
        }

        // The flow of this state, once: only when the cookie of the browser carries the same state and it is fresh.
        public Flow? Take(string? state, string? cookie)
        {
            if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(cookie)
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(state)), Encoding.UTF8.GetBytes(Hash(cookie)))
                || !_flows.TryRemove(Hash(state), out var flow))
            {
                return null;
            }

            return time.GetUtcNow() - flow.Started <= Lifetime ? flow : null;
        }

        private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
