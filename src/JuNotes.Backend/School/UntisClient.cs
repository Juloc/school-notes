using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using JuNotes.Backend.Infrastructure;

namespace JuNotes.Backend.School
{
    /// <summary>What went wrong with a call to Untis. The server's own words are never kept: they may name the person.</summary>
    public enum UntisFailure { KeyRefused, SchoolUnknown, NoRight, ClockWrong, Unreachable, Unreadable }

    public sealed class UntisException(UntisFailure failure, int code = 0) : Exception($"Untis: {failure} ({code})")
    {
        public UntisFailure Failure { get; } = failure;

        /// <summary>The error number of Untis, or the HTTP status; 0 without one.</summary>
        public int Code { get; } = code;
    }

    /// <summary>The element whose timetable is asked for: the signed-in student.</summary>
    public sealed record UntisElement(long Id, string Type);

    public sealed record UntisName(string Brief, string Full);

    /// <summary>Subjects and rooms by their number, as far as an answer names them. Teachers and pupils are never read.</summary>
    public sealed record UntisNames(Dictionary<long, UntisName> Subjects, Dictionary<long, UntisName> Rooms)
    {
        public static UntisNames Empty() => new([], []);

        public void Add(UntisNames other)
        {
            foreach (var (id, name) in other.Subjects)
            {
                Subjects.TryAdd(id, name);
            }

            foreach (var (id, name) in other.Rooms)
            {
                Rooms.TryAdd(id, name);
            }
        }
    }

    /// <summary>One period as the service says it, in the school's wall-clock time.</summary>
    public sealed record UntisPeriod(long Id, DateTime Start, DateTime End, IReadOnlyList<long> Subjects, IReadOnlyList<long> Rooms, IReadOnlyList<long> ReplacedRooms, bool OtherReplaced,
        IReadOnlyList<string> States, string? Substitution, string? Info, string? Lesson, bool Exam, string? ExamName);

    public sealed record UntisExam(long Id, DateTime Start, DateTime End, long SubjectId, string Name, string? Text);

    public sealed record UntisHomework(long Id, long SubjectId, DateOnly Assigned, DateOnly Due, string Text, string? Remark, bool Done);

    public sealed record UntisMessage(long Id, string Subject, string Body);

    public sealed record UntisTimetable(IReadOnlyList<UntisPeriod> Periods, UntisNames Names);

    public sealed record UntisUser(UntisElement Element, UntisNames Names);

    /// <summary>
    /// The calls of the Untis Mobile app (<c>jsonrpc_intern.do</c>, not described by the maker; the shapes are as public libraries read them, see docs/DECISIONS.md, and only the real service can confirm them).
    /// No sign-in and no session: every call carries the user, a one-time code made of the key (RFC 6238, the base's <see cref="Totp"/>) and the time. One request at a time for each server.
    /// </summary>
    public sealed partial class UntisClient(HttpClient client, TimeProvider time)
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
        private const int MaxBytes = FeedFetcher.MaxBytes;
        private const int MaxText = 4000;
        private const int MaxEntries = 2000;

        private readonly ConcurrentDictionary<string, SemaphoreSlim> _servers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The guarded outbound connection: no redirect, no proxy, no address inside the own network.</summary>
        public static HttpMessageHandler CreateHandler() => OutboundGuard.CreateHandler(allowInternal: false);

        /// <summary>The one-time code of a moment, as the number the service takes.</summary>
        public static int Otp(byte[] secret, DateTimeOffset at) => int.Parse(Totp.Hotp(secret, at.ToUnixTimeSeconds() / Totp.StepSeconds), CultureInfo.InvariantCulture);

        public async Task<UntisUser> UserDataAsync(UntisAccount account, CancellationToken ct)
        {
            var result = await CallAsync(account, "getUserData2017", new() { ["elementId"] = 0, ["deviceOs"] = "AND", ["deviceOsVersion"] = "" }, ct);
            var user = Part(result, "userData");
            var id = Number(user, "elemId");
            var type = Text(user, "elemType");
            if (id <= 0 || type is null)
            {
                throw new UntisException(UntisFailure.NoRight);
            }

            return new UntisUser(new UntisElement(id, type), NamesOf(Part(result, "masterData")));
        }

        public async Task<UntisTimetable> TimetableAsync(UntisAccount account, UntisElement element, DateOnly from, DateOnly until, CancellationToken ct)
        {
            var result = await CallAsync(account, "getTimetable2017", new()
            {
                ["id"] = element.Id,
                ["type"] = element.Type,
                ["startDate"] = Day(from),
                ["endDate"] = Day(until),
                ["masterDataTimestamp"] = 0,
                ["timetableTimestamp"] = 0,
                ["timetableTimestamps"] = Array.Empty<long>(),
            }, ct);
            var timetable = Part(result, "timetable");
            return new UntisTimetable([.. Items(timetable, "periods").Select(Period).OfType<UntisPeriod>()], NamesOf(Part(result, "masterData")));
        }

