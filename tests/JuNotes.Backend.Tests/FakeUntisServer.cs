using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Microsoft.Extensions.Logging;

namespace JuNotes.Backend.Tests
{
    // The stand-in for Untis: answers the calls of the mobile app as the public libraries read them (docs/DECISIONS.md), one "account" for each user name. It proves what our code sends and reads,
    // not what the real service does. No test asks the real one.
    internal sealed class FakeUntisServer : HttpMessageHandler
    {
        public sealed record Call(Uri Url, string Method, JsonElement Parameters, string Body)
        {
            public string User => Parameters.GetProperty("auth").GetProperty("user").GetString()!;
        }

        public sealed class Account
        {
            public string Subject { get; init; } = "Mathematik";

            public string Code { get; init; } = "M";

            // the days of the timetable; each has one lesson from 08:00 to 08:45
            public List<DateOnly> Days { get; init; } = [];

            // the timetable names no subject and no room
            public bool HideNames { get; init; }

            // an error number answered to every call (0: none)
            public int Error { get; set; }
        }

        public Dictionary<string, Account> Accounts { get; } = new(StringComparer.Ordinal);

        public List<Call> Calls { get; } = [];

        // an HTTP status answered to every call (0: none)
        public int Status { get; set; }

        // runs while a call is being answered
        public Func<Call, Task>? During { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var root = JsonElement.Parse(body);
            var call = new Call(request.RequestUri!, root.GetProperty("method").GetString()!, root.GetProperty("params")[0], body);
            lock (Calls)
            {
                Calls.Add(call);
            }

            if (During is { } during)
            {
                await during(call);
            }

            if (Status != 0)
            {
                return new HttpResponseMessage((HttpStatusCode)Status) { Content = new StringContent("down") };
            }

            var account = Accounts.GetValueOrDefault(call.User);
            var error = account?.Error ?? -8504;
            var answer = error != 0 ? $$$"""{"jsonrpc":"2.0","error":{"code":{{{error}}},"message":"refused for {{{call.User}}}"}}""" : """{"jsonrpc":"2.0","result":""" + Result(call, account!) + "}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }

        private static string Master(Account account) =>
            $$"""{"subjects":[{"id":1,"name":"{{account.Code}}","longName":"{{account.Subject}}"}],"rooms":[{"id":2,"name":"R1","longName":"Raum 1"}],"teachers":[{"id":3,"name":"LEHR","longName":"Frau Geheimname"}]}""";

        private static string Result(Call call, Account account) => call.Method switch
        {
            "getUserData2017" => $$"""{"userData":{"elemId":77,"elemType":"STUDENT","displayName":"Schueler Geheimname"},"masterData":{{Master(account)}}}""",
            "getTimetable2017" => """{"timetable":{"periods":[""" + string.Join(",", account.Days.Select(day => Lesson(account, day))) + """]},"masterData":""" + (account.HideNames ? "{}" : Master(account)) + "}",
            "getExams2017" => """{"exams":[{"id":9,"startDateTime":"2027-01-20T08:00Z","endDateTime":"2027-01-20T09:30Z","subjectId":1,"teacherIds":[3],"name":"Klausur 1","text":"Kapitel 3"}]}""",
            "getHomeWork2017" => """{"homeWorks":[{"id":5,"lessonId":40,"startDate":"2027-01-13","endDate":"2027-01-20","text":"Seite 12","completed":false}],"lessonsById":{"40":{"id":40,"subjectId":1,"teacherIds":[3]}}}""",
            "getMessagesOfDay2017" => """{"messages":[{"id":4,"subject":"Hinweis","body":"<p>Die Halle ist zu.</p>"}]}""",
            _ => "{}",
        };

        private static string Lesson(Account account, DateOnly day)
        {
            var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var id = day.DayNumber + account.Code.Length;
            return $$"""{"id":{{id}},"lessonId":40,"startDateTime":"{{date}}T08:00Z","endDateTime":"{{date}}T08:45Z","text":{"lesson":"","substitution":"","info":""},"elements":[{"type":"SUBJECT","id":1,"orgId":1},{"type":"ROOM","id":2,"orgId":2},{"type":"TEACHER","id":3,"orgId":3}],"is":["REGULAR"]}""";
        }

        // The key of a made-up account and the text its QR code would carry.
        public static readonly string Key = Base32.Encode("throwaway-key-of-tests"u8);

        public static string Qr(string user, string? key = null) => $"untis://setschool?url=stand-in.webuntis.com&school=Test+School&user={user}&key={key ?? Key}&schoolNumber=1";
    }

    // Collects what is logged.
    internal sealed class Lines<T> : ILogger<T>
    {
        public List<string> All { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => All.Add(formatter(state, exception) + " " + exception);
    }
}
