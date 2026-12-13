using System.Text.Json;
using Base.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace JuNotes.Backend.Tests
{
    // A stand-in for the AI gateway of the hub (POST /api/ai/v1/chat), a real server on 127.0.0.1. It records every call and answers as the test says.
    internal sealed class StubHub : IAsyncDisposable
    {
        public sealed record Call(string Model, int MaxTokens, string System, string User, string? Person, string? Authorization);

        private readonly WebApplication _app;
        private readonly List<Call> _calls = [];

        public string Url { get; private set; } = "";

        // What the hub answers: the status and the body. The default is a usable quiz.
        public Func<Call, Task<(int Status, string Body)>> Respond { get; set; } = _ => Task.FromResult((200, Text("""{"questions":[{"question":"Was ist ein Nenner?","answer":"Der untere Teil","hint":null}]}""")));

        // Calls that were cancelled by the caller while the hub still answered.
        public int Cancelled;

        public IReadOnlyList<Call> Calls { get { lock (_calls) { return [.. _calls]; } } }

        // The hub's answer carrying the model's text.
        public static string Text(string text) => JsonSerializer.Serialize(new { text });

        public static string Error(string code, string? resetsAt = null) => JsonSerializer.Serialize(new { error = new { code, resetsAt } });

        private StubHub(WebApplication app) => _app = app;

        public static async Task<StubHub> StartAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            var app = builder.Build();
            var hub = new StubHub(app);
            app.MapPost("/api/ai/v1/chat", async (HttpContext context) =>
            {
                using var document = await JsonDocument.ParseAsync(context.Request.Body);
                var root = document.RootElement;
                var messages = root.GetProperty("messages").EnumerateArray().ToList();
                var call = new Call(
                    root.GetProperty("model").GetString() ?? "",
                    root.GetProperty("maxTokens").GetInt32(),
                    string.Join("\n", messages.Where(m => m.GetProperty("role").GetString() == "system").Select(m => m.GetProperty("content").GetString())),
                    string.Join("\n", messages.Where(m => m.GetProperty("role").GetString() == "user").Select(m => m.GetProperty("content").GetString())),
                    context.Request.Headers.TryGetValue("X-AI-Person", out var person) ? person.ToString() : null,
                    context.Request.Headers.Authorization.ToString());
                lock (hub._calls)
                {
                    hub._calls.Add(call);
                }

                try
                {
                    var (status, body) = await hub.Respond(call).WaitAsync(context.RequestAborted);
                    context.Response.StatusCode = status;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(body, context.RequestAborted);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref hub.Cancelled);
                }
            });
            await app.StartAsync();
            hub.Url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return hub;
        }

        // Makes this the AI connection of the host, as the connections page does.
        public Task ConnectAsync(AdminHost host) => host.Services.GetRequiredService<HubKeyStore>().SaveAiAsync(Url, null, "stub-key-for-the-tests");

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
