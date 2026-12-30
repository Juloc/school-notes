using System.Text.Json;
using JuNotes.Backend.Data.Sync;
using Npgsql;
using NpgsqlTypes;

namespace JuNotes.Backend.Service
{
    // Strokes only ever get added or deleted; everything else is last write wins. Pushes run one at a time, so a higher seq is always committed later
    // and a device that pulled up to a cursor never misses a change below it.
    public sealed class SyncService(NpgsqlDataSource dataSource)
    {
        public const int MaxChanges = 500;
        public const int MaxPayloadBytes = 1_000_000;
        // The lock every push takes; whatever rewrites rows of a person outside a push (deleting a person's notes for good, resetting a notebook) takes it too.
        public const long PushLock = 7481237;

        public Task<PushResponse> PushAsync(PushRequest request, CancellationToken ct) => PushAsync(request, null, null, ct);

        // With a person: a row of somebody else is never touched, and a row may only hang under a parent that is the person's own. Such a change is left out, the rest of the
        // batch is stored, and `accepted` counts only what was taken: an error for the whole batch would block the app for good, because it sends the same batch again
        // (and a batch it was told was fine, it deletes). Nothing in the answer says which row it was. Without a person (no account exists yet) everything is as it was.
        public async Task<PushResponse> PushAsync(PushRequest request, SyncOwner? owner, ISecurityLog? log, CancellationToken ct)
        {
            Validate(request);

            await using var connection = await dataSource.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using (var gate = new NpgsqlCommand("select pg_advisory_xact_lock($1)", connection, transaction) { Parameters = { new() { Value = PushLock } } })
            {
                await gate.ExecuteNonQueryAsync(ct);
            }

            var skipped = new HashSet<int>();
            var sharedOwners = new Dictionary<int, Guid>();
            if (owner is { } person)
            {
                if (person.AdoptsUnowned)
                {
                    // Under the lock of this push: rows of this batch (and the parents it names) that nobody owns yet become the person's, so a push that meets the first claim
                    // half done neither loses its change nor leaves the row without an owner until the next start.
                    var ids = request.Changes.Select(change => change.Id).Concat(request.Changes.Where(change => change.ParentId is not null).Select(change => change.ParentId!.Value)).Distinct().ToArray();
                    await using var adopt = new NpgsqlCommand("update entities set owner_id = $1 where owner_id is null and id = any($2::uuid[])", connection, transaction);
                    adopt.Parameters.Add(new NpgsqlParameter { Value = person.Id });
                    adopt.Parameters.Add(new NpgsqlParameter { Value = ids, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                    await adopt.ExecuteNonQueryAsync(ct);
                }

                var foreignRows = await ForeignAsync(connection, transaction, request.Changes, person.Id, ct);
                var foreignParents = await ForeignParentsAsync(connection, transaction, request.Changes, person.Id, ct);
                var rowCount = 0;
                var parentCount = 0;
                // A row that hangs under a row of this batch that is itself somebody else's or under somebody else's goes with it (a page made in a shared notebook and the
                // strokes on it in one batch): otherwise the strokes would become the writer's own rows under the owner's page.
                var marked = new HashSet<int>();
                var markedIds = new HashSet<Guid>();
                for (var grew = true; grew;)
                {
                    grew = false;
                    for (var index = 0; index < request.Changes.Count; index++)
                    {
                        var change = request.Changes[index];
                        if (!marked.Contains(index) && (foreignRows.Contains(change.Id) || (change.ParentId is { } parent && (foreignParents.Contains(parent) || markedIds.Contains(parent)))))
                        {
                            marked.Add(index);
                            markedIds.Add(change.Id);
                            grew = true;
                        }
                    }
                }

                var candidates = marked.Order().ToList();

                // What is somebody else's may still be written where the owner shared the notebook for writing (PLAN-1.0 H2): the allowed changes are stored as the owner's rows.
                if (candidates.Count > 0)
                {
                    sharedOwners = await SharedWritesAsync(connection, transaction, request.Changes, candidates, person.Id, ct);
                }

                foreach (var index in candidates.Where(index => !sharedOwners.ContainsKey(index)))
                {
                    skipped.Add(index);
                    if (foreignRows.Contains(request.Changes[index].Id))
                    {
                        rowCount++;
                    }
                    else
                    {
                        parentCount++;
                    }
                }

                // One id, one owner within a batch: a change under the same id as a change that is written into somebody else's shared notebook, but is not itself such a write, is left out
                // (the same id once as a page of the owner's notebook and once as a row of the writer's own would give the id two owners, and the owner's rows under it would lock up).
                if (sharedOwners.Count > 0)
                {
                    var sharedIds = sharedOwners.Keys.Select(index => request.Changes[index].Id).ToHashSet();
                    for (var index = 0; index < request.Changes.Count; index++)
                    {
                        if (!sharedOwners.ContainsKey(index) && sharedIds.Contains(request.Changes[index].Id) && skipped.Add(index))
                        {
                            rowCount++;
                        }
                    }
                }

                if (rowCount > 0)
                {
                    log?.RuleBroken(person, SecurityRules.ForeignRow, rowCount);
                }

                if (parentCount > 0)
                {
                    log?.RuleBroken(person, SecurityRules.ForeignParent, parentCount);
                }
            }

            for (var index = 0; index < request.Changes.Count; index++)
            {
                if (!skipped.Contains(index))
                {
                    await Apply(connection, transaction, request.Changes[index], sharedOwners.TryGetValue(index, out var shareOwner) ? shareOwner : owner?.Id, owner?.Id, ct);
                }
            }

            // Seq is the highest seq among this person's own rows (a frozen field of the answer, the iPad does not use it: it takes the cursor of the pull). It is not the cursor of the pull.
            long seq;
            await using (var latest = new NpgsqlCommand("select coalesce(max(seq), 0) from entities where owner_id is not distinct from $1 and kind <> 'task'", connection, transaction))
            {
                latest.Parameters.Add(new NpgsqlParameter { Value = (object?)owner?.Id ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                seq = (long)(await latest.ExecuteScalarAsync(ct))!;
            }

            await transaction.CommitAsync(ct);
            return new PushResponse(request.Changes.Count - skipped.Count, seq);
        }

        public Task<PullResponse> PullAsync(long since, int limit, CancellationToken ct) => PullAsync(since, limit, null, ct);

        // Tasks (kind task) are never given: the iPad app does not know the kind yet.
        // With a person, what is theirs and the notebooks shared with them (PLAN-1.0 H1); without one (no account yet) everything, which is all there is.
        // A shared notebook comes as the notebook, its pages and what lies on them, rows that stay the owner's: the root row is changed on its way (it hangs at the top and says
        // who shared it and whether she may write), everything else is as the owner has it. Sharing gives the rows a new place in the order
        // of changes, so this one cursor finds them. A share that was taken back comes as one record that deletes the notebook (marked, so the device removes what it
        // fetched), at the place where it was taken back.
        public async Task<PullResponse> PullAsync(long since, int limit, Guid? owner, CancellationToken ct)
        {
            limit = Math.Clamp(limit, 1, MaxChanges);
            var records = new List<SyncRecord>();

            await using var command = dataSource.CreateCommand(owner is null ? OwnPull : SharedPull);
            command.Parameters.Add(new NpgsqlParameter { Value = since });
            command.Parameters.Add(new NpgsqlParameter { Value = limit + 1 });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var kind = reader.GetString(0);
                var payloadText = reader.IsDBNull(3) ? null : reader.GetString(3);
                var parent = reader.IsDBNull(2) ? (Guid?)null : reader.GetGuid(2);
                if (!reader.IsDBNull(6))
                {
                    // the root of a shared notebook
                    parent = null;
                    payloadText = SharedRoot(payloadText, reader.GetString(7), reader.GetString(6));
                }

                JsonElement? payload = payloadText is null ? null : JsonElement.Parse(payloadText);
                records.Add(new SyncRecord(kind, reader.GetGuid(1), parent, payload, reader.GetBoolean(4), reader.GetInt64(5)));
            }

            var more = records.Count > limit;
            if (more)
            {
                records.RemoveAt(records.Count - 1);
            }

            return new PullResponse(records, records.Count == 0 ? since : records[^1].Seq, more);
        }

        private const string OwnPull = "select kind, id, parent_id, payload::text, deleted, seq, null::text, null::text from entities where seq > $1 and owner_id is not distinct from $3 and kind <> 'task' order by seq limit $2";

        // Own rows; the root, the pages and what lies on the pages of the notebooks shared with the person (the owner has to be active, the share live); the pages that left such a notebook
        // (one deletion each, at the place where they left); the notebooks taken back.
        private const string SharedPull = """
            with shared as (
                select s.notebook_id, s.owner_id, s.mode, u.name as owner_name
                from shares s join users u on u.id = s.owner_id and u.state = 'active' and u.hub_ended_at is null
                where s.recipient_id = $3 and s.revoked_at is null)
            select kind, id, parent_id, payload::text, deleted, seq, mode, owner_name from (
                select kind, id, parent_id, payload, deleted, seq, null::text as mode, null::text as owner_name from entities where seq > $1 and owner_id = $3 and kind <> 'task'
              union all
                select e.kind, e.id, e.parent_id, e.payload, e.deleted, e.seq, m.mode, m.owner_name
                from shared m join entities e on e.kind = 'notebook' and e.id = m.notebook_id and e.owner_id = m.owner_id and e.seq > $1
              union all
                select e.kind, e.id, e.parent_id, e.payload, e.deleted, e.seq, null, null
                from shared m join entities e on e.kind = 'page' and e.parent_id = m.notebook_id and e.owner_id = m.owner_id and e.seq > $1
              union all
                select c.kind, c.id, c.parent_id, c.payload, c.deleted, c.seq, null, null
                from shared m
                join entities p on p.kind = 'page' and p.parent_id = m.notebook_id and p.owner_id = m.owner_id
                join entities c on c.parent_id = p.id and c.kind in ('stroke', 'object') and c.owner_id = m.owner_id and c.seq > $1
              union all
                select 'page', d.page_id, d.notebook_id, null, true, d.seq, null, null
                from shared m join page_departures d on d.notebook_id = m.notebook_id and d.owner_id = m.owner_id and d.seq > $1
              union all
                select 'notebook', r.notebook_id, null, '{"sharedRevoked":true}'::jsonb, true, r.revoked_seq, null, null
                from shares r
                where r.recipient_id = $3 and r.revoked_at is not null and r.revoked_seq > $1
                  and not exists (select 1 from shares l where l.recipient_id = r.recipient_id and l.notebook_id = r.notebook_id and l.revoked_at is null)
            ) rows order by seq limit $2
            """;

        // The root row of a shared notebook as the recipient gets it: who shared it and whether she may write. (A notebook in the owner's trash stays so: the device hides it, as the web does.)
        internal static string? SharedRoot(string? payload, string ownerName, string mode)
        {
            var node = payload is null ? new System.Text.Json.Nodes.JsonObject() : System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsObject();
            node["sharedBy"] = ownerName;
            node["shareMode"] = mode;
            return node.ToJsonString();
        }

        // Gives every row that has no owner yet to the first administrator: one statement, and nothing to do once it has run (the partial index holds only unowned rows).
        // The caller names the connection: it may take long on a big table and is not held to the time limit of the web.
        public static async Task ClaimAsync(Guid owner, NpgsqlDataSource source, CancellationToken ct)
        {
            await using var connection = await source.OpenConnectionAsync(ct);
            await using var claim = new NpgsqlCommand("update entities set owner_id = $1 where owner_id is null", connection) { CommandTimeout = 0 };
            claim.Parameters.Add(new NpgsqlParameter { Value = owner });
            await claim.ExecuteNonQueryAsync(ct);
        }

        // Ids of this batch that already stand in the table, under any kind, and belong to somebody else: nobody puts a row under an id that somebody else uses.
        private static async Task<HashSet<Guid>> ForeignAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<SyncChange> changes, Guid owner, CancellationToken ct)
        {
            var found = new HashSet<Guid>();
            await using var command = new NpgsqlCommand("select distinct id from entities where id = any($1::uuid[]) and owner_id is distinct from $2", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = changes.Select(change => change.Id).Distinct().ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                found.Add(reader.GetGuid(0));
            }

            return found;
        }

        // Parents named in this batch that exist and belong to somebody else (of any kind: an id that is somebody else's under any kind is not to be hung under).
        private static async Task<HashSet<Guid>> ForeignParentsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<SyncChange> changes, Guid owner, CancellationToken ct)
        {
            var found = new HashSet<Guid>();
            var parents = changes.Where(change => change.ParentId is not null).Select(change => change.ParentId!.Value).Distinct().ToArray();
            if (parents.Length == 0)
            {
                return found;
            }

            await using var command = new NpgsqlCommand("select distinct id from entities where id = any($1::uuid[]) and owner_id is distinct from $2", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = parents, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                found.Add(reader.GetGuid(0));
            }

            return found;
        }

        internal static void Validate(PushRequest request)
        {
            if (request.Changes is null || request.Changes.Count == 0)
            {
                throw new SyncValidationException("A push needs at least one change.");
            }

            if (request.Changes.Count > MaxChanges)
            {
                throw new SyncValidationException($"A push holds at most {MaxChanges} changes.");
            }

            foreach (var change in request.Changes)
            {
                // a `null` in the list of a body is a bad body (400), not a crash
                if (change is null)
                {
                    throw new SyncValidationException("A change is missing.");
                }

                if (!EntityKinds.All.Contains(change.Kind))
                {
                    throw new SyncValidationException($"Unknown kind '{change.Kind}'.");
                }

                if (change.Id == Guid.Empty)
                {
                    throw new SyncValidationException("Every change needs an id.");
                }

                if ((change.Kind is EntityKinds.Page or EntityKinds.Stroke or EntityKinds.Grade or EntityKinds.Card or EntityKinds.PageObject) && change.ParentId is null)
                {
                    throw new SyncValidationException($"A {change.Kind} needs a parent.");
                }

                if (!change.Deleted && change.Payload is null)
                {
                    throw new SyncValidationException("A change that is not a deletion needs a payload.");
                }

                // What every reader of the notes expects of a payload: a JSON object. Anything else (a number, a list, a text) would make the lists of its owner fail.
                if (change.Payload is { ValueKind: not JsonValueKind.Object })
                {
                    throw new SyncValidationException("A payload must be an object.");
                }

                if (change.Payload is { } payload && System.Text.Encoding.UTF8.GetByteCount(payload.GetRawText()) > MaxPayloadBytes)
                {
                    throw new SyncValidationException("A payload is larger than 1 MB.");
                }
            }
        }

        private static async Task Apply(NpgsqlConnection connection, NpgsqlTransaction transaction, SyncChange change, Guid? owner, Guid? author, CancellationToken ct)
        {
            // A page that moves to another notebook takes what lies on it along in the order of changes, so a recipient of the notebook it joins (or leaves) is told about it.
            if (change.Kind == EntityKinds.Page && owner is not null)
            {
                // A page that leaves a notebook that is shared is written down with its place in the order of changes: the recipients' pull answers it with a deletion of the page
                // (SharedPull), so the page does not stay on their devices. What lies on the page is hidden with it; the new notebook is not theirs unless it is shared with them too.
                await using var left = new NpgsqlCommand(
                    "insert into page_departures (page_id, notebook_id, owner_id, seq) select pg.id, pg.parent_id, pg.owner_id, nextval('change_seq') from entities pg "
                    + "where pg.kind = 'page' and pg.id = $1 and pg.owner_id = $3 and pg.parent_id is not null and pg.parent_id is distinct from $2 "
                    + "and exists (select 1 from shares s where s.notebook_id = pg.parent_id and s.revoked_at is null)", connection, transaction);
                left.Parameters.Add(new NpgsqlParameter { Value = change.Id });
                left.Parameters.Add(new NpgsqlParameter { Value = (object?)change.ParentId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                left.Parameters.Add(new NpgsqlParameter { Value = owner });
                await left.ExecuteNonQueryAsync(ct);

                await using var move = new NpgsqlCommand(
                    "update entities c set seq = nextval('change_seq') from entities pg where pg.kind = 'page' and pg.id = $1 and pg.owner_id = $3 and c.parent_id = pg.id and c.kind in ('stroke', 'object') "
                    + "and pg.parent_id is distinct from $2 and exists (select 1 from shares s where s.revoked_at is null and (s.notebook_id = pg.parent_id or s.notebook_id = $2))", connection, transaction);
                move.Parameters.Add(new NpgsqlParameter { Value = change.Id });
                move.Parameters.Add(new NpgsqlParameter { Value = (object?)change.ParentId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
                move.Parameters.Add(new NpgsqlParameter { Value = owner });
                await move.ExecuteNonQueryAsync(ct);
            }

            // A stroke that exists stays as it is unless this deletes it; other kinds take the new values unless nothing would change.
            var conflict = change.Kind == EntityKinds.Stroke
                ? "on conflict (kind, id) do update set deleted = true, changed_by = excluded.changed_by, seq = nextval('change_seq') where excluded.deleted and not entities.deleted and entities.owner_id is not distinct from excluded.owner_id"
                : "on conflict (kind, id) do update set parent_id = excluded.parent_id, payload = excluded.payload, deleted = excluded.deleted, changed_by = excluded.changed_by, seq = nextval('change_seq') "
                    + "where entities.owner_id is not distinct from excluded.owner_id and (entities.parent_id, entities.payload, entities.deleted) is distinct from (excluded.parent_id, excluded.payload, excluded.deleted)";

            await using var command = new NpgsqlCommand(
                "insert into entities (kind, id, parent_id, payload, deleted, seq, owner_id, changed_by) values ($1, $2, $3, $4, $5, nextval('change_seq'), $6, $7) " + conflict, connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = change.Kind });
            command.Parameters.Add(new NpgsqlParameter { Value = change.Id });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)change.ParentId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = change.Payload is { } payload ? payload.GetRawText() : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb });
            command.Parameters.Add(new NpgsqlParameter { Value = change.Deleted });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)owner ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = (object?)author ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            await command.ExecuteNonQueryAsync(ct);
        }

