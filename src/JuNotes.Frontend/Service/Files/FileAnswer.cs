using Base.Core;
using Base.Service;
using Base.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Frontend.Files
{
    // STOPGAP for base file answer (C-14, BASE-MOVE.md): the one way this app answers bytes (a file, a page picture, a ZIP) to a person who is signed in. The base has no such part
    // yet: its service endpoints answer JSON only, a path outside every door is not guarded in 1.x, and the base's own file maps (the kit's files, the icons) are public. The base chief
    // answered (4 Dec) that it comes into base dev; this file is the shape to start from, and it goes when the base's part arrives (the allow list entries of EndpointListTests with it).
    //
    // What it does for every address mapped through MapFile, before the caller's code sees a request:
    //   1. the session is read by the base's own RequestScope (the cookie, the renewal of the cookie, AUTH-12 behind it): no session is 401, never a redirect;
    //   2. the permission is asked of the base's table (scope.Allows): not allowed is 403;
    //   3. the read connection of the request goes back to the pool (a ZIP takes minutes);
    //   4. only now the caller's reader runs. THE OWNER CHECK IS THE READER'S: it is given the person and answers a file of somebody else exactly like one that is not there
    //      (an Error.NotFound), so a person cannot tell the two apart. This part never looks at an id.
    // And on the way out, for every answer (also a refusal): the content type only from the allow list (Types), X-Content-Type-Options: nosniff, a strict Content-Security-Policy
    // (default-src 'none'; a picture of a page also gets no script and nothing but data: pictures), Cache-Control: private, no-store (private notes are never kept by a browser or a proxy),
    // and Content-Disposition with a name this file made from characters of a short safe set (never the name a person or a notebook chose).
    internal sealed class FileBody(Stream stream, string contentType, string name, bool attachment = false, bool ranges = false, Action? release = null) : IAsyncDisposable
    {
        public Stream Stream { get; } = stream;

        public string ContentType { get; } = contentType;

        // The name the person's browser offers; it is cleaned again by SafeName on the way out, so a caller cannot get a header injection or a path into it.
        public string Name { get; } = name;

        public bool Attachment { get; } = attachment;

        // Whether a Range request may be answered (a PDF viewer asks for pieces). Not for a ZIP made for this request.
        public bool Ranges { get; } = ranges;

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Stream.DisposeAsync();
            }
            finally
            {
                release?.Invoke();
            }
        }
    }

    // What a reader is given: the request, the person who asked (the base's caller, already checked for the session and the permission) and the abort token.
    internal sealed record FileCall(HttpContext Http, Caller Caller, CancellationToken Ct)
    {
        public Guid UserId => Caller.UserId;

        public T Get<T>() where T : notnull => Http.RequestServices.GetRequiredService<T>();

        // The value of a route like "{id:guid}": the route constraint already made sure it is a Guid.
        public Guid Id(string name = "id") => Guid.Parse((string)Http.Request.RouteValues[name]!);
    }

    internal static class FileAnswer
    {
        // The allow list of what this app ever answers as a file: the type and the one extension its name gets. Nothing else leaves (a file whose type is not here is a 404).
        public static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["image/jpeg"] = "jpg",
            ["image/png"] = "png",
            ["application/pdf"] = "pdf",
            ["image/svg+xml"] = "svg",
            ["application/zip"] = "zip",
        };

        // A file may be shown on no page of anybody else, framed or not; it loads nothing and reads nothing. frame-ancestors 'none' goes with the X-Frame-Options of the base.
        public const string Csp = "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

        // The picture of a page: no script, no outside address (the pictures on it are inside it as data: addresses, see PagePicture), the text boxes' own style attribute, and a
        // sandbox, so a browser that opens the SVG as a document gives it no origin.
        public const string SvgCsp = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; sandbox";

        public const string Cache = "private, no-store";

        public const string Nosniff = "nosniff";

        public static string PolicyFor(string contentType) => contentType == "image/svg+xml" ? SvgCsp : Csp;

        // A name for a download: letters, digits, dot, dash and underscore only, no leading dot, at most 80 characters, and the extension of the type (a name's own extension never
        // decides what a file is). An empty name becomes the fallback.
        public static string SafeName(string? name, string fallback, string extension)
        {
            var stem = name ?? string.Empty;
            var dot = stem.LastIndexOf('.');
            if (dot > 0)
            {
                stem = stem[..dot];
            }

            var clean = new char[Math.Min(stem.Length, 80)];
            var length = 0;
            foreach (var c in stem.Take(clean.Length))
            {
                var keep = char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.';
                var next = keep ? c : '-';
                if (next == '-' && (length == 0 || clean[length - 1] == '-'))
                {
                    continue;
                }

                if (next == '.' && (length == 0 || clean[length - 1] is '.' or '-'))
                {
                    continue;
                }

                clean[length++] = next;
            }

            var text = new string(clean, 0, length).TrimEnd('-', '.');
            return (text.Length == 0 ? fallback : text) + "." + extension;
        }

        public static string Disposition(bool attachment, string safeName) => (attachment ? "attachment" : "inline") + "; filename=\"" + safeName + "\"";

        // What every answer carries, a refusal too: nothing of a refusal may be sniffed, framed or kept.
        public static void Strict(HttpResponse response)
        {
            var headers = response.Headers;
            headers.XContentTypeOptions = Nosniff;
            headers.ContentSecurityPolicy = Csp;
            headers.CacheControl = Cache;
            // set here, not left to the base: the base leaves it out in an app that may be embedded, and a file is never framed (base chief, 5 Dec)
            headers.XFrameOptions = "DENY";
        }

        // The headers of a good answer. False when the type is not on the allow list: nothing is written and the caller answers 404.
        public static bool Apply(HttpResponse response, FileBody body)
        {
            if (!Types.TryGetValue(body.ContentType, out var extension))
            {
                return false;
            }

            Strict(response);
            response.Headers.ContentSecurityPolicy = PolicyFor(body.ContentType);
            response.Headers.ContentDisposition = Disposition(body.Attachment, SafeName(body.Name, "file", extension));
            return true;
        }

        // Maps GET path. The reader answers the file or an Error (NotFound for what is not the person's or not there, TooMany, TooLarge). The session and the permission are checked here first.
        public static IEndpointRouteBuilder MapFile(this IEndpointRouteBuilder app, string pattern, string permission, Func<FileCall, ValueTask<Result<FileBody>>> read)
        {
            app.MapGet(pattern, ctx => HandleAsync(ctx, permission, read)).ExcludeFromDescription();
            return app;
        }

        private static async Task HandleAsync(HttpContext ctx, string permission, Func<FileCall, ValueTask<Result<FileBody>>> read)
        {
            Strict(ctx.Response);
            var ct = ctx.RequestAborted;
            var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
            scope.Enter();
            scope.SetClient(ctx.RequestServices.GetService<IClientReader>()?.Read(ctx)
                ?? new ClientInfo(ctx.Connection.RemoteIpAddress?.ToString() ?? "?", ctx.Request.Headers.UserAgent.ToString(), ClientInfo.Plain(ctx.Connection.RemoteIpAddress)));

            var app = ctx.RequestServices.GetRequiredService<AppId>();
            // the session of a window of the desk counts too, and a renewed one goes back to the browser (as in the base's own doors)
            var cookie = Cookies.ReadSession(app, ctx.Request);
            var caller = await scope.ResolveCallerAsync(cookie.Value, ct);
            if (scope.NewSessionToken is { } fresh) Cookies.WriteSession(ctx.Response, ctx.Request, app, fresh, cookie.Framed);

            if (caller is null)
            {
                await HttpErrors.WriteAsync(ctx, Error.Unauthorized());
                return;
            }

            if (!scope.Allows(permission))
            {
                await HttpErrors.WriteAsync(ctx, Error.Forbidden());
                return;
            }

            // A ZIP is written for minutes: the connection the caller's lookup used goes back to the pool now (PERF-02), as a stream of the base does.
            await scope.Sql.ReleaseAsync();

            var result = await read(new FileCall(ctx, caller, ct));
            if (!result.Ok)
            {
                await HttpErrors.WriteAsync(ctx, result.Error!);
                return;
            }

            await using var body = result.Value;
            if (!Apply(ctx.Response, body))
            {
                await HttpErrors.WriteAsync(ctx, Error.NotFound());
                return;
            }

            await Results.Stream(body.Stream, body.ContentType, enableRangeProcessing: body.Ranges).ExecuteAsync(ctx);
        }
    }
}
