using System.Net;
using System.Net.Sockets;
using System.Text;
using Base.Accounts;
using JuNotes.Backend.School;

namespace JuNotes.Backend.Tests
{
    // The pure parts of the timetable from Untis: the text of the QR code, the one-time code, the calls, what a period becomes, when the server asks, and the outbound guard.
    public class UntisTests
    {
        private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

        private const string Good = "untis://setschool?url=xyz.webuntis.com&school=Test+School&user=anna&key=JBSWY3DPEHPK3PXP";

        [Theory]
        [InlineData(Good, "xyz.webuntis.com", "Test School", "anna")]
        [InlineData("  UNTIS://setschool/?url=https%3A%2F%2FXyz.WebUntis.com%2FWebUntis%2F&school=a%20b&user=c%40d&key=jbswy3dpehpk3pxp%3D%3D&schoolNumber=4  ", "xyz.webuntis.com", "a b", "c@d")]
        [InlineData("untis://setschool?url=a.b.webuntis.com&school=s&\r\nuser=u&key=JBSWY3DP\nEHPK3PXP", "a.b.webuntis.com", "s", "u")]
        public void The_text_of_the_code_is_read(string text, string server, string school, string user)
        {
            var account = UntisAccount.TryParse(text, out var problem);

            Assert.Equal(UntisQrProblem.None, problem);
            Assert.Equal((server, school, user, "JBSWY3DPEHPK3PXP"), (account!.Server, account.School, account.User, account.Key));
            // a log or an error report that prints the account has no key in it
            Assert.DoesNotContain(account.Key, account.ToString(), StringComparison.Ordinal);
        }

        private sealed class Says(string answer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") });
        }

        [Fact]
        public async Task Half_a_character_in_a_text_never_reaches_the_database()
        {
            // the first message has a lone surrogate, the second an emoji exactly where the text is cut
            var body = new string('a', 3999) + "\U0001F600 end";
            var answer = $$$"""{"result":{"messages":[{"id":1,"subject":"\ud83d","body":"ok"},{"id":2,"subject":"s","body":"{{{body}}}"}]}}""";
            var client = new UntisClient(new HttpClient(new Says(answer)), TimeProvider.System);

            var messages = await client.MessagesAsync(UntisAccount.TryParse(Good, out _)!, new DateOnly(2027, 1, 13), default);

            Assert.Equal(["", "s"], messages.Select(message => message.Subject));
            Assert.Equal(new string('a', 3999), messages[1].Body);
        }

