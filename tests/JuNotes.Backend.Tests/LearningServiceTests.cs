using Base.Web;
using Base.Web.Settings;
using JuNotes.Backend.Ai;
using JuNotes.Frontend.Ai;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The learning helper on the base's HubAi (AI-01): a real host, a stand-in hub on 127.0.0.1, and two people where the limit matters.
    public class LearningServiceTests
    {
        private sealed class Fixture : IAsyncDisposable
        {
            public required TestDatabase Database { get; init; }

            public required AdminHost Host { get; init; }

            public required StubHub Hub { get; init; }

            public required Guid Person { get; init; }

            public required Guid Other { get; init; }

            public LearningService Service => Host.Services.GetRequiredService<LearningService>();

            public AiProfileStore Profiles => Host.Services.GetRequiredService<AiProfileStore>();

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                await Hub.DisposeAsync();
                await Database.DisposeAsync();
            }
        }

        private static async Task<Fixture> CreateAsync(bool connected = true)
        {
            var database = await TestDatabase.CreateAsync();
            var host = new AdminHost(database);
            var hub = await StubHub.StartAsync();
            var (person, _) = await host.SignedInPersonAsync();
            var (other, _) = await host.SignedInPersonAsync("member");
            await host.Services.GetRequiredService<AiProfileStore>().EnsureDefaultsAsync(CancellationToken.None);
            if (connected)
            {
                await hub.ConnectAsync(host);
            }

            return new Fixture { Database = database, Host = host, Hub = hub, Person = person, Other = other };
        }

        private static AiRequest Material => new("Brüche: Nenner unten, Zähler oben.", 3, null, "Mathe", null, null, null);

        [RequiresDatabaseFact]
        public async Task A_task_sends_the_prompt_the_schema_and_the_json_rule_as_system_text_and_asks_for_4000_tokens()
        {
            await using var fixture = await CreateAsync();

            var result = await fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None);

            var quiz = Assert.IsType<QuizResult>(result);
            Assert.Equal("Was ist ein Nenner?", Assert.Single(quiz.Questions).Question);
            var call = Assert.Single(fixture.Hub.Calls);
            Assert.Contains("Du stellst Fragen zum Lernstoff", call.System, StringComparison.Ordinal);
            Assert.Contains("Schwierigkeit: mittel", call.System, StringComparison.Ordinal);
            Assert.Contains("Ton: freundlich", call.System, StringComparison.Ordinal);
            Assert.Contains("genau 3 Fragen", call.System, StringComparison.Ordinal);
            Assert.Contains("nur mit einem einzigen JSON-Objekt", call.System, StringComparison.Ordinal);
            Assert.Contains(LearningTasks.Schema("quiz"), call.System, StringComparison.Ordinal);
            Assert.Contains("<material>", call.User, StringComparison.Ordinal);
            Assert.Equal(4000, call.MaxTokens);
        }

        [RequiresDatabaseFact]
        public async Task The_admins_changes_to_a_profile_reach_the_next_request()
        {
            await using var fixture = await CreateAsync();
            var original = (await fixture.Profiles.GetAsync("quiz", CancellationToken.None))!;
            Assert.True(await fixture.Profiles.UpdateAsync(original with { SystemPrompt = "Frage nur nach Daten.", Difficulty = "schwer", Tone = "sachlich" }, CancellationToken.None));

            await fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None);

            var system = Assert.Single(fixture.Hub.Calls).System;
            Assert.Contains("Frage nur nach Daten.", system, StringComparison.Ordinal);
            Assert.Contains("Schwierigkeit: schwer", system, StringComparison.Ordinal);
            Assert.Contains("Ton: sachlich", system, StringComparison.Ordinal);
        }

        [RequiresDatabaseFact]
        public async Task A_switched_off_task_is_refused_and_never_reaches_the_hub()
        {
            await using var fixture = await CreateAsync();
            var original = (await fixture.Profiles.GetAsync("test", CancellationToken.None))!;
            await fixture.Profiles.UpdateAsync(original with { Enabled = false }, CancellationToken.None);

            var error = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("test", Material, fixture.Person, CancellationToken.None));

            Assert.Equal(403, error.StatusCode);
            Assert.Empty(fixture.Hub.Calls);
            Assert.Equal(0, await Calls(fixture, fixture.Person));
        }

        [RequiresDatabaseFact]
        public async Task An_answer_in_a_code_fence_is_read()
        {
            await using var fixture = await CreateAsync();
            fixture.Hub.Respond = _ => Task.FromResult((200, StubHub.Text("Hier:\n```json\n{\"questions\":[{\"question\":\"F?\",\"answer\":\"A\"}]}\n```")));

            var quiz = Assert.IsType<QuizResult>(await fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));

            Assert.Equal("F?", Assert.Single(quiz.Questions).Question);
        }

        [RequiresDatabaseFact]
        public async Task An_answer_of_the_wrong_shape_or_no_json_is_a_failed_answer()
        {
            await using var fixture = await CreateAsync();
            fixture.Hub.Respond = _ => Task.FromResult((200, StubHub.Text("""{"something":"else"}""")));
            await Assert.ThrowsAsync<AiFailedException>(() => fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));

            fixture.Hub.Respond = _ => Task.FromResult((200, StubHub.Text("Das weiß ich nicht.")));
            await Assert.ThrowsAsync<AiFailedException>(() => fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));
        }

        // Every code of the base (AiCodes) ends in the status the iPad app has always been told.
        [RequiresDatabaseFact]
        public async Task Every_ai_code_ends_in_its_status()
        {
            await using var fixture = await CreateAsync();

            // ai_unavailable: the hub's provider is off
            fixture.Hub.Respond = _ => Task.FromResult((503, StubHub.Error("provider_off")));
            var unavailable = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));
            Assert.Equal(503, unavailable.StatusCode);
            Assert.Equal("Die KI ist auf dem Server noch nicht eingerichtet.", unavailable.Message);

            // ai_used_up: the hub's budget, with the time it comes back in the school zone
            fixture.Hub.Respond = _ => Task.FromResult((429, StubHub.Error("budget_exceeded", "2026-12-14T11:30:00Z")));
            var usedUp = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));
            Assert.Equal(429, usedUp.StatusCode);
            Assert.Contains("aufgebraucht", usedUp.Message, StringComparison.Ordinal);
            Assert.Contains("14.12. 12:30", usedUp.Message, StringComparison.Ordinal);

            // ai_failed: the hub did not take the request
            fixture.Hub.Respond = _ => Task.FromResult((400, StubHub.Error("bad_request")));
            await Assert.ThrowsAsync<AiFailedException>(() => fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));
        }

        [RequiresDatabaseFact]
        public async Task Without_a_hub_or_without_a_person_the_ai_is_not_set_up_and_nothing_is_counted()
        {
            await using var fixture = await CreateAsync(connected: false);

            var off = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None));
            Assert.Equal(503, off.StatusCode);
            var nobody = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("quiz", Material, null, CancellationToken.None));
            Assert.Equal(503, nobody.StatusCode);
            Assert.Empty(fixture.Hub.Calls);
            Assert.Equal(0, await Calls(fixture, fixture.Person));
        }

        [RequiresDatabaseFact]
        public async Task The_limit_of_one_person_has_its_own_text_and_the_cap_of_all_has_the_general_one()
        {
            await using var fixture = await CreateAsync();
            var settings = fixture.Host.Services.GetRequiredService<SettingsStore>();
            await settings.SetAsync(fixture.Person, HubAi.CallsKey, "1");
            await fixture.Service.RunAsync("quiz", Material, fixture.Person, CancellationToken.None);

            var personal = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("cards", Material, fixture.Person, CancellationToken.None));
            Assert.Equal(429, personal.StatusCode);
            Assert.Contains("Dein Tageslimit für die KI (1 Anfragen)", personal.Message, StringComparison.Ordinal);

            // the other person is not touched by it, and when the cap of the day is used up she gets the general text
            await settings.SetInstanceAsync(HubAi.CapKey, "2", CancellationToken.None);
            await settings.SetAsync(fixture.Other, HubAi.EnabledKey, "true");
            await fixture.Service.RunAsync("quiz", Material, fixture.Other, CancellationToken.None);
            var general = await Assert.ThrowsAsync<AiRefusedException>(() => fixture.Service.RunAsync("cards", Material, fixture.Other, CancellationToken.None));
            Assert.Equal(429, general.StatusCode);
            Assert.Equal("Das Tageslimit für die KI ist erreicht. Morgen geht es weiter.", general.Message);
            Assert.Equal(2, fixture.Hub.Calls.Count);
        }

        [RequiresDatabaseFact]
        public async Task Invalid_requests_are_refused_before_anything_is_counted()
        {
            await using var fixture = await CreateAsync();

            await Assert.ThrowsAsync<AiRequestException>(() => fixture.Service.RunAsync("quiz", new AiRequest(null, null, null, null, null, null, null), fixture.Person, CancellationToken.None));

            Assert.Empty(fixture.Hub.Calls);
            Assert.Equal(0, await Calls(fixture, fixture.Person));
        }

        private static async Task<long> Calls(Fixture fixture, Guid person)
        {
            await using var command = fixture.Database.Data.CreateCommand("select coalesce(sum(calls), 0) from ai_calls where user_id = $1");
            command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = person });
            return (long)(await command.ExecuteScalarAsync())!;
        }

        [RequiresDatabaseFact]
        public async Task The_defaults_are_created_once_and_never_overwrite_the_admins_changes()
        {
            await using var fixture = await CreateAsync();
            Assert.Equal(AiDefaults.Profiles.Select(profile => profile.Key), (await fixture.Profiles.ListAsync(CancellationToken.None)).Select(profile => profile.Key));
            var quiz = (await fixture.Profiles.GetAsync("quiz", CancellationToken.None))!;
            await fixture.Profiles.UpdateAsync(quiz with { SystemPrompt = "Mein Prompt" }, CancellationToken.None);

            await fixture.Profiles.EnsureDefaultsAsync(CancellationToken.None);

            Assert.Equal("Mein Prompt", (await fixture.Profiles.GetAsync("quiz", CancellationToken.None))!.SystemPrompt);
            Assert.Equal(AiDefaults.Profiles.Count, (await fixture.Profiles.ListAsync(CancellationToken.None)).Count);
        }

        [RequiresDatabaseFact]
        public async Task A_bad_profile_change_is_refused_and_a_reset_restores_the_original()
        {
            await using var fixture = await CreateAsync();
            var quiz = (await fixture.Profiles.GetAsync("quiz", CancellationToken.None))!;

            Assert.False(await fixture.Profiles.UpdateAsync(quiz with { SystemPrompt = "  " }, CancellationToken.None));
            Assert.False(await fixture.Profiles.UpdateAsync(quiz with { Difficulty = "unmöglich" }, CancellationToken.None));
            Assert.False(await fixture.Profiles.UpdateAsync(quiz with { Tone = "laut" }, CancellationToken.None));
            Assert.False(await fixture.Profiles.UpdateAsync(quiz with { Key = "unbekannt" }, CancellationToken.None));
            await fixture.Profiles.UpdateAsync(quiz with { SystemPrompt = "anders", Difficulty = "schwer" }, CancellationToken.None);

            Assert.True(await fixture.Profiles.ResetAsync("quiz", CancellationToken.None));

            Assert.Equal(AiDefaults.Profiles[0], await fixture.Profiles.GetAsync("quiz", CancellationToken.None));
            Assert.False(await fixture.Profiles.ResetAsync("unbekannt", CancellationToken.None));
        }

        [Fact]
        public void The_default_prompts_all_treat_the_material_as_data()
        {
            foreach (var profile in AiDefaults.Profiles)
            {
                Assert.Contains("nur Daten", profile.SystemPrompt, StringComparison.Ordinal);
                Assert.Contains(profile.Difficulty, AiDefaults.Difficulties);
                Assert.Contains(profile.Tone, AiDefaults.Tones);
            }

            Assert.Equal(LearningTasks.Keys.Order(), AiDefaults.Profiles.Select(profile => profile.Key).Order());
        }
    }
}
