using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace JuNotes.Backend.Backup
{
    // The addresses of Google; tests point them at a stand-in.
    public sealed record GoogleEndpoints(string Authorize, string Token, string Files, string Revoke)
    {
        public static readonly GoogleEndpoints Real = new(
            "https://accounts.google.com/o/oauth2/v2/auth",
            "https://oauth2.googleapis.com/token",
            "https://www.googleapis.com/drive/v3/files",
            "https://oauth2.googleapis.com/revoke");
    }

    // "Mit Google verbinden" for the backups (PLAN-1.0 A7, owner's choice of 28.11.2026): the administrator signs in at Google once; the server keeps only the refresh token
    // (encrypted) and makes a folder of its own. The scope is drive.file: the server sees only the files it made itself, nothing else of the account.
    public sealed class GoogleDriveAuth(HttpClient client, GoogleEndpoints endpoints)
    {
        public const string Scope = "https://www.googleapis.com/auth/drive.file";
        public const string FolderName = "notes-Sicherungen";

        // The address the browser is sent to; PKCE (S256) binds the answer to this server's request.
        public string AuthorizeUrl(string clientId, string redirectUri, string state, string verifier)
        {
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var query = new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = redirectUri,
                ["response_type"] = "code",
                ["scope"] = Scope,
                ["access_type"] = "offline",
                ["prompt"] = "consent",
                ["state"] = state,
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
            };
            return endpoints.Authorize + "?" + string.Join("&", query.Select(pair => Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));
        }

        // Trades the code for a refresh token. The answer's own text is never passed on: it can name the account.
        public async Task<string> RefreshTokenAsync(string clientId, string clientSecret, string redirectUri, string code, string verifier, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoints.Token)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["redirect_uri"] = redirectUri,
                    ["code"] = code,
                    ["code_verifier"] = verifier,
                    ["grant_type"] = "authorization_code",
                }),
            };
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new IOException($"Google refused the sign-in ({(int)response.StatusCode}).");
            }

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return body.RootElement.TryGetProperty("refresh_token", out var token) && token.GetString() is { Length: > 0 } value
                ? value
                : throw new IOException("Google gave no lasting access (no refresh token).");
        }

        // Makes the folder the backups go into and returns its id.
        public async Task<string> CreateFolderAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct)
        {
            var access = await AccessTokenAsync(clientId, clientSecret, refreshToken, ct);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoints.Files)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { name = FolderName, mimeType = "application/vnd.google-apps.folder" }), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new IOException($"Google Drive refused making the folder ({(int)response.StatusCode}).");
            }

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return body.RootElement.GetProperty("id").GetString() ?? throw new IOException("Google Drive gave no folder id.");
        }

        // Tells Google the access is over; a failure is fine (the token is forgotten here either way), also when Google does not answer in time.
        public async Task RevokeAsync(string refreshToken, CancellationToken ct)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoints.Revoke) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken }) };
                using var _ = await client.SendAsync(request, ct);
            }
            catch (HttpRequestException)
            {
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
        }

        private async Task<string> AccessTokenAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoints.Token)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["refresh_token"] = refreshToken,
                    ["grant_type"] = "refresh_token",
                }),
            };
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new IOException($"Google refused signing in ({(int)response.StatusCode}).");
            }

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return body.RootElement.GetProperty("access_token").GetString() ?? throw new IOException("Google gave no access.");
        }

        public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
