using System.Text.RegularExpressions;
using Base.Accounts;

namespace JuNotes.Backend.School
{
    /// <summary>Why a text is not a usable QR code of Untis Mobile.</summary>
    public enum UntisQrProblem { None, NotACode, Insecure, ForeignHost, Missing, BadKey }

    /// <summary>
    /// What the QR code "Untis Mobile" carries: <c>untis://setschool?url=…&amp;school=…&amp;user=…&amp;key=…</c>. The key is a Base32 secret for one-time codes, not the password. It is never written out by
    /// <see cref="ToString"/>, so a log or an error report that prints the account cannot carry it.
    /// </summary>
    public sealed partial record UntisAccount(string Server, string School, string User, string Key)
    {
        private const int Longest = 2000;
        private const int LongestPart = 200;

        public override string ToString() => $"UntisAccount {{ Server = {Server} }}";

        // Only a subdomain of webuntis.com, no port, no user part: the text must not send the server anywhere else.
        [GeneratedRegex(@"^([a-z0-9]([a-z0-9-]{0,62}[a-z0-9])?\.)+webuntis\.com\z", RegexOptions.CultureInvariant)]
        private static partial Regex HostPattern();

        public static bool IsAllowedHost(string host) => HostPattern().IsMatch(host);

        public static UntisAccount? TryParse(string? text, out UntisQrProblem problem)
        {
            // A pasted text may be wrapped over several lines.
            var code = (text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal).Replace("\t", string.Empty, StringComparison.Ordinal).Trim();
            const string Scheme = "untis://setschool";
            var at = code.IndexOf('?', StringComparison.Ordinal);
            if (code.Length > Longest || at < 0 || !string.Equals(code[..at].TrimEnd('/'), Scheme, StringComparison.OrdinalIgnoreCase))
            {
                problem = UntisQrProblem.NotACode;
                return null;
            }

            var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in code[(at + 1)..].Split('&'))
            {
                var equals = pair.IndexOf('=', StringComparison.Ordinal);
                if (equals > 0)
                {
                    // as the Android app reads it: a "+" is a space
                    parts.TryAdd(pair[..equals], Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' ')).Trim());
                }
            }

            if (!(Part("url") is { } url && Part("school") is { } school && Part("user") is { } user && Part("key") is { } key))
            {
                problem = UntisQrProblem.Missing;
                return null;
            }

            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                problem = UntisQrProblem.Insecure;
                return null;
            }

            var host = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url["https://".Length..] : url;
            var slash = host.IndexOf('/', StringComparison.Ordinal);
            host = (slash < 0 ? host : host[..slash]).ToLowerInvariant();
            if (!IsAllowedHost(host))
            {
                problem = UntisQrProblem.ForeignHost;
                return null;
            }

            var secret = key.Replace(" ", string.Empty, StringComparison.Ordinal).TrimEnd('=').ToUpperInvariant();
            if (!IsKey(secret))
            {
                problem = UntisQrProblem.BadKey;
                return null;
            }

            problem = UntisQrProblem.None;
            return new UntisAccount(host, school, user, secret);

            string? Part(string name) => parts.TryGetValue(name, out var value) && value.Length is > 0 and <= LongestPart && !value.Any(char.IsControl) ? value : null;
        }

        private static bool IsKey(string secret)
        {
            try
            {
                return Base32.Decode(secret).Length >= 8;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
