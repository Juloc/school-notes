using System.Text.Json;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Library;
using JuNotes.Backend.Service;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // Shared notebooks in the sync, and writing together (PLAN-1.0 H1, H2). Three people: Ada owns the notebooks, Bea and Cleo are the ones they are shared with
    // (Bea for reading, Cleo for writing in most tests). Every path is asked of the one who must not get in as well.
    public class ShareSyncTests
    {
        private static readonly Guid Folder = Guid.Parse("60000000-0000-0000-0000-000000000001");
        private static readonly Guid Shared = Guid.Parse("60000000-0000-0000-0000-000000000011");
        private static readonly Guid Private = Guid.Parse("60000000-0000-0000-0000-000000000012");
        private static readonly Guid PageOne = Guid.Parse("60000000-0000-0000-0000-000000000021");
        private static readonly Guid PageTwo = Guid.Parse("60000000-0000-0000-0000-000000000022");
        private static readonly Guid PagePrivate = Guid.Parse("60000000-0000-0000-0000-000000000023");
        private static readonly Guid StrokeOne = Guid.Parse("60000000-0000-0000-0000-000000000041");
        private static readonly Guid StrokePrivate = Guid.Parse("60000000-0000-0000-0000-000000000042");
        private static readonly Guid TextBox = Guid.Parse("60000000-0000-0000-0000-000000000031");
        private static readonly Guid FileCover = Guid.Parse("60000000-0000-0000-0000-0000000000d1");
        private static readonly Guid FilePrivate = Guid.Parse("60000000-0000-0000-0000-0000000000d2");

        private const string StrokeJson = """{"tool":"pen","color":"#1d3a8a","width":2.5,"points":[{"x":20,"y":20},{"x":80,"y":90}]}""";

        private static SyncChange Row(string kind, Guid id, Guid? parent, string json, bool deleted = false) => new(kind, id, parent, JsonElement.Parse(json), deleted);

        private static SyncChange Gone(string kind, Guid id, Guid parent) => new(kind, id, parent, null, true);

        private sealed class Scene : IAsyncDisposable
        {
            private readonly FakeCodex _fake;

            private Scene(AdminHost host, TestDatabase database, FakeCodex fake, Guid ada, Guid bea, Guid cleo)
            {
                Host = host;
                Database = database;
                _fake = fake;
                Ada = ada;
                Bea = bea;
                Cleo = cleo;
            }

            public AdminHost Host { get; }

            public TestDatabase Database { get; }

            public Guid Ada { get; }

            public Guid Bea { get; }

            public Guid Cleo { get; }

            public SyncService Sync => Host.Services.GetRequiredService<SyncService>();

            public ShareStore Shares => Host.Services.GetRequiredService<ShareStore>();

            public SyncOwner AsAda => new(Ada, "ada", "test");

            public SyncOwner AsBea => new(Bea, "bea", "test");

            public SyncOwner AsCleo => new(Cleo, "cleo", "test");

            public static async Task<Scene> StartAsync()
            {
                var database = await TestDatabase.CreateAsync();
                var fake = new FakeCodex("exit 0");
                var host = new AdminHost(database, fake.Executable);
                var scene = new Scene(host, database, fake, (await host.SignedInPersonAsync()).UserId, (await host.SignedInPersonAsync("member")).UserId, (await host.SignedInPersonAsync("member")).UserId);
                await scene.SeedAsync();
                return scene;
            }

            public async ValueTask DisposeAsync()
            {
                Host.Dispose();
                _fake.Dispose();
                await Database.DisposeAsync();
            }

            // Ada: a folder, a notebook to share with two pages (a stroke and a text box on the first) and a private notebook with a page and a stroke.
            private async Task SeedAsync()
            {
                await Sync.PushAsync(new PushRequest(
                [
                    Row("subject", Folder, null, """{"name":"Mathe"}"""),
                    Row("notebook", Shared, Folder, """{"title":"Brüche","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z"}"""),
                    Row("notebook", Private, Folder, """{"title":"Privat","type":"pages","template":"ruled","createdAt":"2026-11-02T08:00:00Z"}"""),
                    Row("page", PageOne, Shared, """{"sort":"a","heading":"Seite eins"}"""),
                    Row("page", PageTwo, Shared, """{"sort":"b","heading":"Seite zwei"}"""),
                    Row("page", PagePrivate, Private, """{"sort":"a","heading":"Geheim"}"""),
                    Row("stroke", StrokeOne, PageOne, StrokeJson),
                    Row("stroke", StrokePrivate, PagePrivate, StrokeJson),
                    Row("object", TextBox, PageOne, """{"type":"text","text":"Hallo","x":10,"y":10,"width":100,"height":30}"""),
                ]), AsAda, null, default);
            }

            public async Task ShareAsync(Guid notebook, Guid recipient, string mode) => _ = await Shares.CreateAsync(Ada, notebook, recipient, mode, default);

            public async Task<(string Kind, Guid Id)[]> PulledAsync(Guid person, long since = 0)
            {
                var all = new List<SyncRecord>();
                while (true)
                {
                    var page = await Sync.PullAsync(since, 500, person, default);
                    all.AddRange(page.Changes);
                    since = page.Cursor;
                    if (!page.More)
                    {
                        return all.Select(record => (record.Kind, record.Id)).ToArray();
                    }
                }
            }

            public async Task<PullResponse> PullAllAsync(Guid person, long since = 0)
            {
                var all = new List<SyncRecord>();
                while (true)
                {
                    var page = await Sync.PullAsync(since, 500, person, default);
                    all.AddRange(page.Changes);
                    since = page.Cursor;
                    if (!page.More)
                    {
                        return new PullResponse(all, since, false);
                    }
                }
            }

            // who owns the row and who changed it last
            public async Task<(Guid? Owner, Guid? ChangedBy, bool Deleted)?> RowAsync(string kind, Guid id)
            {
                await using var command = Database.Data.CreateCommand("select owner_id, changed_by, deleted from entities where kind = $1 and id = $2");
                command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = kind });
                command.Parameters.Add(new Npgsql.NpgsqlParameter { Value = id });
                await using var reader = await command.ExecuteReaderAsync();
                return await reader.ReadAsync() ? (reader.IsDBNull(0) ? null : reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1), reader.GetBoolean(2)) : null;
            }

            public async Task<int> PushAsync(SyncOwner person, params SyncChange[] changes) => (await Sync.PushAsync(new PushRequest(changes), person, null, default)).Accepted;
        }

        private static Guid New(int n) => Guid.Parse($"61000000-0000-0000-0000-{n:D12}");

        // ---------- reading: the pull ----------

        [RequiresDatabaseFact]
        public async Task A_shared_notebook_comes_with_the_pull_of_the_recipient_as_a_notebook_of_nobody_in_particular_and_nothing_else_of_the_owner_does()
        {
            await using var scene = await Scene.StartAsync();
            Assert.Empty(await scene.PulledAsync(scene.Bea));

            await scene.ShareAsync(Shared, scene.Bea, "read");

            var pull = await scene.PullAllAsync(scene.Bea);
            Assert.Equal(
                new[] { ("notebook", Shared), ("page", PageOne), ("page", PageTwo), ("stroke", StrokeOne), ("object", TextBox) }.OrderBy(row => row.Item2).ToArray(),
                pull.Changes.Select(record => (record.Kind, record.Id)).OrderBy(row => row.Id).ToArray());
            var root = pull.Changes.Single(record => record.Kind == "notebook");
            Assert.Null(root.ParentId);
            Assert.Equal("read", root.Payload!.Value.GetProperty("shareMode").GetString());
            Assert.Equal("Brüche", root.Payload!.Value.GetProperty("title").GetString());
            Assert.False(string.IsNullOrEmpty(root.Payload!.Value.GetProperty("sharedBy").GetString()));
            // somebody else gets nothing, and the owner's own pull is as it was (her notebook hangs in its folder and carries no mark)
            Assert.Empty(await scene.PulledAsync(scene.Cleo));
            var own = (await scene.PullAllAsync(scene.Ada)).Changes.Single(record => record.Id == Shared);
            Assert.Equal(Folder, own.ParentId);
            Assert.False(own.Payload!.Value.TryGetProperty("sharedBy", out _));
        }

        [RequiresDatabaseFact]
        public async Task What_changes_after_the_share_reaches_her_with_the_cursor_she_has_and_what_is_not_shared_never_does()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea, "read");
            var cursor = (await scene.PullAllAsync(scene.Bea)).Cursor;

            var added = New(1);
            await scene.PushAsync(scene.AsAda, Row("stroke", added, PageOne, StrokeJson), Row("stroke", New(2), PagePrivate, StrokeJson), Row("page", New(3), Shared, """{"sort":"c"}"""), Row("page", New(4), Private, """{"sort":"b"}"""));

            Assert.Equal(new[] { ("stroke", added), ("page", New(3)) }.OrderBy(row => row.Item2).ToArray(), (await scene.PulledAsync(scene.Bea, cursor)).OrderBy(row => row.Id).ToArray());
        }

        [RequiresDatabaseFact]
        public async Task Sharing_gives_the_old_rows_a_new_place_in_the_order_so_a_device_that_is_far_ahead_finds_them()
        {
            await using var scene = await Scene.StartAsync();
            // Bea has written her own notebook, so her cursor is above everything Ada has written
            var mine = New(10);
            await scene.PushAsync(scene.AsBea, Row("notebook", mine, null, """{"title":"Meins","type":"pages","template":"ruled","createdAt":"2026-11-03T08:00:00Z"}"""));
            var cursor = (await scene.PullAllAsync(scene.Bea)).Cursor;
            Assert.Empty(await scene.PulledAsync(scene.Bea, cursor));

            await scene.ShareAsync(Shared, scene.Bea, "read");

            Assert.Equal(5, (await scene.PulledAsync(scene.Bea, cursor)).Length);
        }

        // ---------- taking a share back ----------

        [RequiresDatabaseFact]
        public async Task Taking_a_share_back_tells_her_devices_with_one_marked_deletion_and_sharing_again_brings_everything_back()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea, "read");
            var cursor = (await scene.PullAllAsync(scene.Bea)).Cursor;
            var share = (await scene.Shares.ForNotebookAsync(scene.Ada, Shared, default)).Single();

            await scene.Shares.RevokeAsync(scene.Ada, share.Id, default);

            var after = await scene.PullAllAsync(scene.Bea, cursor);
            var gone = Assert.Single(after.Changes);
            Assert.Equal(("notebook", Shared), (gone.Kind, gone.Id));
            Assert.True(gone.Deleted);
            Assert.True(gone.Payload!.Value.GetProperty("sharedRevoked").GetBoolean());
            // she gets it once; from the new cursor on nothing, and a new strokes of Ada's does not reach her
            await scene.PushAsync(scene.AsAda, Row("stroke", New(1), PageOne, StrokeJson));
            Assert.Empty(await scene.PulledAsync(scene.Bea, after.Cursor));

            await scene.ShareAsync(Shared, scene.Bea, "read");

            var again = await scene.PullAllAsync(scene.Bea, after.Cursor);
            Assert.Equal(6, again.Changes.Count);
            Assert.DoesNotContain(again.Changes, record => record.Deleted);
        }

        // ---------- reading only ----------

        [RequiresDatabaseFact]
        public async Task A_share_for_reading_does_not_let_her_write_anything_and_the_batch_says_how_many_it_took()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea, "read");

            var mine = New(20);
            var accepted = await scene.PushAsync(scene.AsBea,
                Row("stroke", New(21), PageOne, StrokeJson), Row("page", New(22), Shared, """{"sort":"x"}"""), Row("notebook", Shared, null, """{"title":"Umgetauft","type":"pages","template":"ruled"}"""),
                Gone("stroke", StrokeOne, PageOne), Row("notebook", mine, null, """{"title":"Meins","type":"pages","template":"ruled","createdAt":"2026-11-03T08:00:00Z"}"""));

            Assert.Equal(1, accepted);
            Assert.Null(await scene.RowAsync("stroke", New(21)));
            Assert.Null(await scene.RowAsync("page", New(22)));
            Assert.False((await scene.RowAsync("stroke", StrokeOne))!.Value.Deleted);
            Assert.Equal(scene.Bea, (await scene.RowAsync("notebook", mine))!.Value.Owner);
        }

        // ---------- writing together ----------

        [RequiresDatabaseFact]
        public async Task A_share_for_writing_lets_her_add_and_delete_strokes_objects_and_pages_as_rows_of_the_owner_with_her_name_on_them()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");
            var bea = (await scene.PullAllAsync(scene.Bea)).Cursor;

            var newPage = New(30);
            var accepted = await scene.PushAsync(scene.AsCleo,
                Row("stroke", New(31), PageOne, StrokeJson),
                Row("object", New(32), PageOne, """{"type":"text","text":"von Cleo","x":10,"y":50,"width":100,"height":30}"""),
                Row("page", newPage, Shared, """{"sort":"c","heading":"Neu von Cleo"}"""),
                Row("stroke", New(33), newPage, StrokeJson),
                Gone("stroke", StrokeOne, PageOne));

            Assert.Equal(5, accepted);
            foreach (var (kind, id) in new[] { ("stroke", New(31)), ("object", New(32)), ("page", newPage), ("stroke", New(33)), ("stroke", StrokeOne) })
            {
                var row = (await scene.RowAsync(kind, id))!.Value;
                Assert.Equal(scene.Ada, row.Owner);
                Assert.Equal(scene.Cleo, row.ChangedBy);
            }

            Assert.True((await scene.RowAsync("stroke", StrokeOne))!.Value.Deleted);
            // the owner has it all in her own pull, and Cleo finds her own writing in hers; nobody else is told
            Assert.Contains(("stroke", New(31)), await scene.PulledAsync(scene.Ada));
            Assert.Contains(("stroke", New(31)), await scene.PulledAsync(scene.Cleo));
            Assert.Equal(bea, (await scene.PullAllAsync(scene.Bea, bea)).Cursor);
        }

        [RequiresDatabaseFact]
        public async Task Writing_together_stays_inside_the_notebook_and_never_touches_the_notebook_itself_a_file_or_anything_of_the_owner_outside_it()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");
            var before = await scene.PulledAsync(scene.Ada);

            var accepted = await scene.PushAsync(scene.AsCleo,
                Row("notebook", Shared, Folder, """{"title":"Umgetauft","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z"}"""),
                Row("notebook", Shared, null, """{"title":"Umgetauft","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z","trashedAt":"2026-11-29T08:00:00Z"}"""),
                Gone("notebook", Shared, Folder),
                Row("stroke", New(40), PagePrivate, StrokeJson),
                Row("page", New(41), Private, """{"sort":"z"}"""),
                Gone("stroke", StrokePrivate, PagePrivate),
                Row("page", PageOne, Private, """{"sort":"a","heading":"Weggeschoben"}"""),
                Row("object", New(42), PageOne, """{"type":"image","assetID":"60000000-0000-0000-0000-0000000000d2","x":1,"y":1,"width":10,"height":10}"""),
                Row("page", New(43), Shared, """{"sort":"q","content":{"type":"scan","assetID":"60000000-0000-0000-0000-0000000000d2"}}"""),
                Row("grade", New(44), Folder, """{"value":1}"""),
                Row("subject", Folder, null, """{"name":"Gehackt"}"""),
                Row("object", StrokeOne, PageOne, """{"type":"text","text":"als Objekt"}"""));

            Assert.Equal(0, accepted);
            Assert.Equal("Brüche", (await scene.PullAllAsync(scene.Ada)).Changes.Single(record => record.Id == Shared).Payload!.Value.GetProperty("title").GetString());
            Assert.Equal(before.Length, (await scene.PulledAsync(scene.Ada)).Length);
            Assert.False((await scene.RowAsync("stroke", StrokePrivate))!.Value.Deleted);
        }

        [RequiresDatabaseFact]
        public async Task With_three_people_each_may_do_what_their_share_says_and_a_row_goes_back_to_nobody_but_the_owner()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea, "read");
            await scene.ShareAsync(Shared, scene.Cleo, "write");

            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("stroke", New(50), PageTwo, StrokeJson)));
            Assert.Equal(0, await scene.PushAsync(scene.AsBea, Row("stroke", New(51), PageTwo, StrokeJson)));
            // Bea sees what Cleo wrote, Cleo sees what Ada wrote, Ada sees both
            Assert.Contains(("stroke", New(50)), await scene.PulledAsync(scene.Bea));
            await scene.PushAsync(scene.AsAda, Row("stroke", New(52), PageTwo, StrokeJson));
            Assert.Contains(("stroke", New(52)), await scene.PulledAsync(scene.Cleo));
            Assert.Contains(("stroke", New(50)), await scene.PulledAsync(scene.Ada));
            Assert.Equal(scene.Cleo, (await scene.RowAsync("stroke", New(50)))!.Value.ChangedBy);
            Assert.Equal(scene.Ada, (await scene.RowAsync("stroke", New(52)))!.Value.ChangedBy);

            // Cleo cannot take over a row that has an owner and a place she may not write in, and cannot put her own row under the owner's id of a stroke on a private page
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("stroke", StrokePrivate, PageOne, StrokeJson)));
        }

        [RequiresDatabaseFact]
        public async Task The_mode_can_change_and_takes_effect_with_the_next_push_and_the_root_row_tells_the_app()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea, "read");
            var cursor = (await scene.PullAllAsync(scene.Bea)).Cursor;
            Assert.Equal(0, await scene.PushAsync(scene.AsBea, Row("stroke", New(60), PageOne, StrokeJson)));

            await scene.ShareAsync(Shared, scene.Bea, "write");

            var told = await scene.PullAllAsync(scene.Bea, cursor);
            var root = Assert.Single(told.Changes);
            Assert.Equal(("notebook", Shared), (root.Kind, root.Id));
            Assert.Equal("write", root.Payload!.Value.GetProperty("shareMode").GetString());
            Assert.Equal(1, await scene.PushAsync(scene.AsBea, Row("stroke", New(61), PageOne, StrokeJson)));

            await scene.ShareAsync(Shared, scene.Bea, "read");

            Assert.Equal("read", (await scene.PullAllAsync(scene.Bea, told.Cursor)).Changes.Single(record => record.Kind == "notebook").Payload!.Value.GetProperty("shareMode").GetString());
            Assert.Equal(0, await scene.PushAsync(scene.AsBea, Row("stroke", New(62), PageOne, StrokeJson)));
        }

        [RequiresDatabaseFact]
        public async Task A_page_that_moves_into_a_shared_notebook_brings_what_lies_on_it_and_a_share_that_is_taken_back_stops_the_writing()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");
            var cursor = (await scene.PullAllAsync(scene.Cleo)).Cursor;

            // the private page, with its stroke, is moved by Ada into the shared notebook
            await scene.PushAsync(scene.AsAda, Row("page", PagePrivate, Shared, """{"sort":"m","heading":"Geheim"}"""));

            var got = await scene.PulledAsync(scene.Cleo, cursor);
            Assert.Contains(("page", PagePrivate), got);
            Assert.Contains(("stroke", StrokePrivate), got);

            var share = (await scene.Shares.ForNotebookAsync(scene.Ada, Shared, default)).Single();
            await scene.Shares.RevokeAsync(scene.Ada, share.Id, default);
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("stroke", New(70), PageOne, StrokeJson)));
        }

        [RequiresDatabaseFact]
        public async Task A_page_that_leaves_a_shared_notebook_is_deleted_on_the_recipients_device_and_the_private_notebook_never_reaches_her()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Bea, "read");
            var cursor = (await scene.PullAllAsync(scene.Bea)).Cursor;

            // Ada moves a page of the shared notebook to her private one
            await scene.PushAsync(scene.AsAda, Row("page", PageOne, Private, """{"sort":"b","heading":"Seite eins"}"""));

            var pulled = await scene.PullAllAsync(scene.Bea, cursor);
            var gone = pulled.Changes.Single(record => record.Kind == "page" && record.Id == PageOne);
            Assert.True(gone.Deleted);
            Assert.Equal(Shared, gone.ParentId);
            Assert.DoesNotContain(pulled.Changes, record => record.Id == Private || record.Id == PagePrivate || record.Id == StrokePrivate || record.Id == StrokeOne || record.Id == TextBox);
            // what she has already is not told again, and Cleo, with no share, hears nothing
            Assert.DoesNotContain(await scene.PulledAsync(scene.Bea, pulled.Cursor), record => record.Id == PageOne);
            Assert.Empty(await scene.PulledAsync(scene.Cleo));
        }

        [RequiresDatabaseFact]
        public async Task Nothing_is_written_into_a_shared_notebook_the_owner_has_deleted_or_put_in_the_trash()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("stroke", New(90), PageOne, StrokeJson)));

            await scene.PushAsync(scene.AsAda, Row("notebook", Shared, Folder, """{"title":"Brüche","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z","trashedAt":"2026-11-29T08:00:00Z"}"""));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("stroke", New(91), PageOne, StrokeJson), Row("page", New(92), Shared, """{"sort":"y"}"""), Gone("stroke", New(90), PageOne)));
            Assert.Null(await scene.RowAsync("stroke", New(91)));

            await scene.PushAsync(scene.AsAda, Row("notebook", Shared, Folder, """{"title":"Brüche","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z"}"""));
            await scene.PushAsync(scene.AsAda, Gone("notebook", Shared, Folder));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("stroke", New(93), PageOne, StrokeJson)));
        }

        [RequiresDatabaseFact]
        public async Task A_writer_keeps_the_file_under_a_page_and_cannot_drop_it_or_swap_it()
        {
            await using var scene = await Scene.StartAsync();
            var pdf = FileCover.ToString().ToUpperInvariant();
            await scene.PushAsync(scene.AsAda, Row("page", PageTwo, Shared, $$$"""{"sort":"b","heading":"Seite zwei","content":{"type":"pdf","assetID":"{{{pdf}}}"}}"""));
            await scene.ShareAsync(Shared, scene.Cleo, "write");

            // without the file, with another file, with the file under another name of the key: nothing is taken
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, """{"sort":"b","heading":"Ohne"}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, $$$"""{"sort":"b","content":{"type":"pdf","assetID":"{{{FilePrivate}}}"}}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, $$$"""{"sort":"b","content":{"type":"pdf","assetID":"{{{pdf}}}"},"paper":{"assetID":"{{{FilePrivate}}}"}}""")));
            // the same file (in any case) with a new heading is taken, and a page of the writer with no file as before
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, $$$"""{"sort":"b","heading":"Neu","content":{"type":"pdf","assetID":"{{{FileCover.ToString().ToLowerInvariant()}}}"}}""")));
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("page", New(95), Shared, """{"sort":"c"}""")));
        }

        [RequiresDatabaseFact]
        public async Task A_writer_adds_a_new_ordinary_page_with_content_and_paper_but_not_one_that_names_a_file()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");

            // the iPad sends {"type":"drawing"} with every new page; a paper of her own without a file is fine
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("page", New(96), Shared, """{"sort":"d","content":{"type":"drawing"},"paper":{"kind":"grid","spacing":1e999}}""")));
            // a new page that names a file (anywhere) is not taken
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", New(97), Shared, $$$"""{"sort":"e","content":{"type":"pdf","assetID":"{{{FilePrivate}}}"}}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", New(98), Shared, $$$"""{"sort":"f","content":{"type":"drawing"},"paper":{"assetID":"{{{FilePrivate}}}"}}""")));
        }

        [RequiresDatabaseFact]
        public async Task One_id_in_a_batch_never_gets_two_owners_a_row_under_the_id_of_a_shared_write_is_left_out()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");

            // the crafted batch: a page under Ada's shared notebook and a notebook of her own under the same id
            var accepted = await scene.PushAsync(scene.AsCleo,
                Row("page", New(96), Shared, """{"sort":"c"}"""),
                Row("notebook", New(96), null, """{"title":"Mein","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z"}"""));

            Assert.Equal(1, accepted);
            Assert.Equal(scene.Ada, (await scene.RowAsync("page", New(96)))!.Value.Owner);
            Assert.Null(await scene.RowAsync("notebook", New(96)));
            // Ada can still write the page: nothing of Cleo's stands under its id
            Assert.Equal(1, await scene.PushAsync(scene.AsAda, Row("page", New(96), Shared, """{"sort":"d"}""")));
        }

        [RequiresDatabaseFact]
        public async Task An_id_that_stands_under_two_kinds_is_not_written_by_a_writer_whichever_kind_she_names()
        {
            await using var scene = await Scene.StartAsync();
            await scene.ShareAsync(Shared, scene.Cleo, "write");
            // Ada's own rows: a page and an object under the one id
            Assert.Equal(2, await scene.PushAsync(scene.AsAda,
                Row("page", New(97), Shared, """{"sort":"e"}"""),
                Row("object", New(97), PageOne, """{"type":"text","text":"Hallo","x":1,"y":1,"width":10,"height":10}""")));

            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", New(97), Shared, """{"sort":"f"}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("object", New(97), PageOne, """{"type":"text","text":"Neu","x":1,"y":1,"width":10,"height":10}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Gone("object", New(97), PageOne)));
            Assert.Equal("e", (await scene.PullAllAsync(scene.Ada)).Changes.Single(record => record.Kind == "page" && record.Id == New(97)).Payload!.Value.GetProperty("sort").GetString());
            Assert.False((await scene.RowAsync("object", New(97)))!.Value.Deleted);
            // a page that has an id of its own is still written
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, """{"sort":"g"}""")));
        }

        [RequiresDatabaseFact]
        public async Task A_writer_cannot_move_the_file_of_a_page_to_another_place_or_rewrite_an_object_that_names_a_file_but_may_trash_and_delete()
        {
            await using var scene = await Scene.StartAsync();
            var pdf = FileCover.ToString();
            await scene.PushAsync(scene.AsAda, Row("page", PageTwo, Shared, $$$"""{"sort":"b","heading":"Seite zwei","content":{"type":"pdf","assetID":"{{{pdf}}}","pageIndex":2}}"""));
            await scene.PushAsync(scene.AsAda, Row("object", New(98), PageOne, $$$"""{"type":"image","assetID":"{{{pdf}}}","x":1,"y":1,"width":10,"height":10}"""));
            await scene.ShareAsync(Shared, scene.Cleo, "write");

            // the id is the same, the place is not: under `paper` instead of `content`, or with another page of the PDF
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, $$$"""{"sort":"b","paper":{"assetID":"{{{pdf}}}"}}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, $$$"""{"sort":"b","content":{"type":"pdf","assetID":"{{{pdf}}}","pageIndex":3}}""")));
            // the same subtree in another order of keys and numbers written another way is the same
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("page", PageTwo, Shared, $$$"""{"heading":"Neu","sort":"b","content":{"pageIndex":2.0,"assetID":"{{{pdf.ToUpperInvariant()}}}","type":"pdf"}}""")));

            // an object that names a file is not rewritten (nor moved to a text); deleting it is allowed
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("object", New(98), PageOne, """{"type":"text","text":"statt des Bildes","x":1,"y":1,"width":10,"height":10}""")));
            Assert.Equal(0, await scene.PushAsync(scene.AsCleo, Row("object", New(98), PageOne, $$$"""{"type":"image","assetID":"{{{pdf}}}","x":50,"y":50,"width":10,"height":10}""")));
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Gone("object", New(98), PageOne)));
            Assert.True((await scene.RowAsync("object", New(98)))!.Value.Deleted);

            // a page without a file may be trashed and deleted by her
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Row("page", New(99), Shared, """{"sort":"x","trashedAt":"2026-12-01T08:00:00Z"}""")));
            Assert.Equal(1, await scene.PushAsync(scene.AsCleo, Gone("page", New(99), Shared)));
            Assert.True((await scene.RowAsync("page", New(99)))!.Value.Deleted);
        }

        // ---------- files ----------

        [RequiresDatabaseFact]
        public async Task A_file_is_the_recipients_to_read_only_when_it_occurs_in_a_notebook_shared_with_her()
        {
            await using var scene = await Scene.StartAsync();
            await scene.Sync.PushAsync(new PushRequest(
            [
                Row("notebook", Shared, Folder, $$$"""{"title":"Brüche","type":"pages","template":"ruled","createdAt":"2026-11-01T08:00:00Z","cover":{"style":"image","colorA":"#112233","colorB":"#112233","assetID":"{{{FileCover.ToString().ToUpperInvariant()}}}"}}"""),
                Row("object", New(80), PagePrivate, $$"""{"type":"image","assetID":"{{FilePrivate}}","x":1,"y":1,"width":10,"height":10}"""),
            ]), scene.AsAda, null, default);

            Assert.Null(await scene.Shares.OwnerOfSharedAssetAsync(scene.Bea, FileCover, default));
            await scene.ShareAsync(Shared, scene.Bea, "read");

            Assert.Equal(scene.Ada, await scene.Shares.OwnerOfSharedAssetAsync(scene.Bea, FileCover, default));
            Assert.Null(await scene.Shares.OwnerOfSharedAssetAsync(scene.Bea, FilePrivate, default));
            Assert.Null(await scene.Shares.OwnerOfSharedAssetAsync(scene.Cleo, FileCover, default));
        }
    }
}
