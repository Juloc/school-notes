using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace JuNotes.Backend.Backup
{
    public interface IBackupDestination
    {
        string Name { get; }

        // Puts one file there under `name` and returns once it is complete.
        Task UploadAsync(string localPath, string name, CancellationToken ct);

        // The names of what is already there, so old ones can be removed.
        Task<IReadOnlyList<string>> ListAsync(CancellationToken ct);

        Task DeleteAsync(string name, CancellationToken ct);
    }

    public sealed class DriveOptions
    {
        public string? ClientId { get; set; }

        public string? ClientSecret { get; set; }

        // From a one-time sign-in of the owner; the server only ever asks Drive for access with it.
        public string? RefreshToken { get; set; }

        // The Drive folder the backups go into.
        public string? FolderId { get; set; }

        public bool IsComplete => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(RefreshToken) && !string.IsNullOrWhiteSpace(FolderId);
    }

    // A second folder, typically a share of the NAS mounted into the container.
    public sealed class FolderDestination(string directory, string name = "NAS-Ordner") : IBackupDestination
    {
        public string Name { get; } = name;

        public async Task UploadAsync(string localPath, string name, CancellationToken ct)
        {
            // The folder is the owner's to set up (a share mounted into the container): a folder that is not there is an error to show, not one to create (K3).
            var target = Path.Combine(directory, name);
            var partial = target + ".partial";
            try
            {
                await using (var input = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await input.CopyToAsync(output, ct);
                }

                File.Move(partial, target, overwrite: true);
            }
            finally
            {
                File.Delete(partial);
            }
        }

        public Task<IReadOnlyList<string>> ListAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<string>>(Directory.Exists(directory) ? Directory.EnumerateFiles(directory).Select(Path.GetFileName).OfType<string>().Where(file => !file.EndsWith(".partial", StringComparison.Ordinal)).ToList() : []);

        public Task DeleteAsync(string name, CancellationToken ct)
        {
            // Only a plain file name inside the folder: a name from outside never leaves it.
            if (name != Path.GetFileName(name))
            {
                throw new InvalidOperationException("Not a plain file name.");
            }

            File.Delete(Path.Combine(directory, name));
            return Task.CompletedTask;
        }
    }

    // Google Drive over its REST API: the access token is asked with the refresh token, a file goes up in one resumable request.
    public sealed class GoogleDriveDestination(HttpClient client, DriveOptions options) : IBackupDestination
    {
        private string? _token;
        private DateTimeOffset _expires;

        public string Name => "Google Drive";

        public async Task UploadAsync(string localPath, string name, CancellationToken ct)
        {
            var token = await AccessTokenAsync(ct);
            var metadata = JsonSerializer.Serialize(new { name, parents = new[] { options.FolderId } });
            using var start = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable")
            {
                Content = new StringContent(metadata, Encoding.UTF8, "application/json"),
            };
            start.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var started = await client.SendAsync(start, ct);
            await EnsureAsync(started, "starting the upload");
            var session = started.Headers.Location ?? throw new IOException("Google Drive gave no upload address.");

            await using var file = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var upload = new HttpRequestMessage(HttpMethod.Put, session) { Content = new StreamContent(file) };
            upload.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            upload.Content.Headers.ContentLength = file.Length;
            using var done = await client.SendAsync(upload, ct);
            await EnsureAsync(done, "uploading");
        }

        public async Task<IReadOnlyList<string>> ListAsync(CancellationToken ct)
        {
            var names = new List<(string Name, string Id)>();
            string? page = null;
            do
            {
                var query = Uri.EscapeDataString($"'{options.FolderId}' in parents and trashed = false and name contains 'junotes-'");
                var url = $"https://www.googleapis.com/drive/v3/files?q={query}&fields=nextPageToken,files(id,name)&pageSize=200" + (page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
                using var request = await AuthorizedAsync(HttpMethod.Get, url, ct);
                using var response = await client.SendAsync(request, ct);
                await EnsureAsync(response, "listing");
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                foreach (var item in body.RootElement.GetProperty("files").EnumerateArray())
                {
                    // Deleting needs the id, which is kept per name (Drive allows several files of one name).
                    names.Add((item.GetProperty("name").GetString()!, item.GetProperty("id").GetString()!));
                }

                page = body.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
            }
            while (page is not null);
            return Remember(names);
        }

        private readonly Dictionary<string, List<string>> _ids = [];

        // The ids are what the last listing found, so a name deleted earlier is not deleted twice and nothing stale is kept.
        private List<string> Remember(List<(string Name, string Id)> entries)
        {
            _ids.Clear();
            foreach (var (name, id) in entries)
            {
                if (!_ids.TryGetValue(name, out var ids))
                {
                    _ids[name] = ids = [];
                }

                ids.Add(id);
            }

            return entries.Select(entry => entry.Name).Distinct().ToList();
        }

        public async Task DeleteAsync(string name, CancellationToken ct)
        {
            if (!_ids.Remove(name, out var ids))
            {
                return;
            }

            foreach (var id in ids)
            {
                using var request = await AuthorizedAsync(HttpMethod.Delete, $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(id)}", ct);
                using var response = await client.SendAsync(request, ct);
                await EnsureAsync(response, "deleting");
            }
        }

        private async Task<HttpRequestMessage> AuthorizedAsync(HttpMethod method, string url, CancellationToken ct)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(ct));
            return request;
        }

        private async Task<string> AccessTokenAsync(CancellationToken ct)
        {
            if (_token is not null && DateTimeOffset.UtcNow < _expires - TimeSpan.FromMinutes(1))
            {
                return _token;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = options.ClientId!,
                    ["client_secret"] = options.ClientSecret!,
                    ["refresh_token"] = options.RefreshToken!,
                    ["grant_type"] = "refresh_token",
                }),
            };
            using var response = await client.SendAsync(request, ct);
            await EnsureAsync(response, "signing in");
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            _token = body.RootElement.GetProperty("access_token").GetString();
            _expires = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(body.RootElement.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 3000);
            return _token!;
        }

        // The answer's own text is left out: it can name the account.
        private static Task EnsureAsync(HttpResponseMessage response, string step)
            => response.IsSuccessStatusCode ? Task.CompletedTask : throw new IOException($"Google Drive refused {step} ({(int)response.StatusCode}).");
    }

    // Copies each finished backup to every destination, always encrypted (without a passphrase nothing is sent), and keeps only the newest ones there.
    public sealed partial class BackupMirror(IReadOnlyList<IBackupDestination> destinations, string? passphrase, int keep, ILogger<BackupMirror> logger)
    {
        public sealed record Result(string Destination, bool Ok, string? Error, DateTimeOffset? At = null);

        public bool IsActive => destinations.Count > 0;

        public IReadOnlyList<string> Names => destinations.Select(destination => destination.Name).ToList();

        public bool Encrypts => !string.IsNullOrEmpty(passphrase);

        // Why no copy goes out at all (an error code), or null. Copies to the NAS or to Google Drive are never made without a passphrase (owner's rule of 29.11.2026):
        // a held mirror sends nothing, logs a warning and reports every destination as failed with this code, so the page shows it. The backup here is not touched.
        public string? Held { get; init; }

        public const string NoPassphrase = "backup.held_no_passphrase";

        public const string PassphraseUnreadable = "backup.held_passphrase_unreadable";

        public IReadOnlyList<Result> Last { get; private set; } = [];

        // Told after every run, so the results can be kept beyond this instance (the settings page shows the last result of each destination).
        public Func<IReadOnlyList<Result>, CancellationToken, Task>? Finished { get; set; }

        // A file to copy: where it is and under which name it arrives. A file in a place of its own (the key) is encrypted into the temporary folder, never next to its source.
        public sealed record MirrorFile(string Path, string Name, bool EncryptBesideSource = true);

        public Task<IReadOnlyList<Result>> MirrorAsync(IReadOnlyList<string> files, bool prune, CancellationToken ct)
            => MirrorAsync(files.Select(file => new MirrorFile(file, Path.GetFileName(file))).ToList(), prune, ct);

        public async Task<IReadOnlyList<Result>> MirrorAsync(IReadOnlyList<MirrorFile> files, bool prune, CancellationToken ct)
        {
            var results = new List<Result>();
            foreach (var destination in destinations)
            {
                if (Held is { } held)
                {
                    LogHeld(logger, destination.Name, held);
                    results.Add(new Result(destination.Name, false, held, DateTimeOffset.UtcNow));
                    continue;
                }

                try
                {
                    foreach (var file in files)
                    {
                        await SendAsync(destination, file, ct);
                    }

                    if (prune)
                    {
                        foreach (var old in Obsolete(await destination.ListAsync(ct), keep))
                        {
                            await destination.DeleteAsync(old, ct);
                        }
                    }

                    results.Add(new Result(destination.Name, true, null, DateTimeOffset.UtcNow));
                }
                // A timeout of the destination's own client is an OperationCanceledException too, but not a stop of the server: it fails that copy only (K1).
                catch (Exception error) when (error is IOException or HttpRequestException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException
                    || (error is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    LogFailed(logger, destination.Name, error);
                    results.Add(new Result(destination.Name, false, error.Message, DateTimeOffset.UtcNow));
                }
            }

            Last = results;
            if (Finished is { } finished)
            {
                try
                {
                    await finished(results, ct);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    LogNotKept(logger, error);
                }
            }

            return results;
        }

        private async Task SendAsync(IBackupDestination destination, MirrorFile file, CancellationToken ct)
        {
            // Never in the clear (owner's rule of 29.11.2026): this is the last guard, the held mirror normally stops earlier.
            if (string.IsNullOrEmpty(passphrase))
            {
                throw new InvalidOperationException(NoPassphrase);
            }

            // Only the encrypted copy is ever written, and it is deleted when it has been sent.
            var encrypted = file.EncryptBesideSource ? file.Path + ".enc.partial" : Path.Combine(Path.GetTempPath(), "junotes-" + Guid.NewGuid().ToString("N") + ".enc.partial");
            try
            {
                await BackupCrypto.EncryptAsync(file.Path, encrypted, passphrase, ct);
                await destination.UploadAsync(encrypted, file.Name + ".enc", ct);
            }
            finally
            {
                File.Delete(encrypted);
            }
        }

        // What to remove at a destination: all files of every backup but the newest ones. A backup is a dump and its scans, found by the name without its ending.
        // Only names of our own backups count (what BackupFiles.TryParse accepts once the endings are off); anything else stays. Automatic and before-migration backups
        // keep `keep`, manual ones the newest BackupFiles.ManualKeep.
        public static IReadOnlyList<string> Obsolete(IEnumerable<string> names, int keep)
        {
            var ours = names.Select(name => (Name: name, Stem: Stem(name)))
                .Select(item => (item.Name, item.Stem, Parsed: BackupFiles.TryParse(item.Stem + ".dump", out _, out var kind), Kind: kind))
                .Where(item => item.Parsed)
                .GroupBy(item => item.Stem)
                .Select(group => (Stem: group.Key, Manual: group.First().Kind == BackupKind.Manual, Names: group.Select(item => item.Name)))
                .ToList();
            var obsolete = new List<string>();
            foreach (var (manual, kept) in new[] { (false, Math.Max(1, keep)), (true, BackupFiles.ManualKeep) })
            {
                obsolete.AddRange(ours.Where(group => group.Manual == manual).OrderByDescending(group => group.Stem, StringComparer.Ordinal).Skip(kept).SelectMany(group => group.Names));
            }

            return obsolete;
        }

        internal static string Stem(string name)
        {
            foreach (var ending in new[] { ".enc", ".assets.zip", ".key", ".dump" })
            {
                while (name.EndsWith(ending, StringComparison.Ordinal))
                {
                    name = name[..^ending.Length];
                }
            }

            return name;
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "The results of copying the backup could not be kept")]
        private static partial void LogNotKept(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "No copy of the backup went to {Destination}: {Reason}. Copies leave the server only encrypted; set the passphrase on the page of the backups (the backup here is complete)")]
        private static partial void LogHeld(ILogger logger, string destination, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Copying the backup to {Destination} failed")]
        private static partial void LogFailed(ILogger logger, string destination, Exception exception);
    }
}