        // Which of the changes (by index) that touch rows or parents of somebody else are allowed because the owner shared the notebook with this person for writing, and whose
        // rows they are. Only pages, strokes and objects, and only inside such a notebook: never the notebook itself, never a row that would go to a place outside it, never
        // something that names a file (a file of the writer would not be readable for the owner). A page made in this batch counts for the strokes of the same batch.
        private static async Task<Dictionary<int, Guid>> SharedWritesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<SyncChange> changes, List<int> candidates, Guid person, CancellationToken ct)
        {
            var allowed = new Dictionary<int, Guid>();

            // the notebooks this person may write in, with their owners (not a notebook the owner deleted or put in the trash: nothing is written into it)
            var notebooks = new Dictionary<Guid, Guid>();
            await using (var shares = new NpgsqlCommand("select s.notebook_id, s.owner_id from shares s join users u on u.id = s.owner_id and u.state = 'active' and u.hub_ended_at is null join entities e on e.kind = 'notebook' and e.id = s.notebook_id and e.owner_id = s.owner_id and not e.deleted and e.payload->>'trashedAt' is null where s.recipient_id = $1 and s.revoked_at is null and s.mode = 'write'", connection, transaction))
            {
                shares.Parameters.Add(new NpgsqlParameter { Value = person });
                await using var reader = await shares.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    notebooks[reader.GetGuid(0)] = reader.GetGuid(1);
                }
            }

