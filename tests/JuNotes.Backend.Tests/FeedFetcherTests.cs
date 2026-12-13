using System.Net;
using JuNotes.Backend.School;

namespace JuNotes.Backend.Tests
{
    public class FeedFetcherTests
    {
        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
        }

        private static FeedFetcher Fetcher(Func<HttpRequestMessage, HttpResponseMessage> respond) => new(new HttpClient(new Handler(respond)));

        [Fact]
        public void Webcal_is_read_as_https()
            => Assert.Equal("https://u.example/cal.ics", FeedFetcher.Normalize("webcal://u.example/cal.ics").ToString());

        [Fact]
        public void Https_is_accepted() => Assert.Equal("https://u.example/a", FeedFetcher.Normalize(" https://u.example/a ").ToString());

        [Theory]
        [InlineData("http://x.example/a")]
        [InlineData("HTTP://x.example/a")]
        [InlineData("ftp://x.example/a")]
        [InlineData("file:///etc/passwd")]
        [InlineData("not a url")]
        [InlineData("")]
        public void Other_addresses_are_refused(string url) => Assert.Throws<FeedFetchException>(() => FeedFetcher.Normalize(url));

        [Fact]
        public async Task The_body_comes_back_as_text()
        {
            var text = await Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("BEGIN:VCALENDAR") }).GetStringAsync("https://u.example/c.ics", CancellationToken.None);

            Assert.Equal("BEGIN:VCALENDAR", text);
        }

        [Fact]
        public async Task A_utf8_byte_order_mark_is_dropped()
        {
            var body = new byte[] { 0xEF, 0xBB, 0xBF }.Concat("BEGIN:VCALENDAR"u8.ToArray()).ToArray();

            var text = await Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }).GetStringAsync("https://u.example/c.ics", CancellationToken.None);

            Assert.Equal("BEGIN:VCALENDAR", text);
        }

        [Fact]
        public async Task An_error_status_is_explained()
        {
            var error = await Assert.ThrowsAsync<FeedFetchException>(() => Fetcher(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)).GetStringAsync("https://u.example/c.ics", CancellationToken.None));

            Assert.Contains("403", error.Message);
        }

        [Fact]
        public async Task An_answer_over_five_megabytes_is_refused()
        {
            var big = new string('x', FeedFetcher.MaxBytes + 10);

            await Assert.ThrowsAsync<FeedFetchException>(() => Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(big) }).GetStringAsync("https://u.example/c.ics", CancellationToken.None));
        }

        [Fact]
        public async Task A_network_failure_is_a_fetch_failure()
        {
            var failing = new FeedFetcher(new HttpClient(new Handler(_ => throw new HttpRequestException("no route"))));

            var error = await Assert.ThrowsAsync<FeedFetchException>(() => failing.GetStringAsync("https://u.example/c.ics", CancellationToken.None));

            Assert.Equal("The server could not be reached.", error.Message);
            Assert.DoesNotContain("no route", error.Message);
            Assert.Equal("no route", error.InnerException?.Message);
        }

        [Fact]
        public async Task The_text_uses_the_charset_of_the_answer()
        {
            var content = new ByteArrayContent(System.Text.Encoding.Latin1.GetBytes("SUMMARY:Pausenhof Schüler"));
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/calendar") { CharSet = "iso-8859-1" };

            var text = await Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }).GetStringAsync("https://u.example/c.ics", CancellationToken.None);

            Assert.Equal("SUMMARY:Pausenhof Schüler", text);
        }

        [Fact]
        public void An_unknown_charset_is_read_as_utf8() => Assert.Equal("Schüler", FeedFetcher.Decode("Schüler"u8.ToArray(), "no-such-charset"));

        [Fact]
        public async Task The_bytes_come_back_untouched()
        {
            var body = new byte[] { 0xFF, 0xFE, 0x3C, 0x00 };

            Assert.Equal(body, await Fetcher(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }).GetBytesAsync("https://u.example/f.xml", CancellationToken.None));
        }

        [Theory]
        [InlineData("127.0.0.1", false)]
        [InlineData("169.254.169.254", false)]
        [InlineData("10.1.2.3", false)]
        [InlineData("172.16.0.1", false)]
        [InlineData("192.168.1.1", false)]
        [InlineData("100.64.0.1", false)]
        [InlineData("::1", false)]
        [InlineData("fd00::1", false)]
        [InlineData("::ffff:10.0.0.1", false)]
        [InlineData("203.0.113.5", true)]
        public void The_guard_refuses_inner_addresses(string address, bool allowed)
            => Assert.Equal(allowed, JuNotes.Backend.Infrastructure.OutboundGuard.Allowed(IPAddress.Parse(address)));

        [Theory]
        [InlineData("127.0.0.1")]
        [InlineData("169.254.169.254")]
        [InlineData("10.0.0.5")]
        public async Task A_feed_that_resolves_to_an_inner_address_is_refused_at_connect_time(string address)
        {
            // A real connection through the guarded handler: the host is a literal inner address, so the check on the resolved address must stop it.
            using var client = new HttpClient(JuNotes.Backend.Infrastructure.OutboundGuard.CreateHandler(allowInternal: false));
            var error = await Assert.ThrowsAsync<FeedFetchException>(() => new FeedFetcher(client).GetStringAsync($"https://{address}:9/c.ics", CancellationToken.None));

            Assert.Equal("The server could not be reached.", error.Message);
            Assert.Contains("not allowed", error.InnerException?.Message);
        }

        [Fact]
        public async Task A_redirect_is_refused_with_a_fixed_text()
        {
            var error = await Assert.ThrowsAsync<FeedFetchException>(() => Fetcher(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Found);
                response.Headers.Location = new Uri("https://10.0.0.1/x");
                return response;
            }).GetStringAsync("https://u.example/c.ics", CancellationToken.None));

            Assert.DoesNotContain("10.0.0.1", error.Message);
            Assert.Contains("redirect", error.Message);
        }

        [Fact]
        public void The_school_clients_do_not_follow_redirects()
            => Assert.False(JuNotes.Backend.Infrastructure.OutboundGuard.CreateHandler(allowInternal: false).AllowAutoRedirect);
    }
}
