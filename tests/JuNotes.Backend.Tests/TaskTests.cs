using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Data;
using Base.Ui;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Backend.Service;
using JuNotes.Backend.Tasks;
using JuNotes.Frontend;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

using TaskStep = JuNotes.Backend.Tasks.TaskStep;   // the base has types of these names too (its task sheet)
using TaskWords = JuNotes.Frontend.TaskWords;

namespace JuNotes.Backend.Tests
{
    // The school tasks: days and weeks in the school's zone, the next lesson, the page /tasks with two people, the door of the iPad app (which never sees them) and the tools.
    public sealed partial class TaskTests
    {
        private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

        [GeneratedRegex("name=\"_token\" value=\"([^\"]+)\"")]
        private static partial Regex TokenField();

        private static DateOnly Today => TaskDates.Today(DateTimeOffset.UtcNow, Berlin);

        private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static Uri Url(string path) => new(path, UriKind.Relative);

        [Fact]
        public void A_day_and_a_week_are_those_of_the_schools_zone()
        {
            // 23:30 UTC on a Sunday in winter is Monday already
            Assert.Equal(new DateOnly(2027, 1, 11), TaskDates.Today(new DateTimeOffset(2027, 1, 10, 23, 30, 0, TimeSpan.Zero), Berlin));
            Assert.Equal(new DateOnly(2027, 1, 11), TaskDates.WeekStart(new DateOnly(2027, 1, 11)));
            Assert.Equal(new DateOnly(2027, 1, 11), TaskDates.WeekStart(new DateOnly(2027, 1, 15)));
            // on Saturday and Sunday the week to come is "this week"
            Assert.Equal(new DateOnly(2027, 1, 18), TaskDates.WeekStart(new DateOnly(2027, 1, 16)));
            Assert.Equal(new DateOnly(2027, 1, 18), TaskDates.WeekStart(new DateOnly(2027, 1, 17)));
            Assert.Equal(new DateOnly(2027, 1, 25), TaskDates.Later(new DateOnly(2027, 1, 13)));
        }

        [Fact]
        public void How_long_there_is_still_time_is_said_in_words_in_both_languages()
        {
            var sets = Texts.Load(typeof(Program).Assembly);
            var now = new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.Zero);
            var today = new DateOnly(2027, 1, 15);
            TaskWords In(string language) => new(new StartWords(sets[language], now, Berlin), today);
            var expected = new (int Days, string De, string En)[]
            {
                (-1, "überfällig", "overdue"), (0, "heute", "today"), (1, "morgen", "tomorrow"), (3, "in 3 Tagen", "in 3 days"), (7, "nächste Woche", "next week"), (13, "nächste Woche", "next week"), (21, "in 3 Wochen", "in 3 weeks"),
            };
            foreach (var (days, de, en) in expected)
            {
                Assert.Equal(de, In("de").Left(today.AddDays(days)));
                Assert.Equal(en, In("en").Left(today.AddDays(days)));
            }

            Assert.Equal("Mi, 20. Jan", In("de").Day(new DateOnly(2027, 1, 20)));
            Assert.Equal("Wed 20 Jan", In("en").Day(new DateOnly(2027, 1, 20)));
        }

        [Fact]
        public void The_payload_of_a_task_keeps_everything_and_a_row_without_a_day_is_no_task()
        {
            var task = new TaskItem(Guid.NewGuid(), "Bericht", TaskKinds.Paper, Guid.NewGuid(), new DateOnly(2027, 2, 1), new TimeOnly(13, 50), [new TaskStep(Guid.NewGuid(), "Gliederung", true)],
                new DateTimeOffset(2027, 1, 20, 8, 0, 0, TimeSpan.Zero), "Zwei Seiten");
            var read = TaskItem.Read(task.Id, JsonElement.Parse(task.ToJson()))!;
            Assert.Equal(task.ToJson(), read.ToJson());
            Assert.Equal(1, read.StepsDone);
            Assert.Null(TaskItem.Read(Guid.NewGuid(), JsonElement.Parse("""{"title":"ohne Tag"}""")));
        }