            if (notebooks.Count == 0)
            {
                return allowed;
            }

            // what stands in the table for the ids and parents named here: kind, parent, owner
            var named = candidates.SelectMany(index => new[] { changes[index].Id, changes[index].ParentId ?? Guid.Empty }).Where(id => id != Guid.Empty).Distinct().ToArray();
            // (the key is kind and id: the table allows one id under several kinds, and a change is judged by the row of its own kind)
            var rows = new Dictionary<(string Kind, Guid Id), (Guid? Parent, Guid? Owner, string? Payload)>();
            await using (var found = new NpgsqlCommand("select id, kind, parent_id, owner_id, case when kind in ('page', 'object') then payload::text end from entities where id = any($1::uuid[])", connection, transaction))
            {
                found.Parameters.Add(new NpgsqlParameter { Value = named, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                await using var reader = await found.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows[(reader.GetString(1), reader.GetGuid(0))] = (reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.IsDBNull(3) ? null : reader.GetGuid(3), reader.IsDBNull(4) ? null : reader.GetString(4));
                }
            }

            // the pages in such notebooks (in the table, and the ones this batch makes) with the owner of their notebook
            var pages = new Dictionary<Guid, Guid>();
            foreach (var ((kind, id), row) in rows)
            {
                if (kind == EntityKinds.Page && row.Parent is { } notebook && notebooks.TryGetValue(notebook, out var notebookOwner) && row.Owner == notebookOwner)
                {
                    pages[id] = notebookOwner;
                }
            }

            // another kind under the id of a change: nothing is written there
            bool OtherKindStands(SyncChange change) => rows.Keys.Any(key => key.Id == change.Id && key.Kind != change.Kind);

            // pages first, so the strokes of the same batch find them
            foreach (var index in candidates.Where(index => changes[index].Kind == EntityKinds.Page))
            {
                var change = changes[index];
                if (change.ParentId is not { } notebook || !notebooks.TryGetValue(notebook, out var owner))
                {
                    continue;
                }

                // A file the page names stays as the owner has it: a new page names none, and a page that exists keeps exactly the files it names (a writer neither adds one nor drops
                // the PDF or the scan under the page).
                if (OtherKindStands(change) || !SameFiles(change.Payload, rows.TryGetValue((EntityKinds.Page, change.Id), out var stored) ? stored.Payload : null))
                {
                    continue;
                }

                // a page that exists has to be in such a notebook of the same owner already (no taking pages out of other places)
                if (rows.ContainsKey((EntityKinds.Page, change.Id)) && !(pages.TryGetValue(change.Id, out var current) && current == owner))
                {
                    continue;
                }

                allowed[index] = owner;
                pages[change.Id] = owner;
            }

            foreach (var index in candidates.Where(index => changes[index].Kind is EntityKinds.Stroke or EntityKinds.PageObject))
            {
                var change = changes[index];
                if (change.ParentId is not { } page || !pages.TryGetValue(page, out var owner) || NamesAFile(change.Payload) || OtherKindStands(change))
                {
                    continue;
                }

                // a row that exists has to be of this owner and on a page of such a notebook already; an object that names a file keeps it (it may be deleted, not rewritten)
                if (rows.TryGetValue((change.Kind, change.Id), out var existing)
                    && (!(existing.Owner == owner && existing.Parent is { } at && pages.ContainsKey(at))
                        || (change.Kind == EntityKinds.PageObject && !change.Deleted && existing.Payload is not null && NamesAFile(JsonElement.Parse(existing.Payload)))))
                {
                    continue;
                }

                allowed[index] = owner;
            }

            return allowed;
        }

