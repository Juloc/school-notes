using System.Net;
using Base.Core;
using Base.Data;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend;
using JuNotes.Frontend.Files;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace JuNotes.Backend.Tests
{
    // The file answer (BASE-MOVE.md, slice 4): the stopgap for the base's part that answers bytes to a signed-in person. These tests need no database: the names and headers are pure, and
    // the guard runs on a small host with the base's own RequestScope and a fake reader of sessions.
    public class FileAnswerTests
    {
        private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

        // ---------- the name of a download ----------

        [Theory]
        [InlineData("asset-0123.jpg", "asset-0123.png")]
        [InlineData("../../Etc/passwd\r\nX: y.png", "Etc-passwd-X-y.png")]
        [InlineData("..", "file.png")]
        [InlineData("", "file.png")]
        [InlineData(null, "file.png")]
        [InlineData(".hidden.png", "hidden.png")]
        [InlineData("a\"b;c=d.png", "a-b-c-d.png")]
        [InlineData("Brüche – Übung.png", "Br-che-bung.png")]
        public void A_name_has_only_safe_characters_and_the_extension_of_the_type(string? name, string expected)
        {
            Assert.Equal(expected, FileAnswer.SafeName(name, "file", "png"));
        }

        [Fact]
        public void A_long_name_is_cut_and_never_has_a_second_dot_or_a_path()
        {
            var name = FileAnswer.SafeName(new string('a', 500) + ".png", "file", "pdf");

            Assert.Equal(80 + ".pdf".Length, name.Length);
            Assert.EndsWith(".pdf", name, StringComparison.Ordinal);
            Assert.Equal(1, name.Count(c => c == '.'));
        }

        [Fact]
        public void The_disposition_says_inline_or_attachment_with_the_quoted_name_and_nothing_more()
        {
            Assert.Equal("inline; filename=\"a.png\"", FileAnswer.Disposition(false, "a.png"));
            Assert.Equal("attachment; filename=\"school-notes-2026-12-05.zip\"", FileAnswer.Disposition(true, "school-notes-2026-12-05.zip"));
        }

        // ---------- the headers, exact ----------

        [Theory]
        [InlineData("image/jpeg", "jpg", "inline", "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")]
        [InlineData("image/png", "png", "inline", "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")]
        [InlineData("application/pdf", "pdf", "inline", "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")]
        [InlineData("image/svg+xml", "svg", "inline", "default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; sandbox")]
        [InlineData("application/zip", "zip", "attachment", "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")]
        public void Every_type_of_the_allow_list_gets_exactly_these_headers(string type, string extension, string kind, string csp)
        {
            var context = new DefaultHttpContext();
            context.Response.Headers.ContentSecurityPolicy = "the base's own policy, to be replaced";

            Assert.True(FileAnswer.Apply(context.Response, new FileBody(new MemoryStream(), type, "x y/z", attachment: kind == "attachment")));

            var headers = context.Response.Headers;
            Assert.Equal("nosniff", headers.XContentTypeOptions.ToString());
            Assert.Equal(csp, headers.ContentSecurityPolicy.ToString());
            Assert.Equal("private, no-store", headers.CacheControl.ToString());
            Assert.Equal($"{kind}; filename=\"x-y-z.{extension}\"", headers.ContentDisposition.ToString());
        }

        [Theory]
        [InlineData("text/html")]
        [InlineData("application/octet-stream")]
        [InlineData("image/svg+xml; charset=utf-8")]
        [InlineData("IMAGE/PNG")]
        [InlineData("")]
        public void A_type_that_is_not_on_the_allow_list_is_not_answered(string type)
        {
            var context = new DefaultHttpContext();

            Assert.False(FileAnswer.Apply(context.Response, new FileBody(new MemoryStream(), type, "x")));
            Assert.False(context.Response.Headers.ContainsKey("Content-Disposition"));
        }

        [Fact]
        public void The_allow_list_is_exactly_the_five_types()
        {
            Assert.Equal(["application/pdf", "application/zip", "image/jpeg", "image/png", "image/svg+xml"], FileAnswer.Types.Keys.Order(StringComparer.Ordinal).ToArray());
        }

        // ---------- the guard: the session and the permission come first ----------

        private sealed class Sessions : ICallerReader, ISessionGate
        {
            public static readonly Guid Person = Guid.Parse("60000000-0000-0000-0000-000000000001");

            public ValueTask<CallerRead> ReadAsync(SqlScope sql, string sessionToken, bool renew, CancellationToken ct)
            {
                Caller Of(string role) => new(Person, role, "ada", "en", "auto", null, Guid.NewGuid(), "form", false);
                return ValueTask.FromResult(sessionToken switch
                {
                    "member-token" => new CallerRead(Of("member"), null),
                    "kid-token" => new CallerRead(Of("kid"), null),
                    "old-token" => new CallerRead(Of("member"), "renewed-token"),
                    _ => new CallerRead(null, null),
                });
            }

            public ValueTask<bool> HoldsAsync(SqlTx tx, Caller caller, CancellationToken ct) => ValueTask.FromResult(true);

            public ValueTask<bool> SpendProofAsync(SqlTx tx, Caller caller, CancellationToken ct) => ValueTask.FromResult(true);

            public ValueTask RecordPressAsync(SqlTx? tx, Caller caller, string? ip, CancellationToken ct) => ValueTask.CompletedTask;
        }

        private sealed class GuardHost : IAsyncDisposable
        {
            private readonly WebApplication _app;

            public int Reads { get; private set; }

            public Func<FileCall, Result<FileBody>> Answer { get; set; } = _ => new FileBody(new MemoryStream(Png), "image/png", "x");

            public HttpClient Client { get; }

            private GuardHost(WebApplication app)
            {
                _app = app;
                Client = app.GetTestClient();
            }

            public static async Task<GuardHost> StartAsync(Func<GuardHost, Func<FileCall, Result<FileBody>>>? answer = null)
            {
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseTestServer();
                var sessions = new Sessions();
                // A data source that is never opened: the fake reader of sessions asks it nothing.
                var unused = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=none;Timeout=1");
                builder.Services.AddSingleton(new AppId("notes"));
                builder.Services.AddScoped(_ => new RequestScope(new DataSources(unused, unused), sessions, sessions, new Permissions(new Dictionary<string, string[]> { ["member"] = [Perm.Read], ["kid"] = [] })));
                var app = builder.Build();
                GuardHost? host = null;
                app.MapFile("/files/test/{id:guid}", Perm.Read, call =>
                {
                    host!.Reads++;
                    return ValueTask.FromResult(host.Answer(call));
                });
                await app.StartAsync();
                host = new GuardHost(app);
                if (answer is not null)
                {
                    host.Answer = answer(host);
                }

                return host;
            }

            public async Task<HttpResponseMessage> GetAsync(string? token, string path = "/files/test/00000000-0000-0000-0000-000000000009")
            {
                var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (token is not null)
                {
                    request.Headers.Add("Cookie", "notes_sid=" + token);
                }

                return await Client.SendAsync(request);
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _app.DisposeAsync();
            }
        }

        private static void AssertStrict(HttpResponseMessage response)
        {
            Assert.Equal("nosniff", string.Join(',', response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal(FileAnswer.Csp, string.Join(',', response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("private, no-store", string.Join(',', response.Headers.NonValidated["Cache-Control"]));
            Assert.Equal("DENY", string.Join(',', response.Headers.GetValues("X-Frame-Options")));
        }

        [Fact]
        public async Task A_signed_out_request_is_refused_before_any_reader_runs_and_without_a_redirect()
        {
            await using var host = await GuardHost.StartAsync();

            foreach (var token in new string?[] { null, "no-such-session", string.Empty })
            {
                var response = await host.GetAsync(token);

                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                AssertStrict(response);
                Assert.DoesNotContain("PNG", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }

            Assert.Equal(0, host.Reads);
        }

        [Fact]
        public async Task A_person_whose_role_lacks_notes_read_is_refused_before_any_reader_runs()
        {
            await using var host = await GuardHost.StartAsync();

            var response = await host.GetAsync("kid-token");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            AssertStrict(response);
            Assert.Equal(0, host.Reads);
        }

        [Fact]
        public async Task A_person_with_notes_read_gets_the_file_with_the_exact_headers_and_a_renewed_cookie_is_passed_on()
        {
            await using var host = await GuardHost.StartAsync();

            var response = await host.GetAsync("old-token");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/png", response.Content.Headers.ContentType!.ToString());
            Assert.Equal("nosniff", string.Join(',', response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal(FileAnswer.Csp, string.Join(',', response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("private, no-store", string.Join(',', response.Headers.NonValidated["Cache-Control"]));
            Assert.Equal("DENY", string.Join(',', response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("inline; filename=\"x.png\"", string.Join(',', response.Content.Headers.GetValues("Content-Disposition")));
            Assert.Equal(Png, await response.Content.ReadAsByteArrayAsync());
            Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("notes_sid=renewed-token", StringComparison.Ordinal) && cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, host.Reads);
        }

        [Fact]
        public async Task A_file_that_is_not_the_persons_is_a_404_like_one_that_is_not_there_with_the_strict_headers()
        {
            await using var host = await GuardHost.StartAsync();
            host.Answer = _ => Error.NotFound();

            var response = await host.GetAsync("member-token");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            AssertStrict(response);
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType!.ToString());
            Assert.False(response.Content.Headers.Contains("Content-Disposition"));
        }

        [Fact]
        public async Task A_reader_that_hands_over_a_type_off_the_list_gets_a_404_and_the_stream_is_closed()
        {
            await using var host = await GuardHost.StartAsync();
            var stream = new MemoryStream(Png);
            host.Answer = _ => new FileBody(stream, "text/html", "x");

            var response = await host.GetAsync("member-token");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.False(stream.CanRead);
            Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        }

        [Fact]
        public async Task The_name_a_reader_chose_never_reaches_the_header_as_it_is()
        {
            await using var host = await GuardHost.StartAsync();
            host.Answer = _ => new FileBody(new MemoryStream(Png), "image/png", "x\"; filename*=UTF-8''evil.html\r\nSet-Cookie: a=b");

            var response = await host.GetAsync("member-token");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("inline; filename=\"x-filename-UTF-8-evil.png\"", string.Join(',', response.Content.Headers.GetValues("Content-Disposition")));
            Assert.DoesNotContain(response.Headers, header => header.Key == "Set-Cookie");
        }

        // ---------- the six addresses are accounted for (the sixth is the face of a notebook for the library: own or shared notebook only, 404 for a foreign or locked one) ----------

        [Fact]
        public void The_six_addresses_are_in_the_allow_list_of_the_endpoint_test_with_a_reason_and_nothing_else_of_the_files_is()
        {
            foreach (var route in FileEndpoints.Routes)
            {
                Assert.True(EndpointListTests.AllowedOutsideTheBase.ContainsKey(route), route + " is mapped by the file answer but not in the allow list");
            }

            Assert.Equal(6, FileEndpoints.Routes.Count);
            Assert.Equal(FileEndpoints.Routes.Order(StringComparer.Ordinal), EndpointListTests.AllowedOutsideTheBase.Keys.Where(key => key.Contains("/files/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        }

        // ---------- the picture of a page loads nothing ----------

        private static async Task<string> EmbedAsync(string svg, PagePicture.OpenPicture open) => await PagePicture.EmbedAsync(SvgAllowList.Clean(svg), open, CancellationToken.None);

        private static readonly Guid Photo = Guid.Parse("70000000-0000-0000-0000-000000000001");
        private static readonly Guid Foreign = Guid.Parse("70000000-0000-0000-0000-000000000002");

        private static string PageWith(params Guid[] pictures) =>
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 595 842\"><g class=\"objects\">"
            + string.Concat(pictures.Select(picture => $"<image href=\"{SvgAllowList.AssetPrefix}{picture}\" x=\"10\" y=\"10\" width=\"100\" height=\"100\"/>"))
            + "</g></svg>";

        [Fact]
        public async Task A_page_picture_holds_its_pictures_as_data_and_the_address_of_none_and_no_script_or_outside_url()
        {
            var markup = await EmbedAsync(PageWith(Photo, Foreign), (asset, _, _) => Task.FromResult(asset == Photo ? ((byte[], string)?)(Png, "image/png") : null));

            Assert.True(PagePicture.LoadsNothing(markup));
            Assert.Contains("href=\"data:image/png;base64," + Convert.ToBase64String(Png) + "\"", markup, StringComparison.Ordinal);
            Assert.DoesNotContain("/api/", markup, StringComparison.Ordinal);
            Assert.DoesNotContain(Foreign.ToString(), markup, StringComparison.Ordinal);
            // the picture of the file that is not there (or not the owner's) is a grey box at its place
            Assert.Contains("<rect fill=\"#eeeeee\" x=\"10\" y=\"10\" width=\"100\" height=\"100\" />", markup, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Only_a_png_or_a_jpeg_is_put_into_a_page_a_pdf_is_a_grey_box()
        {
            var markup = await EmbedAsync(PageWith(Photo), (_, _, _) => Task.FromResult<(byte[], string)?>((Png, "application/pdf")));

            Assert.DoesNotContain("data:", markup, StringComparison.Ordinal);
            Assert.True(PagePicture.LoadsNothing(markup));
        }

        [Fact]
        public async Task Each_picture_is_given_what_is_left_of_the_budget_of_the_page()
        {
            var big = new byte[5 * 1024 * 1024];
            var asked = new List<long>();
            await EmbedAsync(PageWith(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), (_, budget, _) =>
            {
                asked.Add(budget);
                return Task.FromResult<(byte[], string)?>((big, "image/png"));
            });

            Assert.Equal([PagePicture.MaxEmbeddedBytes, PagePicture.MaxEmbeddedBytes - big.Length, PagePicture.MaxEmbeddedBytes - (2 * big.Length)], asked);
        }

        [Fact]
        public async Task The_pictures_of_one_page_are_limited_in_number_and_the_rest_are_grey_boxes()
        {
            var asked = new List<long>();
            var markup = await EmbedAsync(PageWith(Enumerable.Range(0, PagePicture.MaxPictures + 5).Select(_ => Guid.NewGuid()).ToArray()), (_, budget, _) =>
            {
                asked.Add(budget);
                return Task.FromResult<(byte[], string)?>((Png, "image/png"));
            });

            Assert.Equal(PagePicture.MaxPictures, asked.Count);
            Assert.True(asked.All(budget => budget <= PagePicture.MaxEmbeddedBytes));
            Assert.Equal(PagePicture.MaxPictures, markup.Split("data:image/png", StringSplitOptions.None).Length - 1);
            Assert.True(PagePicture.LoadsNothing(markup));
        }

        [Theory]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><image href=\"https://example.com/x.png\"/></svg>")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><a href=\"https://example.com\"><text>x</text></a></svg>")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect style=\"fill:url(https://example.com/a)\"/></svg>")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><image href=\"/api/web/v1/assets/70000000-0000-0000-0000-000000000001\"/></svg>")]
        [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><image href=\"data:image/svg+xml;base64,AAAA\"/></svg>")]
        public void The_check_that_a_picture_loads_nothing_refuses_what_could(string markup)
        {
            Assert.False(PagePicture.LoadsNothing(markup));
        }

        [Fact]
        public async Task What_the_renderer_writes_for_a_page_with_hostile_data_leaves_with_no_script_and_no_address()
        {
            // text from the data (an object's text, a colour) goes through the renderer and the allow list before it is a picture
            var strokes = new[] { new StrokeInfo(Guid.NewGuid(), "pen", "#1d3a8a\" onload=\"x", 2.5, [(20, 20), (80, 90)]) };
            var objects = new[]
            {
                new ObjectInfo(Guid.NewGuid(), "text", 10, 10, 200, 40, 0, "<script>alert(1)</script><img src=\"https://example.com/p.png\">", null, "#ff0000;background:url(https://example.com/a)", 14, 0),
                new ObjectInfo(Guid.NewGuid(), "image", 10, 60, 100, 100, 0, null, Photo, null, 0, 1),
            };
            var drawn = PageRenderer.Svg("pages", "ruled", strokes, objects, SvgAllowList.AssetPrefix);

            var markup = await EmbedAsync(drawn, (_, _, _) => Task.FromResult<(byte[], string)?>((Png, "image/png")));

            Assert.True(PagePicture.LoadsNothing(markup));
            // the hostile text stays text inside the text box (escaped), it is no element and no address
            Assert.DoesNotContain("<img", markup, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<script", markup, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("data:image/png;base64,", markup, StringComparison.Ordinal);
        }
    }
}