        [Fact]
        public void The_next_lesson_of_a_subject_is_on_a_later_day_takes_place_and_is_found_by_its_code()
        {
            SubjectInfo[] subjects = [new(Guid.NewGuid(), "BHF Berufliches Handeln", "#0a84ff", "book", 1), new(Guid.NewGuid(), "Deutsch", "#0a84ff", "book", 2), new(Guid.NewGuid(), "Musik", "#0a84ff", "book", 3)];
            static StoredEvent Lesson(string summary, int day, bool cancelled = false)
            {
                var start = new DateTimeOffset(2027, 1, day, 8, 0, 0, TimeSpan.FromHours(1));
                return new(summary + day.ToString(CultureInfo.InvariantCulture), start, start.AddMinutes(45), summary, null, null, cancelled, false);
            }

            var timetable = new Timetable([Lesson("BHF", 11), Lesson("BHF", 13, cancelled: true), Lesson("BHF", 20), Lesson("D", 14)], Berlin);
            var next = timetable.NextLessonDays(subjects, new DateTimeOffset(2027, 1, 11, 7, 0, 0, TimeSpan.FromHours(1)));
            Assert.Equal(new DateOnly(2027, 1, 20), next[subjects[0].Id]);
            Assert.Equal(new DateOnly(2027, 1, 14), next[subjects[1].Id]);
            Assert.False(next.ContainsKey(subjects[2].Id));
            Assert.Empty(new Timetable([], Berlin).NextLessonDays(subjects, DateTimeOffset.UtcNow));
        }