        // What a page change of a writer has to keep as the stored page has it: the `content` and the `paper` subtrees (the PDF, the scan, the paper under the page), compared as values
        // (order of keys, the case of an assetID and the way a number is written do not matter), and the files named anywhere else in the payload. Moving an id from one place to
        // another, or to a page that had none there, is a change.
        internal static bool SameFiles(JsonElement? payload, string? stored)
        {
            // a new page (nothing stored): it may name no file; its content and paper (the iPad sends {"type":"drawing"}) are not compared
            if (stored is null)
            {
                return !NamesAFile(payload);
            }

            JsonElement? kept = JsonElement.Parse(stored);
            var wanted = new List<string>();
            var keptIds = new List<string>();
            Collect(payload, wanted);
            Collect(kept, keptIds);

            return wanted.Order(StringComparer.Ordinal).SequenceEqual(keptIds.Order(StringComparer.Ordinal))
                && Canonical(Subtree(payload, "content")) == Canonical(Subtree(kept, "content"))
                && Canonical(Subtree(payload, "paper")) == Canonical(Subtree(kept, "paper"));

            static JsonElement? Subtree(JsonElement? node, string name) =>
                node is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

            static string Canonical(JsonElement? node)
            {
                if (node is not { } element)
                {
                    return "-";
                }

                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        return "{" + string.Join(",", element.EnumerateObject()
                            .Select(property => property.Name.Equals("assetID", StringComparison.OrdinalIgnoreCase)
                                ? ("assetid", property.Value.ValueKind == JsonValueKind.String ? Quote(property.Value.GetString()!.ToLowerInvariant()) : Canonical(property.Value))
                                : (property.Name, Canonical(property.Value)))
                            .OrderBy(pair => pair.Item1, StringComparer.Ordinal).Select(pair => Quote(pair.Item1) + ":" + pair.Item2)) + "}";
                    case JsonValueKind.Array:
                        return "[" + string.Join(",", element.EnumerateArray().Select(item => Canonical(item))) + "]";
                    case JsonValueKind.String:
                        return Quote(element.GetString()!);
                    case JsonValueKind.Number:
                        return element.TryGetDouble(out var number) && double.IsFinite(number) ? number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : element.GetRawText();
                    default:
                        return element.GetRawText();
                }
            }