        public async Task<IReadOnlyList<UntisExam>> ExamsAsync(UntisAccount account, UntisElement element, DateOnly from, DateOnly until, CancellationToken ct)
        {
            var result = await CallAsync(account, "getExams2017", Span(element, from, until), ct);
            return [.. Items(result, "exams").Select(Exam).OfType<UntisExam>()];
        }

        public async Task<IReadOnlyList<UntisHomework>> HomeworkAsync(UntisAccount account, UntisElement element, DateOnly from, DateOnly until, CancellationToken ct)
        {
            var result = await CallAsync(account, "getHomeWork2017", Span(element, from, until), ct);
            var lessons = Part(result, "lessonsById");
            var found = new List<UntisHomework>();
            foreach (var item in Items(result, "homeWorks"))
            {
                var id = Number(item, "id");
                if (id == 0 || Date(Text(item, "endDate")) is not { } due || Plain(Text(item, "text")) is not { } text)
                {
                    continue;
                }

                var subject = Number(Part(lessons, Number(item, "lessonId").ToString(CultureInfo.InvariantCulture)), "subjectId");
                var done = item.TryGetProperty("completed", out var completed) && completed.ValueKind == JsonValueKind.True;
                found.Add(new UntisHomework(id, subject, Date(Text(item, "startDate")) ?? due, due, text, Plain(Text(item, "remark")), done));
            }

            return found;
        }

        public async Task<IReadOnlyList<UntisMessage>> MessagesAsync(UntisAccount account, DateOnly day, CancellationToken ct)
        {
            var result = await CallAsync(account, "getMessagesOfDay2017", new() { ["date"] = Day(day) }, ct);
            var found = new List<UntisMessage>();
            foreach (var item in Items(result, "messages"))
            {
                var subject = Plain(Text(item, "subject")) ?? string.Empty;
                var body = Plain(Text(item, "body")) ?? string.Empty;
                if (subject.Length + body.Length > 0)
                {
                    found.Add(new UntisMessage(Number(item, "id"), subject, body));
                }
            }

            return found;
        }

        private static Dictionary<string, object> Span(UntisElement element, DateOnly from, DateOnly until) =>
            new() { ["id"] = element.Id, ["type"] = element.Type, ["startDate"] = Day(from), ["endDate"] = Day(until) };