        private sealed record Scene(AdminHost Host, TestDatabase Database, FakeCodex Fake, Guid A, HttpClient AClient, Guid B, HttpClient BClient) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                Fake.Dispose();
                await Database.DisposeAsync();
            }
        }

        private static readonly string[] TwoSteps = ["eins", "zwei"];

        private static readonly Guid Deutsch = Guid.Parse("80000000-0000-0000-0000-00000000000a");

        private static SyncChange Row(string kind, Guid id, string json) => new(kind, id, null, JsonElement.Parse(json), false);

        private static async Task<Scene> StartAsync(string aRole = "member")
        {
            var database = await TestDatabase.CreateAsync();
            var fake = new FakeCodex("exit 0");
            var host = new AdminHost(database, fake.Executable);
            var (a, aClient) = await host.SignedInPersonAsync(aRole);
            var (b, bClient) = await host.SignedInPersonAsync("member");
            await host.Services.GetRequiredService<SyncService>().PushAsync(new PushRequest([Row("subject", Deutsch, """{"name":"Deutsch","color":"#0a84ff","symbol":"book","sort":0}""")]), new SyncOwner(a, "ada", "test"), null, default);
            return new Scene(host, database, fake, a, aClient, b, bClient);
        }

        private static async Task<string> BodyAsync(HttpClient client, string path)
        {
            var response = await client.GetAsync(Url(path));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }

        private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
        {
            var token = TokenField().Match(await client.GetStringAsync(Url("/tasks/new"))).Groups[1].Value;
            var data = fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)).Append(new("_token", token));
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(data) };
            request.Headers.Add("Origin", "http://localhost");
            return await client.SendAsync(request);
        }

        private static async Task<Guid> OnlyTaskAsync(TestDatabase database, string title)
        {
            await using var command = database.Data.CreateCommand("select id from entities where kind = 'task' and payload->>'title' = $1");
            command.Parameters.Add(new NpgsqlParameter { Value = title });
            return (Guid)(await command.ExecuteScalarAsync())!;
        }

        private static async Task<TaskItem?> TaskAsync(Scene scene, Guid person, Guid id) =>
            (await scene.Host.Services.GetRequiredService<Libraries>().Of(person).TasksAsync(default)).FirstOrDefault(task => task.Id == id);

        private static async Task<Guid> NewAsync(Scene scene, string title, params (string Name, string Value)[] more)
        {
            var fields = new List<(string, string)> { ("title", title), ("kind", "homework"), ("subject", Deutsch.ToString()) };
            fields.RemoveAll(field => more.Any(given => given.Name == field.Item1));
            fields.AddRange(more);
            var saved = await PostAsync(scene.AClient, "/tasks/new", [.. fields]);
            Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
            return await OnlyTaskAsync(scene.Database, title);
        }

        [RequiresDatabaseFact]
        public async Task A_task_is_entered_ticked_and_shown_in_three_views_to_its_owner_only()
        {
            await using var scene = await StartAsync();
            var id = await NewAsync(scene, "Aufgabe-Alpha", ("step_0_text", "Schritt-Eins"), ("step_1_text", "Schritt-Zwei"));
            // no date and no timetable: in a week
            Assert.Equal(Today.AddDays(7), (await TaskAsync(scene, scene.A, id))!.Due);
            await NewAsync(scene, "Aufgabe-Spaet", ("due", Iso(Today.AddDays(-2))));

            foreach (var view in new[] { "/tasks?view=list", "/tasks?view=list&by=subject", "/tasks?view=week", "/tasks?view=subjects", "/" })
            {
                var mine = await BodyAsync(scene.AClient, view);
                Assert.Contains("Aufgabe-Alpha", mine, StringComparison.Ordinal);
                Assert.Contains("Aufgabe-Spaet", mine, StringComparison.Ordinal);
                Assert.DoesNotContain("Aufgabe-", await BodyAsync(scene.BClient, view), StringComparison.Ordinal);
            }

            // the chosen view is kept: the plain address shows the last one
            await BodyAsync(scene.AClient, "/tasks?view=week");
            Assert.Contains("panel-row", await BodyAsync(scene.AClient, "/tasks"), StringComparison.Ordinal);
            Assert.DoesNotContain("panel-row-item w1", await BodyAsync(scene.BClient, "/tasks"), StringComparison.Ordinal);

            // somebody else's task: not found, and nothing of it changes
            foreach (var path in new[] { $"/tasks/{id}", $"/tasks/{id}/edit", $"/tasks/{id}/delete" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await scene.BClient.GetAsync(Url(path))).StatusCode);
            }

            Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(scene.BClient, $"/tasks/{id}/tick", ("done", "true"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(scene.BClient, $"/tasks/{id}/edit", ("title", "von B"), ("kind", "test"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(scene.BClient, $"/tasks/{id}/delete")).StatusCode);
            Assert.Equal("Aufgabe-Alpha", (await TaskAsync(scene, scene.A, id))!.Title);
            Assert.False((await TaskAsync(scene, scene.A, id))!.Done);

            // a subject of somebody else is refused
            var foreign = await PostAsync(scene.BClient, "/tasks/new", ("title", "fremdes Fach"), ("kind", "homework"), ("subject", Deutsch.ToString()));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, foreign.StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task A_tick_can_be_undone_a_step_is_ticked_and_done_tasks_leave_the_views_until_asked_for()
        {
            await using var scene = await StartAsync();
            var id = await NewAsync(scene, "Aufgabe-Haken", ("step_0_text", "Schritt-Eins"), ("step_1_text", "Schritt-Zwei"));
            var step = (await TaskAsync(scene, scene.A, id))!.Steps[1].Id;
            Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(scene.AClient, $"/tasks/{id}/step", ("step", step.ToString()), ("done", "true"))).StatusCode);
            Assert.Equal(1, (await TaskAsync(scene, scene.A, id))!.StepsDone);

            var detail = await BodyAsync(scene.AClient, $"/tasks/{id}");
            Assert.Contains("class=\"row done\"", detail, StringComparison.Ordinal);
            Assert.DoesNotContain("<div class=\"row done\"", detail, StringComparison.Ordinal);

            // editing keeps the tick of a step that stays
            Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(scene.AClient, $"/tasks/{id}/edit", ("title", "Aufgabe-Haken"), ("kind", "paper"), ("subject", Deutsch.ToString()), ("due", Iso(Today)),
                ("step_0_text", "Schritt-Eins"), ("step_1_text", "Schritt-Zwei neu"), ("step_2_text", "Schritt-Drei"))).StatusCode);
            var edited = (await TaskAsync(scene, scene.A, id))!;
            Assert.Equal(3, edited.Steps.Count);
            Assert.True(edited.Steps[1].Done);
            Assert.Equal(step, edited.Steps[1].Id);

            var ticked = await PostAsync(scene.AClient, $"/tasks/{id}/tick", ("done", "true"), ("back", "/tasks?view=list"));
            Assert.Equal(HttpStatusCode.SeeOther, ticked.StatusCode);
            Assert.True((await TaskAsync(scene, scene.A, id))!.Done);
            Assert.DoesNotContain("Aufgabe-Haken", await BodyAsync(scene.AClient, "/tasks?view=list"), StringComparison.Ordinal);
            Assert.Contains("Aufgabe-Haken", await BodyAsync(scene.AClient, "/tasks?view=list&done=1"), StringComparison.Ordinal);

            // the Undo of the hint: the same address with what is wanted in it and no field but the token
            Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(scene.AClient, $"/tasks/{id}/tick?done=false&back=%2Ftasks")).StatusCode);
            Assert.False((await TaskAsync(scene, scene.A, id))!.Done);

            // back only to a place of the tasks or the start page
            var away = await PostAsync(scene.AClient, $"/tasks/{id}/tick", ("done", "true"), ("back", "//example.com"));
            Assert.Equal("/tasks", away.Headers.Location!.OriginalString);

            Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(scene.AClient, $"/tasks/{id}/delete")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await scene.AClient.GetAsync(Url($"/tasks/{id}"))).StatusCode);
        }

        [RequiresDatabaseFact]
        public async Task A_task_of_a_subject_that_was_deleted_stays_and_can_still_be_changed()
        {
            await using var scene = await StartAsync();
            var id = await NewAsync(scene, "Aufgabe-Waise");
            await scene.Host.Services.GetRequiredService<SyncService>().PushAsync(new PushRequest([new SyncChange("subject", Deutsch, null, null, true)]), new SyncOwner(scene.A, "ada", "test"), null, default);
            foreach (var view in new[] { "/tasks?view=list&by=subject", "/tasks?view=subjects" })
            {
                var body = await BodyAsync(scene.AClient, view);
                Assert.Contains("Aufgabe-Waise", body, StringComparison.Ordinal);
                Assert.Contains("Ohne Fach", body, StringComparison.Ordinal);
            }

            await BodyAsync(scene.AClient, $"/tasks/{id}");
            Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(scene.AClient, $"/tasks/{id}/edit", ("title", "Aufgabe-Waise"), ("kind", "learn"), ("subject", ""))).StatusCode);
            Assert.Null((await TaskAsync(scene, scene.A, id))!.Subject);
        }

        [RequiresDatabaseFact]
        public async Task A_new_task_is_due_at_the_next_lesson_of_its_subject_and_the_start_page_names_the_nearer_test()
        {
            await using var scene = await StartAsync("admin");
            var lesson = Today.AddDays(2).ToDateTime(new TimeOnly(8, 0));
            var test = Today.AddDays(9).ToDateTime(new TimeOnly(9, 0));
            var store = scene.Host.Services.GetRequiredService<SchoolStore>();
            DateTimeOffset At(DateTime local) => new(local, Berlin.GetUtcOffset(local));
            await store.ReplaceEventsAsync("test", [new IcsEvent("l", At(lesson), At(lesson).AddMinutes(45), "D", null, null, false, false), new IcsEvent("t", At(test), At(test).AddMinutes(45), "Klassenarbeit Deutsch", null, null, false, false)], default);

            var id = await NewAsync(scene, "Aufgabe-Naechste");
            Assert.Equal(Today.AddDays(2), (await TaskAsync(scene, scene.A, id))!.Due);
            Assert.Contains("Klassenarbeit Deutsch", await BodyAsync(scene.AClient, "/"), StringComparison.Ordinal);

            await NewAsync(scene, "Test-Vokabeln", ("kind", "test"), ("due", Iso(Today.AddDays(4))));
            var start = await BodyAsync(scene.AClient, "/");
            Assert.Contains("Zu erledigen", start, StringComparison.Ordinal);
            Assert.DoesNotContain("Klassenarbeit Deutsch", start, StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task The_next_lesson_is_that_of_the_persons_own_timetable_and_of_nobody_elses()
        {
            await using var scene = await StartAsync("admin");
            DateTimeOffset At(int days) => Today.AddDays(days).ToDateTime(new TimeOnly(8, 0)) is var local ? new(local, Berlin.GetUtcOffset(local)) : default;
            var deutschOfB = Guid.NewGuid();
            await scene.Host.Services.GetRequiredService<SyncService>().PushAsync(new PushRequest([Row("subject", deutschOfB, """{"name":"Deutsch","color":"#0a84ff","symbol":"book","sort":0}""")]), new SyncOwner(scene.B, "ben", "test"), null, default);
            // the feed of the installation is A's (the person of the shared token); B's lessons are rows of B, as a connection of B stores them
            await scene.Host.Services.GetRequiredService<SchoolStore>().ReplaceEventsAsync("test", [new IcsEvent("a", At(2), At(2).AddMinutes(45), "D", null, null, false, false)], default);
            await using (var insert = scene.Database.Data.CreateCommand("insert into calendar_events (source, uid, starts_at, ends_at, summary, owner_id) values ('untis', 'b', $1, $2, 'D', $3)"))
            {
                insert.Parameters.Add(new NpgsqlParameter { Value = At(5).ToUniversalTime() });
                insert.Parameters.Add(new NpgsqlParameter { Value = At(5).AddMinutes(45).ToUniversalTime() });
                insert.Parameters.Add(new NpgsqlParameter { Value = scene.B });
                await insert.ExecuteNonQueryAsync();
            }

            var ofA = await NewAsync(scene, "Aufgabe-von-A");
            Assert.Equal(Today.AddDays(2), (await TaskAsync(scene, scene.A, ofA))!.Due);
            var saved = await PostAsync(scene.BClient, "/tasks/new", ("title", "Aufgabe-von-B"), ("kind", "homework"), ("subject", deutschOfB.ToString()));
            Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
            Assert.Equal(Today.AddDays(5), (await TaskAsync(scene, scene.B, await OnlyTaskAsync(scene.Database, "Aufgabe-von-B")))!.Due);
        }

        [RequiresDatabaseFact]
        public async Task The_door_of_the_iPad_app_neither_gives_nor_takes_a_task()
        {
            await using var scene = await StartAsync("admin");
            var id = await NewAsync(scene, "Aufgabe-Geheim");
            var api = scene.Host.Browser();
            api.DefaultRequestHeaders.Authorization = new("Bearer", AdminHost.Token);

            var pulled = await api.GetStringAsync(Url("/api/v1/sync/pull"));
            Assert.Contains("Deutsch", pulled, StringComparison.Ordinal);
            Assert.DoesNotContain("Aufgabe-Geheim", pulled, StringComparison.Ordinal);
            Assert.DoesNotContain("\"task\"", pulled, StringComparison.Ordinal);
            var all = await scene.Host.Services.GetRequiredService<SyncService>().PullAsync(0, SyncService.MaxChanges, scene.A, default);
            Assert.DoesNotContain(all.Changes, change => change.Kind == EntityKinds.Task);
            Assert.DoesNotContain((await scene.Host.Services.GetRequiredService<SyncService>().PullAsync(0, SyncService.MaxChanges, null, default)).Changes, change => change.Kind == EntityKinds.Task);

            foreach (var push in new[]
            {
                $$$"""{"changes":[{"kind":"task","id":"{{{id}}}","parentId":null,"payload":{"title":"vom iPad","due":"2027-01-01"},"deleted":false}]}""",
                $$$"""{"changes":[{"kind":"task","id":"{{{id}}}","parentId":null,"payload":null,"deleted":true}]}""",
            })
            {
                using var content = new StringContent(push, Encoding.UTF8, "application/json");
                Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync(Url("/api/v1/sync/push"), content)).StatusCode);
            }

            Assert.Equal("Aufgabe-Geheim", (await TaskAsync(scene, scene.A, id))!.Title);
        }

        private static async Task<string> AccessTokenAsync(Scene scene, Guid person, params string[] freed)
        {
            var data = scene.Host.Services.GetRequiredService<DataSources>();
            await using var tx = await SqlTx.BeginAsync(data.Write, default);
            var made = await scene.Host.Services.GetRequiredService<AccessTokenStore>().CreateAsync(tx, person, person, "tests", 30, readOnly: false, DateTimeOffset.UtcNow, default);
            foreach (var tool in freed)
            {
                await FreedToolStore.SetAsync(tx, person, tool, FreedMode.Free, DateTimeOffset.UtcNow, default);
            }

            await tx.CommitAsync(default);
            return made!.Token;
        }

        private static async Task<JsonElement> CallAsync(Scene scene, string token, string tool, object arguments)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } }), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new("Bearer", token);
            using var response = await scene.Host.Browser().SendAsync(request);
            var result = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
            var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
            return result.TryGetProperty("isError", out var failed) && failed.GetBoolean() ? JsonSerializer.SerializeToElement(new { error = text }) : JsonElement.Parse(text);
        }

        [RequiresDatabaseFact]
        public async Task The_tools_read_and_write_the_persons_own_tasks_only_delete_asks_and_ai_off_closes_them()
        {
            await using var scene = await StartAsync();
            var a = await AccessTokenAsync(scene, scene.A, "create_task", "update_task", "tick_task", "tick_step");
            var b = await AccessTokenAsync(scene, scene.B, "tick_task", "update_task");

            var created = await CallAsync(scene, a, "create_task", new { title = "Aufgabe-Tool", subject = Deutsch, steps = TwoSteps });
            var id = created.GetProperty("id").GetGuid();
            var read = await CallAsync(scene, a, "read_task", new { id });
            Assert.Equal("Deutsch", read.GetProperty("task").GetProperty("subject").GetString());
            var step = read.GetProperty("steps")[0].GetProperty("id").GetGuid();
            await CallAsync(scene, a, "tick_step", new { id, step });
            await CallAsync(scene, a, "update_task", new { id, title = "Aufgabe-Tool neu" });
            Assert.Equal(1, (await TaskAsync(scene, scene.A, id))!.StepsDone);
            await CallAsync(scene, a, "tick_task", new { id });
            Assert.Equal(0, (await CallAsync(scene, a, "list_tasks", new { })).GetProperty("total").GetInt32());
            Assert.Equal(1, (await CallAsync(scene, a, "list_tasks", new { done = true })).GetProperty("total").GetInt32());

            // another person: nothing of it
            Assert.Equal(0, (await CallAsync(scene, b, "list_tasks", new { done = true })).GetProperty("total").GetInt32());
            foreach (var (tool, arguments) in new (string, object)[] { ("read_task", new { id }), ("tick_task", new { id, done = false }), ("update_task", new { id, title = "von B" }) })
            {
                Assert.Contains("not_found", (await CallAsync(scene, b, tool, arguments)).GetProperty("error").GetString(), StringComparison.Ordinal);
            }

            // deleting always asks
            Assert.Contains("approval_needed", (await CallAsync(scene, a, "delete_task", new { id })).GetProperty("error").GetString(), StringComparison.Ordinal);
            Assert.NotNull(await TaskAsync(scene, scene.A, id));

            await scene.Host.Services.GetRequiredService<AiSwitch>().SetAsync(scene.A, false, default);
            foreach (var (tool, arguments) in new (string, object)[] { ("list_tasks", new { }), ("read_task", new { id }), ("create_task", new { title = "nein" }), ("tick_task", new { id, done = false }) })
            {
                Assert.Contains("ai_off", (await CallAsync(scene, a, tool, arguments)).GetProperty("error").GetString(), StringComparison.Ordinal);
            }

            Assert.True((await TaskAsync(scene, scene.A, id))!.Done);
        }
    }
}