        [Theory]
        [InlineData(null, UntisQrProblem.NotACode)]
        [InlineData("", UntisQrProblem.NotACode)]
        [InlineData("https://xyz.webuntis.com/", UntisQrProblem.NotACode)]
        [InlineData("untis://other?url=xyz.webuntis.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.NotACode)]
        [InlineData("untis://setschool?url=http://xyz.webuntis.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.Insecure)]
        [InlineData("untis://setschool?url=example.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?url=webuntis.com.example.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?url=example.com/.webuntis.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?url=xyz.webuntis.com%40example.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?url=xyz.webuntis.com:8443&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?url=evilwebuntis.com&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?url=192.0.2.7&school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.ForeignHost)]
        [InlineData("untis://setschool?school=s&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.Missing)]
        [InlineData("untis://setschool?url=xyz.webuntis.com&user=u&key=JBSWY3DPEHPK3PXP", UntisQrProblem.Missing)]
        [InlineData("untis://setschool?url=xyz.webuntis.com&school=s&key=JBSWY3DPEHPK3PXP", UntisQrProblem.Missing)]
        [InlineData("untis://setschool?url=xyz.webuntis.com&school=s&user=u", UntisQrProblem.Missing)]
        [InlineData("untis://setschool?url=xyz.webuntis.com&school=s&user=u&key=not-base32!", UntisQrProblem.BadKey)]
        [InlineData("untis://setschool?url=xyz.webuntis.com&school=s&user=u&key=JBSWY3DP", UntisQrProblem.BadKey)]
        public void Anything_else_is_refused(string? text, UntisQrProblem expected)
        {
            Assert.Null(UntisAccount.TryParse(text, out var problem));
            Assert.Equal(expected, problem);
        }

        // RFC 6238, appendix B, SHA-1: the last six of the eight digits.
        [Theory]
        [InlineData(59L, 287082)]
        [InlineData(1111111109L, 81804)]
        [InlineData(1111111111L, 50471)]
        [InlineData(1234567890L, 5924)]
        [InlineData(2000000000L, 279037)]
        [InlineData(20000000000L, 353130)]
        public void The_one_time_code_is_that_of_RFC_6238(long seconds, int expected) =>
            Assert.Equal(expected, UntisClient.Otp(Encoding.ASCII.GetBytes("12345678901234567890"), DateTimeOffset.FromUnixTimeSeconds(seconds)));

        private static UntisAccount Anna => UntisAccount.TryParse(FakeUntisServer.Qr("anna"), out _)!;

        private static (FakeUntisServer Server, UntisClient Client, ManualClock Clock) Stand(params DateOnly[] days)
        {
            var server = new FakeUntisServer();
            server.Accounts["anna"] = new FakeUntisServer.Account { Days = [.. days] };
            var clock = new ManualClock(new DateTimeOffset(2027, 1, 11, 6, 30, 0, TimeSpan.Zero));
            return (server, new UntisClient(new HttpClient(server), clock), clock);
        }

        private sealed class ManualClock(DateTimeOffset now) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => now;
        }

        [Fact]
        public async Task A_call_carries_the_user_a_one_time_code_and_the_time_and_no_password()
        {
            var (server, client, clock) = Stand(new DateOnly(2027, 1, 13));

            var user = await client.UserDataAsync(Anna, default);
            var timetable = await client.TimetableAsync(Anna, user.Element, new DateOnly(2027, 1, 4), new DateOnly(2027, 2, 8), default);

            Assert.Equal(new UntisElement(77, "STUDENT"), user.Element);
            Assert.Single(timetable.Periods);
            var call = server.Calls[1];
            Assert.Equal("https://stand-in.webuntis.com/WebUntis/jsonrpc_intern.do?m=getTimetable2017&school=Test%20School", call.Url.AbsoluteUri);
            var auth = call.Parameters.GetProperty("auth");
            Assert.Equal("anna", auth.GetProperty("user").GetString());
            Assert.Equal(clock.GetUtcNow().ToUnixTimeMilliseconds(), auth.GetProperty("clientTime").GetInt64());
            Assert.Equal(UntisClient.Otp(Base32.Decode(FakeUntisServer.Key), clock.GetUtcNow()), auth.GetProperty("otp").GetInt32());
            Assert.Equal(("STUDENT", 77L, "2027-01-04", "2027-02-08"),
                (call.Parameters.GetProperty("type").GetString(), call.Parameters.GetProperty("id").GetInt64(), call.Parameters.GetProperty("startDate").GetString(), call.Parameters.GetProperty("endDate").GetString()));
            Assert.DoesNotContain("password", call.Body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(FakeUntisServer.Key, call.Body + call.Url, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(-8504, 0, UntisFailure.KeyRefused)]
        [InlineData(-8521, 0, UntisFailure.KeyRefused)]
        [InlineData(-8500, 0, UntisFailure.SchoolUnknown)]
        [InlineData(-8509, 0, UntisFailure.NoRight)]
        [InlineData(-8524, 0, UntisFailure.ClockWrong)]
        [InlineData(-8998, 0, UntisFailure.Unreadable)]
        [InlineData(0, 503, UntisFailure.Unreachable)]
        public async Task A_refusal_has_its_own_word_and_the_services_text_is_not_kept(int error, int status, UntisFailure expected)
        {
            var (server, client, _) = Stand();
            server.Accounts["anna"].Error = error;
            server.Status = status;

            var failure = await Assert.ThrowsAsync<UntisException>(() => client.UserDataAsync(Anna, default));

            Assert.Equal(expected, failure.Failure);
            Assert.DoesNotContain("anna", failure.ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task An_account_of_another_host_is_never_called_whatever_its_row_says()
        {
            var (server, client, _) = Stand();

            await Assert.ThrowsAsync<UntisException>(() => client.UserDataAsync(new UntisAccount("example.com", "s", "anna", FakeUntisServer.Key), default));

            Assert.Empty(server.Calls);
        }

        [Fact]
        public async Task The_guard_refuses_an_address_inside_the_own_network()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new HttpClient(UntisClient.CreateHandler());

            var failure = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/")));

            Assert.Contains("not allowed", failure.ToString(), StringComparison.Ordinal);
            Assert.False(listener.Pending());
        }

        private static UntisPeriod Period(long id, int hour, string[] states, long[]? replacedRooms = null, bool otherReplaced = false, string? substitution = null, bool exam = false) =>
            new(id, new DateTime(2027, 1, 13, hour, 0, 0), new DateTime(2027, 1, 13, hour, 45, 0), [1], [2], replacedRooms ?? [], otherReplaced, states, substitution, null, null, exam, null);

        [Fact]
        public void A_period_becomes_a_lesson_with_its_state()
        {
            var names = new UntisNames(new() { [1] = new("M", "Mathematik") }, new() { [2] = new("R2", "Raum 2"), [3] = new("R3", "Raum 3") });

            var events = UntisEvents.From(
            [
                Period(1, 8, ["REGULAR"]), Period(2, 9, ["CANCELLED"], otherReplaced: true), Period(3, 10, ["IRREGULAR"], replacedRooms: [3]), Period(4, 11, ["IRREGULAR"], otherReplaced: true, substitution: "Aufgaben im Raum"),
                Period(5, 12, ["IRREGULAR"]), Period(6, 13, ["REGULAR"], exam: true), Period(7, 14, ["BREAK_SUPERVISION"]),
            ], names, Berlin);

            Assert.Equal(["Mathematik", "Mathematik", "Mathematik", "Mathematik", "Mathematik", "Klassenarbeit Mathematik"], events.Select(item => item.Summary));
            Assert.Equal([false, true, false, false, false, false], events.Select(item => item.Cancelled));
            Assert.Equal([null, null, UntisEvents.RoomChanged, UntisEvents.Substituted, UntisEvents.Extra, null], events.Select(item => item.Change));
            Assert.Equal(("M", "R2", "Raum 2"), (events[0].Code, events[0].Location, events[0].RoomName));
            Assert.Equal("Raum geändert (statt R3)", events[2].Description);
            Assert.Equal("Vertretung · Aufgaben im Raum", events[3].Description);
            Assert.Equal("Zusätzliche Stunde", events[4].Description);
            Assert.Equal(new DateTimeOffset(2027, 1, 13, 8, 0, 0, TimeSpan.FromHours(1)), events[0].Start);
            Assert.True(Timetable.IsExam(new StoredEvent("x", events[5].Start, events[5].End, events[5].Summary, null, null, false, false)));
        }

        private static DateTimeOffset At(int year, int month, int day, int hour, int minute, int offset = 1) => new(year, month, day, hour, minute, 0, TimeSpan.FromHours(offset));

        private static HashSet<DateOnly> WednesdayToFriday(params DateOnly[] mondays) =>
            [.. mondays.SelectMany(monday => new[] { monday.AddDays(2), monday.AddDays(3), monday.AddDays(4) })];

        private static List<(DateTimeOffset At, FetchKind Kind)> Plan(HashSet<DateOnly> days, DateTimeOffset from, DateTimeOffset until, DateTimeOffset? last = null, TimeSpan shift = default)
        {
            var found = new List<(DateTimeOffset, FetchKind)>();
            var after = from;
            while (UntisPlan.Next(after, days, last, shift, Berlin) is var next && next.At < until)
            {
                found.Add(next);
                after = next.At;
                last = next.At;
            }

            return found;
        }

        [Fact]
        public void Three_school_days_from_Wednesday_to_Friday_are_eighteen_requests_a_week()
        {
            var days = WednesdayToFriday(new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 18));

            var week = Plan(days, At(2027, 1, 11, 0, 0), At(2027, 1, 18, 0, 0), last: At(2027, 1, 10, 20, 0), shift: TimeSpan.FromMinutes(7));

            Assert.Equal(
            [
                (At(2027, 1, 12, 19, 37), FetchKind.All), (At(2027, 1, 13, 6, 37), FetchKind.Morning), (At(2027, 1, 13, 19, 37), FetchKind.All),
                (At(2027, 1, 14, 6, 37), FetchKind.Morning), (At(2027, 1, 14, 19, 37), FetchKind.All), (At(2027, 1, 15, 6, 37), FetchKind.Morning),
            ], week);
            Assert.Equal(18, week.Sum(item => item.Kind switch { FetchKind.All => 4, FetchKind.Morning => 2, _ => 1 }));
        }

        [Fact]
        public void In_the_holidays_the_timetable_is_asked_once_a_week_and_the_evening_before_school_starts_again_everything()
        {
            // the last school day is Friday 18 December, the first Monday 11 January
            var days = new HashSet<DateOnly> { new(2026, 12, 18), new(2027, 1, 11) };

            var found = Plan(days, At(2026, 12, 18, 7, 0), At(2027, 1, 11, 7, 0), last: At(2026, 12, 18, 6, 30));

            Assert.Equal(
            [
                (At(2026, 12, 25, 19, 30), FetchKind.Week), (At(2027, 1, 1, 19, 30), FetchKind.Week), (At(2027, 1, 10, 19, 30), FetchKind.All), (At(2027, 1, 11, 6, 30), FetchKind.Morning),
            ], found);
        }

        [Fact]
        public void The_times_are_the_schools_clock_over_a_change_of_summer_time()
        {
            var spring = Plan([new(2027, 3, 26), new(2027, 3, 29)], At(2027, 3, 27, 12, 0), At(2027, 3, 29, 12, 0, 2), last: At(2027, 3, 26, 6, 30));
            Assert.Equal([(At(2027, 3, 28, 19, 30, 2), FetchKind.All), (At(2027, 3, 29, 6, 30, 2), FetchKind.Morning)], spring);

            var autumn = Plan([new(2026, 10, 23), new(2026, 10, 26)], At(2026, 10, 24, 12, 0, 2), At(2026, 10, 26, 12, 0), last: At(2026, 10, 23, 6, 30, 2));
            Assert.Equal([(At(2026, 10, 25, 19, 30), FetchKind.All), (At(2026, 10, 26, 6, 30), FetchKind.Morning)], autumn);
        }

        [Fact]
        public void Without_any_fetch_yet_and_without_school_days_there_is_still_a_next_time()
        {
            var next = UntisPlan.Next(At(2027, 1, 11, 20, 0), new HashSet<DateOnly>(), null, default, Berlin);
            Assert.Equal((At(2027, 1, 12, 19, 30), FetchKind.Week), next);
        }

        [Fact]
        public void After_a_failure_it_is_tried_after_15_30_and_60_minutes_and_then_only_at_the_planned_times()
        {
            var now = At(2027, 1, 12, 19, 30);
            var planned = (At(2027, 1, 13, 6, 30), FetchKind.Morning);

            Assert.Equal((now.AddMinutes(15), FetchKind.All), UntisPlan.AfterFailure(1, FetchKind.All, now, planned));
            Assert.Equal((now.AddMinutes(30), FetchKind.All), UntisPlan.AfterFailure(2, FetchKind.All, now, planned));
            Assert.Equal((now.AddMinutes(60), FetchKind.All), UntisPlan.AfterFailure(3, FetchKind.All, now, planned));
            Assert.Equal(planned, UntisPlan.AfterFailure(4, FetchKind.All, now, planned));
            Assert.Equal(planned, UntisPlan.AfterFailure(9, FetchKind.All, now, planned));
            // a planned time that comes first is taken
            var soon = (now.AddMinutes(10), FetchKind.Morning);
            Assert.Equal(soon, UntisPlan.AfterFailure(1, FetchKind.All, now, soon));
        }
    }
}
