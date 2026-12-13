using System.Net;
using JuNotes.Backend.Ai;
using JuNotes.Backend.Backup;
using JuNotes.Frontend.Admin;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The real host with a throwaway database, and an admin password.
    internal sealed class AdminHost : WebApplicationFactory<Program>
    {
        public const string SetupCode = "test-setup-code";

        // Longer than the least the server accepts (32 characters).
        public const string Token = "token-of-the-tests-0123456789-abcdefghij";

        private readonly TestDatabase _database;
        private readonly (string Url, string Token)? _paperless;

        // The shared token the environment carries (null: none, as on a server where it has been taken out of the environment).
        public string? SharedToken { get; init; } = Token;

        // A stand-in for pg_dump, for tests that only need a backup to be made (the real one must be of the version of the server).
        public string? PgDump { get; init; }

        // Services the test puts in place of the server's own (after the server has registered its own).
        public Action<IServiceCollection>? TestServices { get; init; }

        // Settings beyond the usual ones (the environment of the server).
        public Dictionary<string, string> Settings { get; init; } = [];

        public string BackupDirectory { get; } = Path.Combine(Path.GetTempPath(), "junotes-admin-" + Guid.NewGuid().ToString("N"));

        public AdminHost(TestDatabase database, (string Url, string Token)? paperless = null)
        {
            _database = database;
            _paperless = paperless;
        }

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:JuNotes", _database.ConnectionString);
            builder.UseSetting("Sync:Token", SharedToken ?? string.Empty);
            builder.UseSetting("Backup:Directory", BackupDirectory);
            builder.UseSetting("Backup:BeforeMigration", "false");
            builder.UseSetting("Backup:PgDump", PgDump ?? PostgresTools.PgDump);
            builder.UseSetting("Assets:Directory", Path.Combine(BackupDirectory, "assets"));
            // The base: a fixed key and setup code (made up for the tests) and a folder of its own for the key file.
            builder.UseSetting("BASE_SECRET_KEY", Convert.ToBase64String(new byte[32].Select((_, index) => (byte)(index + 1)).ToArray()));
            builder.UseSetting("BASE_SETUP_CODE", SetupCode);
            builder.UseSetting("BASE_DATA", Path.Combine(BackupDirectory, "base"));

            // A test server has no remote address: a request may name one in X-Test-Remote (set before anything else looks at the connection), so tests can speak as different
            // addresses, with and without a proxy in front.
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestRemote>());
            foreach (var (key, value) in Settings)
            {
                builder.UseSetting(key, value);
            }

            if (TestServices is { } replace)
            {
                Microsoft.AspNetCore.TestHost.WebHostBuilderExtensions.ConfigureTestServices(builder, replace);
            }

            if (_paperless is { } paperless)
            {
                builder.UseSetting("Paperless:BaseUrl", paperless.Url);
                builder.UseSetting("Paperless:Token", paperless.Token);
            }
        }

        private sealed class TestRemote : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use(async (context, continuation) =>
                {
                    if (context.Request.Headers.TryGetValue("X-Test-Remote", out var address) && IPAddress.TryParse(address, out var parsed))
                    {
                        context.Connection.RemoteIpAddress = parsed;
                    }

                    await continuation();
                });
                next(app);
            };
        }

        public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        // A person with a session of the base, made directly in the database (the sign-in itself, with its second factor, is tested in the base). The throwaway
        // names and values exist only in the test database.
        // What to store for the first person who signs in, as their own (the notes of a test).
        public Func<JuNotes.Backend.Data.Sync.SyncOwner, Task>? SeedFor { get; set; }

        public async Task<HttpClient> SignedInAsync(string role = "admin")
        {
            var (_, client) = await SignedInPersonAsync(role);
            return client;
        }

        public async Task<(Guid UserId, HttpClient Client)> SignedInPersonAsync(string role = "admin")
        {
            var users = Services.GetRequiredService<Base.Accounts.UserStore>();
            var user = await users.CreateAsync(role + "-" + Guid.NewGuid().ToString("N")[..8], "not-a-hash", "TESTSECRET", confirmed: true, recoveryHashes: [], roles: [role], replacePending: false);
            // The AI is off for a person until she switches it on (the base's switch); the tests that are not about it need it on.
            await Services.GetRequiredService<Base.Web.Settings.SettingsStore>().SetAsync(user.Id, Base.Web.HubAi.EnabledKey, "true");
            var token = await Services.GetRequiredService<Base.Accounts.SessionStore>().CreateAsync(user.Id, "127.0.0.1", "tests");
            var client = Browser();
            client.DefaultRequestHeaders.Add("Cookie", "notes_sid=" + token);
            if (SeedFor is { } seed)
            {
                SeedFor = null;
                await seed(new JuNotes.Backend.Data.Sync.SyncOwner(user.Id, user.Name, "test"));
            }

            return (user.Id, client);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(BackupDirectory))
            {
                Directory.Delete(BackupDirectory, recursive: true);
            }
        }
    }
}
