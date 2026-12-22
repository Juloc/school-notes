using System.Globalization;
using System.Text.Json;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Backend.Service;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // The questions of the timetable: the cases of clients/ios/JuNotesCore/Tests/JuNotesCoreTests/SchoolTests.swift and LearningTests.swift, so that web and iPad give the same answers.
    public class TodayTests
    {
        private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

        // 19 Nov 2026 in Berlin at the given time (winter time, one hour before UTC).
        private static DateTimeOffset At(int hour, int minute = 0, int day = 19) => new(2026, 11, day, hour, minute, 0, TimeSpan.FromHours(1));

        private static StoredEvent Lesson(string summary, DateTimeOffset start, bool cancelled = false, string? details = null) =>
            new(summary + start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), start, start.AddMinutes(45), summary, null, details, cancelled, false);

        private static readonly SubjectInfo[] Subjects = [Subject(1, "Mathe"), Subject(2, "Deutsch"), Subject(3, "Englisch"), Subject(4, "Biologie")];

        private static SubjectInfo Subject(int n, string name) => new(new Guid(n, 0, 0, new byte[8]), name, "#0a84ff", "book", n);

        [Theory]
        [InlineData("Mathematik", "Mathe")]
        [InlineData("Mathe", "Mathe")]
        [InlineData("M", "Mathe")]
        [InlineData("Ma Kl.9a", "Mathe")]
        [InlineData("Deutsch", "Deutsch")]
        [InlineData("D", "Deutsch")]
        [InlineData("Englisch", "Englisch")]
        [InlineData("Engl", "Englisch")]
        [InlineData("Bio", "Biologie")]
        [InlineData("Biologie 9b", "Biologie")]
        [InlineData("MATHEMATIK", "Mathe")]
        [InlineData("Klassenarbeit Mathe", "Mathe")]
        [InlineData("Vokabeltest Englisch", "Englisch")]
        [InlineData("D Gedichte", "Deutsch")]
        public void The_names_of_one_subject_find_it(string title, string expected) => Assert.Equal(expected, SubjectMatcher.Match(title, Subjects)?.Name);

        [Theory]
        [InlineData("Latein")]
        [InlineData("")]
        [InlineData("Test D")]
        public void A_subject_the_person_does_not_have_is_not_matched(string title) => Assert.Null(SubjectMatcher.Match(title, Subjects));

        [Fact]
        public void Umlauts_and_beginnings_are_read_like_the_iPad_does()
        {
            SubjectInfo[] french = [Subject(9, "Französisch")];
            Assert.NotNull(SubjectMatcher.Match("Franzoesisch", french));
            Assert.NotNull(SubjectMatcher.Match("Franz", french));
            SubjectInfo[] civics = [Subject(9, "Gemeinschaftskunde")];
            Assert.NotNull(SubjectMatcher.Match("Gemeinschaft", civics));
            Assert.Null(SubjectMatcher.Match("Ge", civics));
        }

        private static readonly StoredEvent[] Day = [Lesson("Mathematik", At(8)), Lesson("Deutsch", At(8, 50), cancelled: true), Lesson("Englisch", At(9, 55))];

        [Fact]
        public void The_running_lesson_is_found_and_a_break_has_none_and_a_cancelled_one_is_never_current_or_next()
        {
            var timetable = new Timetable(Day, Berlin);
            Assert.Equal("Mathematik", timetable.Current(At(8, 20))?.Summary);
            Assert.Equal("Mathematik", timetable.Current(At(8, 0))?.Summary);
            Assert.Null(timetable.Current(At(8, 45)));
            Assert.Null(timetable.Current(At(8, 46)));
            Assert.Null(timetable.Current(At(9, 0)));
            Assert.Equal("Englisch", timetable.Next(At(8, 46))?.Summary);
            Assert.Null(timetable.Next(At(11)));
        }

        [Fact]
        public void A_days_lessons_are_in_order_and_today_names_the_cancelled_ones()
        {
            var timetable = new Timetable([.. Day.Reverse(), Lesson("Bio", At(8, day: 20))], Berlin);
            Assert.Equal(["Mathematik", "Deutsch", "Englisch"], timetable.Lessons(At(12)).Select(item => item.Summary));
            Assert.Equal(["Deutsch"], timetable.CancelledOn(At(9)).Select(item => item.Summary));
            // the day is the school's: half past midnight in Berlin is still the day before in UTC
            Assert.Equal(["Deutsch"], timetable.CancelledOn(At(0, 30)).Select(item => item.Summary));
        }

        [Theory]
        [InlineData("Klassenarbeit Mathe", null, true)]
        [InlineData("Mathe", "Schulaufgabe", true)]
        [InlineData("Vokabeltest", null, false)]
        [InlineData("Englisch Test", null, true)]
        [InlineData("Kontest", null, false)]
        [InlineData("Mathematik", null, false)]
        public void Tests_are_recognised_by_their_words(string summary, string? details, bool exam) => Assert.Equal(exam, Timetable.IsExam(Lesson(summary, At(8), details: details)));

        [Fact]
        public void Upcoming_tests_are_limited_by_days_and_listed_once()
        {
            StoredEvent[] events =
            [
                Lesson("Klassenarbeit Mathe", At(8, day: 24)),
                Lesson("Klassenarbeit Mathe", At(9, day: 24)),
                Lesson("Klausur Deutsch", At(8, day: 30)),
                Lesson("Klassenarbeit Bio", At(8, day: 18)),
                Lesson("Test Englisch", At(8, day: 20), cancelled: true),
            ];
            Assert.Equal(["Klassenarbeit Mathe"], new Timetable(events, Berlin).UpcomingExams(At(7), 7).Select(item => item.Summary));
        }

        [Fact]
        public void A_card_is_due_all_of_its_day_and_a_new_one_never()
        {
            Assert.False(CardDue.IsDue(null, At(12), Berlin));
            Assert.True(CardDue.IsDue(At(0, day: 20), At(0, day: 20), Berlin));
            Assert.False(CardDue.IsDue(At(0, day: 20), At(23), Berlin));
            Assert.True(CardDue.IsDue(At(18), At(8), Berlin));
            Assert.True(CardDue.IsDue(At(8, day: 18), At(8), Berlin));
        }

        // The start page with a timetable and cards: two people, and one without a subject.
        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private static SyncChange Card(Guid subject, DateTimeOffset due) =>
            Row("card", Guid.NewGuid(), subject, "{\"front\":\"Frage\",\"back\":\"Antwort\",\"schedule\":{\"due\":\"" + due.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\"}}");

        private static IcsEvent Event(string uid, DateTimeOffset start, DateTimeOffset end, string summary, bool cancelled = false) => new(uid, start, end, summary, "Raum 7", null, cancelled, false);

        [RequiresDatabaseFact]
        public async Task The_start_page_counts_only_own_cards_and_shows_the_timetable_only_to_whom_the_app_door_gives_it_too()
        {
            var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);
            try
            {
                var (a, aClient) = await host.SignedInPersonAsync("admin");
                var (b, bClient) = await host.SignedInPersonAsync("member");
                var (_, cClient) = await host.SignedInPersonAsync("admin");
                var sync = host.Services.GetRequiredService<SyncService>();
                var subjectA = Guid.NewGuid();
                var subjectB = Guid.NewGuid();
                var now = DateTimeOffset.UtcNow;
                await sync.PushAsync(new PushRequest(
                [
                    Row("subject", subjectA, null, """{"name":"Mathe","color":"#0a84ff","symbol":"book","sort":0}"""),
                    Row("notebook", Guid.NewGuid(), subjectA, """{"title":"Heft-Alpha","type":"pages","template":"ruled"}"""),
                    Card(subjectA, now.AddDays(-2)), Card(subjectA, now.AddDays(-1)), Card(subjectA, now.AddDays(5)),
                ]), new SyncOwner(a, "ada", "test"), null, default);
                await sync.PushAsync(new PushRequest(
                [
                    Row("subject", subjectB, null, """{"name":"Sport","color":"#ff9f0a","symbol":"book","sort":0}"""),
                    Card(subjectB, now.AddDays(-1)),
                ]), new SyncOwner(b, "ben", "test"), null, default);
                await host.Services.GetRequiredService<SchoolStore>().ReplaceEventsAsync("timetable",
                [
                    Event("now", now.AddMinutes(-10), now.AddMinutes(30), "Mathematik"),
                    Event("test", now.AddDays(17), now.AddDays(17).AddMinutes(45), "Klassenarbeit Mathe"),
                ], default);

                async Task<string> StartAsync(HttpClient client) => await (await client.GetAsync(new Uri("/", UriKind.Relative))).Content.ReadAsStringAsync();

                var ada = await StartAsync(aClient);
                Assert.Contains("Mathematik", ada, StringComparison.Ordinal);
                Assert.Contains("Klassenarbeit Mathe", ada, StringComparison.Ordinal);
                Assert.Contains($"href=\"/subjects/{subjectA}\"", ada, StringComparison.Ordinal);
                Assert.Contains("<b>2</b>", ada, StringComparison.Ordinal);
                Assert.DoesNotContain("Sport", ada, StringComparison.Ordinal);

                // B is a member with a subject: neither the timetable of the installation nor A's subjects, notebooks or cards
                var ben = await StartAsync(bClient);
                Assert.DoesNotContain("Mathematik", ben, StringComparison.Ordinal);
                Assert.DoesNotContain("Klassenarbeit", ben, StringComparison.Ordinal);
                Assert.Contains("<b>1</b>", ben, StringComparison.Ordinal);
                Assert.DoesNotContain("Heft-Alpha", ben, StringComparison.Ordinal);
                Assert.DoesNotContain(subjectA.ToString(), ben, StringComparison.Ordinal);

                // B as the person the shared token was written down for: the timetable, and no link for a lesson that matches nothing of B's
                await using (var pin = database.Data.CreateCommand($"insert into app_instance_settings (key, value) values ('token_owner', '{b}') on conflict (key) do update set value = excluded.value"))
                {
                    await pin.ExecuteNonQueryAsync();
                }

                var pinned = await StartAsync(bClient);
                Assert.Contains("Mathematik", pinned, StringComparison.Ordinal);
                Assert.DoesNotContain(subjectA.ToString(), pinned, StringComparison.Ordinal);

                // an administrator without a subject of their own: no lesson, no test
                var none = await StartAsync(cClient);
                Assert.DoesNotContain("Mathematik", none, StringComparison.Ordinal);
                Assert.DoesNotContain("Klassenarbeit", none, StringComparison.Ordinal);
            }
            finally
            {
                await database.DisposeAsync();
            }
        }
    }
}
