namespace JuNotes.Backend.School
{
    public interface IFeedFetcher
    {
        // Text for an iCal file: decoded with the charset of the answer, UTF-8 when it names none.
        Task<string> GetStringAsync(string url, CancellationToken ct);

        // The raw bytes, for a feed: XML names its own encoding (byte order mark and declaration), which the parser reads.
        Task<byte[]> GetBytesAsync(string url, CancellationToken ct);
    }

    public sealed class FeedFetchException(string message, Exception? inner = null) : Exception(message, inner);

    // Fetches a calendar or a feed. Only https (webcal:// is read as https), at most 5 MB, at most 20 seconds.
    public sealed class FeedFetcher(HttpClient client) : IFeedFetcher
    {
        public const int MaxBytes = 5 * 1024 * 1024;
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

        public static Uri Normalize(string url)
        {
            var trimmed = url.Trim();
            if (trimmed.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = "https://" + trimmed["webcal://".Length..];
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new FeedFetchException("The address must start with https:// (or webcal://).");
            }

            return uri;
        }

        public async Task<string> GetStringAsync(string url, CancellationToken ct)
        {
            var (bytes, charset) = await FetchAsync(url, ct);
            return Decode(bytes, charset);
        }

        public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct) => (await FetchAsync(url, ct)).Bytes;

        internal static string Decode(byte[] bytes, string? charset)
        {
            var encoding = System.Text.Encoding.UTF8;
            if (!string.IsNullOrWhiteSpace(charset))
            {
                try
                {
                    encoding = System.Text.Encoding.GetEncoding(charset.Trim('"', ' '));
                }
                catch (ArgumentException)
                {
                    // An unknown charset is read as UTF-8.
                }
            }

            return encoding.GetString(bytes).TrimStart('\uFEFF');
        }

        private async Task<(byte[] Bytes, string? Charset)> FetchAsync(string url, CancellationToken ct)
        {
            var uri = Normalize(url);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout);
            try
            {
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    // Redirects are never followed (the target could be an inner address); a fixed text.
                    throw new FeedFetchException("The server redirects; the address must be the final one.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new FeedFetchException($"The server answered {(int)response.StatusCode}.");
                }

                await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
                using var buffer = new MemoryStream();
                var chunk = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(chunk, limit.Token)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > MaxBytes)
                    {
                        throw new FeedFetchException("The answer is larger than 5 MB.");
                    }
                }

                return (buffer.ToArray(), response.Content.Headers.ContentType?.CharSet);
            }
            catch (HttpRequestException error)
            {
                // A fixed text for the status page; the detail (it may name the host or the address) is in the inner exception, which the import logs.
                throw new FeedFetchException("The server could not be reached.", error);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new FeedFetchException("The server did not answer within 20 seconds.");
            }
        }
    }
}