        private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private async Task<JsonElement> CallAsync(UntisAccount account, string method, Dictionary<string, object> parameters, CancellationToken ct)
        {
            // The account was checked when it was read; checked again here, so no stored row can send a call anywhere else.
            if (!UntisAccount.IsAllowedHost(account.Server))
            {
                throw new UntisException(UntisFailure.SchoolUnknown);
            }

            var gate = _servers.GetOrAdd(account.Server, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(Timeout);
                var now = time.GetUtcNow();
                parameters["auth"] = new { user = account.User, otp = Otp(Base32.Decode(account.Key), now), clientTime = now.ToUnixTimeMilliseconds() };
                var address = new Uri($"https://{account.Server}/WebUntis/jsonrpc_intern.do?m={method}&school={Uri.EscapeDataString(account.School)}");
                using var request = new HttpRequestMessage(HttpMethod.Post, address)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { id = "school-notes", jsonrpc = "2.0", method, @params = new[] { parameters } }), Encoding.UTF8, "application/json"),
                };
                request.Headers.TryAddWithoutValidation("User-Agent", "SchoolNotes");
                try
                {
                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new UntisException(UntisFailure.Unreachable, (int)response.StatusCode);
                    }

                    return Answer(await ReadLimitedAsync(response, limit.Token));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new UntisException(UntisFailure.Unreachable);
                }
                catch (Exception failure) when (failure is HttpRequestException or IOException)
                {
                    throw new UntisException(UntisFailure.Unreachable);
                }
            }
            finally
            {
                gate.Release();
            }
        }

        private static JsonElement Answer(byte[] bytes)
        {
            try
            {
                using var document = JsonDocument.Parse(bytes);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                {
                    var code = (int)Math.Clamp(Number(error, "code"), int.MinValue, int.MaxValue);
                    throw new UntisException(Meaning(code), code);
                }

                return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object
                    ? result.Clone()
                    : throw new UntisException(UntisFailure.Unreadable);
            }
            catch (JsonException)
            {
                throw new UntisException(UntisFailure.Unreadable);
            }
        }

        // The error numbers as BetterUntis names them. Which of them the service really sends for a refused key is not confirmed.
        public static UntisFailure Meaning(int code) => code switch
        {
            -8502 or -8504 or -8511 or -8520 or -8521 or -8525 or -8526 => UntisFailure.KeyRefused,
            -8500 => UntisFailure.SchoolUnknown,
            -8509 or -32601 => UntisFailure.NoRight,
            -8524 => UntisFailure.ClockWrong,
            _ => UntisFailure.Unreadable,
        };

        private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBytes)
                {
                    throw new UntisException(UntisFailure.Unreadable);
                }
            }

            return buffer.ToArray();
        }

        private static JsonElement Part(JsonElement parent, string name)
            => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;

        private static IEnumerable<JsonElement> Items(JsonElement parent, string name)
            => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
                ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).Take(MaxEntries)
                : [];

        private static long Number(JsonElement parent, string name)
            => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;

        private static string? Text(JsonElement parent, string name)
            => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && Words(value)?.Trim() is { Length: > 0 } text ? text : null;

        // A string with half a character (a lone surrogate) cannot be read; it counts as not there.
        private static string? Words(JsonElement value)
        {
            try
            {
                return value.GetString();
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex Markup();

        // Free text of the school: no markup, no NUL, not longer than a page needs.
        private static string? Plain(string? text)
        {
            if (text is null)
            {
                return null;
            }

            var plain = WebUtility.HtmlDecode(Markup().Replace(text, " ")).Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
            if (plain.Length > MaxText)
            {
                // never cut through a character of two halves (an emoji): the database does not take half of one
                plain = plain[..(char.IsHighSurrogate(plain[MaxText - 1]) ? MaxText - 1 : MaxText)];
            }

            return plain.Length == 0 ? null : plain;
        }

        // "2027-01-11T07:55Z": the school's wall clock; the "Z" is written but it is not UTC.
        private static DateTime? Moment(string? text)
            => text is { Length: >= 16 } && DateTime.TryParseExact(text[..16], "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment) && moment.Year is >= 2000 and <= 2100 ? moment : null;

        private static DateOnly? Date(string? text)
            => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year is >= 2000 and <= 2100 ? date : null;

        private static UntisNames NamesOf(JsonElement master)
        {
            var names = UntisNames.Empty();
            foreach (var (list, target) in new[] { ("subjects", names.Subjects), ("rooms", names.Rooms) })
            {
                foreach (var item in Items(master, list))
                {
                    var id = Number(item, "id");
                    var brief = Plain(Text(item, "name"));
                    var full = Plain(Text(item, "longName"));
                    if (id > 0 && (brief ?? full) is { } any)
                    {
                        target.TryAdd(id, new UntisName(brief ?? any, full ?? any));
                    }
                }
            }

            return names;
        }

        private static UntisPeriod? Period(JsonElement item)
        {
            var id = Number(item, "id");
            if (id == 0 || Moment(Text(item, "startDateTime")) is not { } start || Moment(Text(item, "endDateTime")) is not { } end || end <= start)
            {
                return null;
            }

            var subjects = new List<long>();
            var rooms = new List<long>();
            var replacedRooms = new List<long>();
            var otherReplaced = false;
            foreach (var element in Items(item, "elements"))
            {
                var type = Text(element, "type");
                var elementId = Number(element, "id");
                var original = element.TryGetProperty("orgId", out _) ? Number(element, "orgId") : elementId;
                var replaced = original != elementId && original > 0;
                if (type == "ROOM")
                {
                    if (elementId > 0)
                    {
                        rooms.Add(elementId);
                    }

                    if (replaced)
                    {
                        replacedRooms.Add(original);
                    }
                }
                else
                {
                    if (type == "SUBJECT" && elementId > 0)
                    {
                        subjects.Add(elementId);
                    }

                    // of a teacher only that there is another one; never who
                    otherReplaced |= replaced;
                }
            }

            var states = item.TryGetProperty("is", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Where(state => state.ValueKind == JsonValueKind.String).Select(Words).OfType<string>().ToList()
                : [];
            var text = Part(item, "text");
            var exam = Part(item, "exam");
            return new UntisPeriod(id, start, end, subjects, rooms, replacedRooms, otherReplaced, states, Plain(Text(text, "substitution")), Plain(Text(text, "info")), Plain(Text(text, "lesson")),
                states.Contains("EXAM") || exam.ValueKind == JsonValueKind.Object, Plain(Text(exam, "name")));
        }

        private static UntisExam? Exam(JsonElement item)
        {
            var id = Number(item, "id");
            return id == 0 || Moment(Text(item, "startDateTime")) is not { } start || Moment(Text(item, "endDateTime")) is not { } end
                ? null
                : new UntisExam(id, start, end, Number(item, "subjectId"), Plain(Text(item, "name")) ?? Plain(Text(item, "examType")) ?? string.Empty, Plain(Text(item, "text")));
        }
    }
}
