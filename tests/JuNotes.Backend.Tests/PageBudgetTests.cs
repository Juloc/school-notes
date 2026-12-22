using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Base.Ui;
using Npgsql;

namespace JuNotes.Backend.Tests
{
    // Made from the base's template (PERF-02, PERF-04): the budgets of the pages of the app, by count (the gate of CI). Every page with a fixed address is asked once, and the pages of one
    // subject, one notebook and one page of the seed are asked by their ids, as an administrator (who holds every permission) with 3000 notebooks and a notebook of 2000 pages behind them.
    // Service calls, trips to the database and the size of the HTML come from the answer's headers and are compared with the budgets the page declares ([Budget]; the default is 3 calls,
    // 3 trips and 100 kB). Milliseconds are measured by the walkthrough of base/tools/check.sh, never asserted here.
    public partial class PageBudgetTests
    {
        [GeneratedRegex(@"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)")]
        private static partial Regex Counts();

        [GeneratedRegex(@"calls=(\d+), trips=(\d+), kb=(\d+)")]
        private static partial Regex Budget();

        private static readonly Guid Subject = Guid.Parse("70000000-0000-0000-0000-000000000001");
        private static readonly Guid Big = Guid.Parse("70000000-0000-0000-0000-000000000002");
        private static readonly Guid SomePage = Guid.Parse("70000000-0000-0000-0000-000000000003");
        private static readonly Guid SomeTask = Guid.Parse("70000000-0000-0000-0000-000000000004");

        [RequiresDatabaseFact]
        public async Task Every_page_keeps_its_budgets_with_thousands_of_notebooks_and_pages_behind_it()
        {
            var routes = typeof(Program).Assembly.GetTypes()
                .Select(type => type.GetCustomAttribute<PageAttribute>())
                .Where(attribute => attribute is not null && !attribute.Route.Contains('{') && !attribute.IsPublic)
                .Select(attribute => attribute!.Route).Distinct().Order().ToList();
            Assert.NotEmpty(routes);
            routes.AddRange(["/search?q=Heft", $"/subjects/{Subject}", $"/notebooks/{Big}", $"/notebooks/{Big}?after={Guid.Empty}", $"/pages/{SomePage}", "/tasks?view=week", "/tasks?view=subjects", "/tasks?view=list&by=subject&done=1", $"/tasks/{SomeTask}", $"/tasks/{SomeTask}/edit"]);

            var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);
            try
            {
                var (person, client) = await host.SignedInPersonAsync("admin");
                await SeedAsync(database, person);

                var asked = 0;
                foreach (var route in routes)
                {
                    var response = await client.GetAsync(new Uri(route, UriKind.Relative));
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        continue;   // an address that only takes a form or leads on: the walkthrough sees it
                    }

                    asked++;
                    var header = response.Headers.GetValues("X-Base-Counts").Single();
                    var counts = Counts().Match(header);
                    var declared = response.Headers.GetValues("X-Base-Budget").Single();
                    var budget = Budget().Match(declared);
                    Assert.True(counts.Success && budget.Success, $"{route}: X-Base-Counts or X-Base-Budget is missing");
                    Assert.True(Num(counts.Groups[1].Value) <= Num(budget.Groups[1].Value), $"{route}: {counts.Groups[1]} service calls, budget {budget.Groups[1]}");
                    Assert.True(Num(counts.Groups[2].Value) <= Num(budget.Groups[2].Value), $"{route}: {counts.Groups[2]} trips to the database, budget {budget.Groups[2]}");
                    Assert.True(Num(counts.Groups[4].Value) <= Num(budget.Groups[3].Value) * 1000, $"{route}: {counts.Groups[4]} bytes of HTML, budget {budget.Groups[3]} kB");
                    // PERF-02: a page whose Execute service opens its own connection (fconns) must declare a [Budget], with the reason as a comment
                    var own = Num(Regex.Match(header, @"fconns=(\d+)").Groups[1].Value);
                    Assert.True(own == 0 || declared.Contains("declared=1", StringComparison.Ordinal), $"{route}: {own} connection(s) of its own behind an Execute service and no [Budget] that says why");
                }

                Assert.True(asked >= 5, $"only {asked} pages answered 200");
            }
            finally
            {
                await database.DisposeAsync();
            }
        }

        private static int Num(string text) => int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        // 10 subjects, 3000 notebooks (half of them in the subject asked for), and one notebook of 2000 pages; all owned by the person.
        private static async Task SeedAsync(TestDatabase database, Guid person)
        {
            const string sql = """
                insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
                select 'subject', case when g = 1 then $2 else gen_random_uuid() end, null, jsonb_build_object('name', 'Fach ' || g, 'color', '#0a84ff', 'symbol', 'book', 'sort', g), false,
                       (select coalesce(max(seq), 0) from entities) + g, $1
                  from generate_series(1, 10) g;
                insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
                select 'notebook', case when g = 1 then $3 else gen_random_uuid() end, case when g % 2 = 0 then $2 else null end,
                       jsonb_build_object('title', 'Heft ' || g, 'type', 'pages', 'template', 'ruled', 'createdAt', '2026-11-10T08:00:00Z'), false,
                       (select coalesce(max(seq), 0) from entities) + g, $1
                  from generate_series(1, 3000) g;
                insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
                select 'page', case when g = 1 then $4 else gen_random_uuid() end, $3, jsonb_build_object('sort', lpad(g::text, 6, '0'), 'recognizedText', 'Heft Seite ' || g), false,
                       (select coalesce(max(seq), 0) from entities) + g, $1
                  from generate_series(1, 2000) g;
                insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id)
                select 'task', case when g = 1 then $5 else gen_random_uuid() end, null,
                       jsonb_build_object('title', 'Aufgabe ' || g, 'kind', 'homework', 'subject', $2::text, 'due', to_char(current_date + (g % 30), 'YYYY-MM-DD'), 'steps', '[]'::jsonb), false,
                       (select coalesce(max(seq), 0) from entities) + g, $1
                  from generate_series(1, 300) g;
                """;
            // positional parameters ($1) are sent as a prepared statement, which takes one statement: one command for each
            foreach (var statement in sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                await using var command = database.Data.CreateCommand(statement);
                command.Parameters.Add(new NpgsqlParameter { Value = person });
                command.Parameters.Add(new NpgsqlParameter { Value = Subject });
                command.Parameters.Add(new NpgsqlParameter { Value = Big });
                command.Parameters.Add(new NpgsqlParameter { Value = SomePage });
                command.Parameters.Add(new NpgsqlParameter { Value = SomeTask });
                await command.ExecuteNonQueryAsync();
            }
        }
    }
}