            static string Quote(string text) => JsonSerializer.Serialize(text);

            static void Collect(JsonElement? node, List<string> into)
            {
                if (node is not { } element)
                {
                    return;
                }

                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        foreach (var property in element.EnumerateObject())
                        {
                            if (property.Name.Equals("assetID", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind != JsonValueKind.Null)
                            {
                                into.Add(property.Value.ToString().ToLowerInvariant());
                            }
                            else
                            {
                                Collect(property.Value, into);
                            }
                        }

                        break;
                    case JsonValueKind.Array:
                        foreach (var item in element.EnumerateArray())
                        {
                            Collect(item, into);
                        }

                        break;
                }
            }
        }

        // Does the payload name a file anywhere (a picture, a scan, a paper)?
        private static bool NamesAFile(JsonElement? payload)
        {
            static bool Walk(JsonElement element)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        foreach (var property in element.EnumerateObject())
                        {
                            if (property.Name.Equals("assetID", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind != JsonValueKind.Null)
                            {
                                return true;
                            }

                            if (Walk(property.Value))
                            {
                                return true;
                            }
                        }

                        return false;
                    case JsonValueKind.Array:
                        return element.EnumerateArray().Any(Walk);
                    default:
                        return false;
                }
            }

            return payload is { } value && Walk(value);
        }
    }
}
