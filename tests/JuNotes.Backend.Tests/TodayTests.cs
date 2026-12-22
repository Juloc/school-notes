using System.Globalization;
using System.Text.Json;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.School;
using JuNotes.Backend.Service;
using Base.Ui;
using JuNotes.Frontend;
using JuNotes.Frontend.Service.Library;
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

        private static readonly StoredEvent[] School = [Lesson("Pädagogik", At(8)), Lesson("Mathematik", At(9, 45)), Lesson("Deutsch", At(11, 30)), Lesson("Musik", At(13, 15), cancelled: true)];

        [Theory]
        [InlineData(7, 0, DayPhase.Before, "Um 08:00 geht es mit Pädagogik los. Musik fällt aus.", "The day starts at 08:00 with Pädagogik. Musik is cancelled.", "Later Later Later Off")]
        [InlineData(8, 0, DayPhase.Lesson, "Gerade ist Pädagogik. Danach kommt Mathematik, Musik fällt aus.", "Right now it is Pädagogik. Then comes Mathematik, Musik is cancelled.", "Now Later Later Off")]
        [InlineData(8, 45, DayPhase.Break, "Gerade ist Pause. Um 09:45 kommt Mathematik. Musik fällt aus.", "It is a break. Mathematik starts at 09:45. Musik is cancelled.", "Past Later Later Off")]
        [InlineData(10, 0, DayPhase.Lesson, "Gerade ist Mathematik. Danach kommt Deutsch, Musik fällt aus.", "Right now it is Mathematik. Then comes Deutsch, Musik is cancelled.", "Past Now Later Off")]
        [InlineData(11, 30, DayPhase.Lesson, "Gerade ist Deutsch, danach ist Schluss. Musik fällt aus.", "Right now it is Deutsch, the last lesson. Musik is cancelled.", "Past Past Now Off")]
        [InlineData(12, 15, DayPhase.Over, "Der Unterricht ist für heute vorbei.", "School is over for today.", "Past Past Past Off")]
        [InlineData(23, 59, DayPhase.Over, "Der Unterricht ist für heute vorbei.", "School is over for today.", "Past Past Past Off")]
        public void The_lessons_of_a_day_have_their_state_and_the_day_its_sentence(int hour, int minute, DayPhase phase, string german, string english, string states)
        {
            var day = SchoolDay.Of(new Timetable(School, Berlin), At(hour, minute).ToUniversalTime());
            Assert.Equal(phase, day.Phase);
            Assert.Equal(states, string.Join(' ', day.Lessons.Select(lesson => lesson.State)));
            Assert.Equal(german, Sentence("de", day, At(hour, minute)));
            Assert.Equal(english, Sentence("en", day, At(hour, minute)));
        }

        [Fact]
        public void A_day_without_lessons_a_weekend_and_a_day_all_cancelled_have_their_sentence()
        {
            var thursday = SchoolDay.Of(new Timetable([], Berlin), At(10));
            Assert.Equal("Heute ist kein Unterricht.", Sentence("de", thursday, At(10)));
            var saturday = SchoolDay.Of(new Timetable(School, Berlin), At(10, day: 21));
            Assert.Equal(DayPhase.Weekend, saturday.Phase);
            Assert.Equal("It is the weekend.", Sentence("en", saturday, At(10, day: 21)));
            var off = SchoolDay.Of(new Timetable([Lesson("Sport", At(8), cancelled: true)], Berlin), At(7));
            Assert.Equal("Heute fällt der ganze Unterricht aus.", Sentence("de", off, At(7)));
            var two = SchoolDay.Of(new Timetable([Lesson("Bio", At(8)), Lesson("Sport", At(10), cancelled: true), Lesson("Musik", At(11), cancelled: true)], Berlin), At(8, 5));
            Assert.Equal("Gerade ist Bio, danach ist Schluss. Sport und Musik fallen aus.", Sentence("de", two, At(8, 5)));
        }

        [Fact]
        public void The_day_is_the_schools_day_around_midnight_and_dates_are_words()
        {
            // 23:30 UTC on the 19th is the 20th in Berlin: the 19th's lessons are gone and the 20th's are to come
            var moment = new DateTimeOffset(2026, 11, 19, 23, 30, 0, TimeSpan.Zero);
            var day = SchoolDay.Of(new Timetable([Lesson("Gestern", At(8)), Lesson("Morgen", At(8, day: 20))], Berlin), moment);
            Assert.Equal(["Morgen"], day.Lessons.Select(lesson => lesson.Event.Summary));
            var words = WordsIn("de", moment);
            Assert.Equal("Freitag, 20. November", words.Heading(moment));
            Assert.Equal("heute", words.Since(moment));
            Assert.Equal("gestern", words.Since(At(12)));
            Assert.Equal("Samstag", words.Since(At(12, day: 14)));
            Assert.Equal("13. November", words.Since(At(12, day: 13)));
            Assert.Equal("19. November 2025", words.Since(At(12).AddYears(-1)));
        }

        [Fact]
        public void Once_nothing_of_today_is_left_the_next_school_day_is_there()
        {
            // Thursday the 19th; no lessons on Friday, the weekend, then Monday the 23rd
            var timetable = new Timetable([Lesson("D", At(8)), Lesson("BHF", At(8, day: 23)), Lesson("E", At(10, day: 23), cancelled: true), Lesson("EBG", At(8, day: 24))], Berlin);
            Assert.Empty(SchoolDay.Of(timetable, At(8, 20)).Coming);
            foreach (var now in new[] { At(12), At(12, day: 20), At(12, day: 22) })
            {
                Assert.Equal(["BHF Later", "E Off"], SchoolDay.Of(timetable, now).Coming.Select(lesson => lesson.Event.Summary + " " + lesson.State));
            }

            Assert.Empty(SchoolDay.Of(timetable, At(12, day: 24)).Coming);
            var words = WordsIn("de", At(12, day: 22));
            Assert.Equal("Morgen", words.ComingDay(At(8, day: 23)));
            Assert.Equal("Dienstag, 24. November", words.ComingDay(At(8, day: 24)));
        }

        [Fact]
        public void Single_periods_of_one_block_are_one_row()
        {
            // 45 minutes each: two follow each other with five minutes between, the third after the long break, then another subject
            StoredEvent[] periods = [Lesson("BHF", At(7, 50)), Lesson("BHF", At(8, 40)), Lesson("BHF", At(9, 45)), Lesson("D", At(10, 30))];
            var blocks = SchoolDay.Blocks(periods);
            Assert.Equal(["BHF", "BHF", "D"], blocks.Select(item => item.Summary));
            Assert.Equal((At(7, 50), At(9, 25)), (blocks[0].Start, blocks[0].End));
            // another room or a cancelled period is its own row
            Assert.Equal(2, SchoolDay.Blocks([Lesson("D", At(8)), Lesson("D", At(8, 45)) with { Location = "Raum 9" }]).Count);
            Assert.Equal(2, SchoolDay.Blocks([Lesson("D", At(8)), Lesson("D", At(8, 45), cancelled: true)]).Count);
            Assert.Equal(DayPhase.Lesson, SchoolDay.Of(new Timetable(periods, Berlin), At(8, 37)).Phase);
        }

        [Theory]
        [InlineData("BHF", "BHF Berufliches Handeln")]
        [InlineData("Klassenarbeit BHF", "BHF Berufliches Handeln")]
        [InlineData("BEF I", "BEF I Beratung")]
        [InlineData("BEF II", "BEF II Beratung")]
        [InlineData("EBG", "EBG")]
        [InlineData("UVL", null)]
        public void A_short_code_finds_the_subject_that_starts_with_it(string title, string? expected)
        {
            SubjectInfo[] codes = [Subject(1, "BHF Berufliches Handeln"), Subject(2, "BEF II Beratung"), Subject(3, "BEF I Beratung"), Subject(4, "EBG")];
            Assert.Equal(expected, SubjectMatcher.Match(title, codes)?.Name);
        }

        [Fact]
        public void BEF_I_never_finds_BEF_II()
        {
            Assert.Null(SubjectMatcher.Match("BEF I", [Subject(1, "BEF II")]));
            Assert.Null(SubjectMatcher.Match("BEF I", [Subject(1, "BEF II Beratung")]));
            Assert.Null(SubjectMatcher.Match("BEF II", [Subject(1, "BEF I")]));
        }

        private static readonly IReadOnlyDictionary<string, TextSet> Sets = Texts.Load(typeof(Program).Assembly);

        private static StartWords WordsIn(string language, DateTimeOffset now) => new(Sets[language], now, Berlin);

        // the sentence as the page writes it, from the day the timetable gives
        private static string Sentence(string language, SchoolDay day, DateTimeOffset now)
        {
            LessonCard Of(StoredEvent item) => new(item.Summary, item.Start, item.End, item.Location, SchoolDay.StateOf(item, now), null, null);
            return WordsIn(language, now).Sentence(new TodayView(day.Phase, [], day.Now is null ? null : Of(day.Now), day.Next is null ? null : Of(day.Next), [.. day.OffAhead.Select(Of)], null));
        }

        // The start page with a timetable and cards: two people, and one without a subject.
        private static SyncChange Row(string kind, Guid id, Guid? parent, string json) => new(kind, id, parent, JsonElement.Parse(json), false);

        private static SyncChange Card(Guid subject, DateTimeOffset due) =>
            Row("card", Guid.NewGuid(), subject, "{\"front\":\"Frage\",\"back\":\"Antwort\",\"schedule\":{\"due\":\"" + due.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\"}}");

        private static IcsEvent Event(string uid, DateTimeOffset start, DateTimeOffset end, string summary, bool cancelled = false) => new(uid, start, end, summary, "Raum 7", null, cancelled, false);

        [RequiresDatabaseFact]
        public async Task The_start_page_counts_only_own_cards_and_leads_only_to_own_notebooks_and_shows_the_timetable_only_to_whom_the_app_door_gives_it_too()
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
                var heft = Guid.NewGuid();
                var locked = Guid.NewGuid();
                var loose = Guid.NewGuid();
                var now = DateTimeOffset.UtcNow;
                await sync.PushAsync(new PushRequest(
                [
                    Row("subject", subjectA, null, """{"name":"Mathe","color":"#0a84ff","symbol":"book","sort":0}"""),
                    Row("notebook", heft, subjectA, """{"title":"Heft-Alpha","type":"pages","template":"ruled"}"""),
                    Row("page", Guid.NewGuid(), heft, """{"sort":"a"}"""),
                    // changed after Heft-Alpha, but locked or without a subject: no lesson and no "go on" leads there
                    Row("notebook", locked, subjectA, """{"title":"Heft-Zu","type":"pages","template":"ruled","locked":true}"""),
                    Row("notebook", loose, null, """{"title":"Zettel-Alpha","type":"pages","template":"ruled"}"""),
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
                Assert.Contains($"href=\"/notebooks/{heft}\"", ada, StringComparison.Ordinal);
                Assert.Contains("2 Karteikarten", ada, StringComparison.Ordinal);
                Assert.Contains("Seite 1 · heute", ada, StringComparison.Ordinal);
                Assert.DoesNotContain("Heft-Zu", ada, StringComparison.Ordinal);
                Assert.DoesNotContain("Zettel-Alpha", ada, StringComparison.Ordinal);
                Assert.DoesNotContain("Sport", ada, StringComparison.Ordinal);

                // B is a member with a subject: neither the timetable of the installation nor A's subjects, notebooks or cards
                var ben = await StartAsync(bClient);
                Assert.DoesNotContain("Mathematik", ben, StringComparison.Ordinal);
                Assert.DoesNotContain("Klassenarbeit", ben, StringComparison.Ordinal);
                Assert.DoesNotContain("Karteikarte", ben, StringComparison.Ordinal);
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
                Assert.DoesNotContain(heft.ToString(), pinned, StringComparison.Ordinal);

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
