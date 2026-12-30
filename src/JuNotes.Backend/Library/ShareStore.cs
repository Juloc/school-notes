using Npgsql;

namespace JuNotes.Backend.Library
{
    // A live share as the recipient's request meets it: whose notebook it is. Nothing here says what the notebook contains.
    public sealed record Share(Guid Id, Guid NotebookId, Guid OwnerId, string OwnerName, string Mode = ShareModes.Read)
    {
        public bool CanWrite => Mode == ShareModes.Write;
    }

    public static class ShareModes
    {
        public const string Read = "read";
        public const string Write = "write";

        public static bool Valid(string? mode) => mode is Read or Write;
    }

    // A share as its owner sees it.
    public sealed record ShareRecipient(Guid Id, Guid RecipientId, string RecipientName, DateTimeOffset CreatedAt, string Mode = ShareModes.Read);

    // The names list for the sharing dialog: the display name of a person and nothing else about them.
    public sealed record PersonName(Guid Id, string Name);

    public enum ShareOutcome
    {
        Created,
        AlreadyShared,
        ModeChanged,
        NotebookNotFound,
        RecipientNotFound,
        Self,
    }

    // Shares of single notebooks, for reading or for writing too (ARCHITECTURE 10.2; PLAN-1.0 H1, H2). Every question about a share is asked of the table each time and nothing is kept, so a revoked share is gone
    // with the next request. The shares of a person who is blocked are closed for as long as they are blocked (the person behind them keeps the notebooks, nobody reads them
    // through a share), and open again when the person is. Who may share: only the owner of the notebook, and only a notebook that is not deleted or in the trash.
    public sealed class ShareStore(NpgsqlDataSource data, TimeProvider time)
    {
        // The people one can share with: active people of this installation who can sign in, without the asker. Name and id only.
        public async Task<IReadOnlyList<PersonName>> PeopleAsync(Guid except, CancellationToken ct)
        {
            await using var command = data.CreateCommand("select id, name from users where state = 'active' and hub_ended_at is null and (totp_confirmed or hub_sub is not null) and id <> $1 order by lower(name), id");
            command.Parameters.Add(new NpgsqlParameter { Value = except });
            await using var reader = await command.ExecuteReaderAsync(ct);
            var list = new List<PersonName>();
            while (await reader.ReadAsync(ct))
            {
                list.Add(new PersonName(reader.GetGuid(0), reader.GetString(1)));
            }

            return list;
        }

        // The share is made (or found, when it is there already; with another mode it is changed). The names for the log come back with it.
        // Making a share gives the rows of the notebook a new place in the order of changes (under the lock of the sync, like a push), so the devices of the recipient
        // find them with the cursor they have (ARCHITECTURE 3a, "re-stamp"). The same when the mode changes: the root row says to the app whether it may write.
        public async Task<(ShareOutcome Outcome, ShareRecipient? Share)> CreateAsync(Guid owner, Guid notebook, Guid recipient, string mode, CancellationToken ct)
        {
            if (!ShareModes.Valid(mode))
            {
                throw new ArgumentException("A share is for reading or for writing.", nameof(mode));
            }

            await using var mine = data.CreateCommand("select exists (select 1 from entities where kind = 'notebook' and id = $1 and owner_id = $2 and not deleted and payload is not null and payload->>'trashedAt' is null)");
            mine.Parameters.Add(new NpgsqlParameter { Value = notebook });
            mine.Parameters.Add(new NpgsqlParameter { Value = owner });
            if (!(bool)(await mine.ExecuteScalarAsync(ct))!)
            {
                return (ShareOutcome.NotebookNotFound, null);
            }

            // After the notebook, so somebody who does not own it gets the 404 whatever they ask for.
            if (recipient == owner)
            {
                return (ShareOutcome.Self, null);
            }

            await using var who = data.CreateCommand("select name from users where id = $1 and state = 'active' and hub_ended_at is null and (totp_confirmed or hub_sub is not null)");
            who.Parameters.Add(new NpgsqlParameter { Value = recipient });
            if (await who.ExecuteScalarAsync(ct) is not string name)
            {
                return (ShareOutcome.RecipientNotFound, null);
            }

            await using var connection = await data.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using (var gate = new NpgsqlCommand("select pg_advisory_xact_lock($1)", connection, transaction) { Parameters = { new() { Value = JuNotes.Backend.Service.SyncService.PushLock } } })
            {
                await gate.ExecuteNonQueryAsync(ct);
            }

            var now = time.GetUtcNow();
            Guid id;
            var outcome = ShareOutcome.Created;
            await using (var live = new NpgsqlCommand("select id, mode, created_at from shares where notebook_id = $1 and recipient_id = $2 and owner_id = $3 and revoked_at is null", connection, transaction))
            {
                live.Parameters.Add(new NpgsqlParameter { Value = notebook });
                live.Parameters.Add(new NpgsqlParameter { Value = recipient });
                live.Parameters.Add(new NpgsqlParameter { Value = owner });
                await using var reader = await live.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    id = reader.GetGuid(0);
                    if (reader.GetString(1) == mode)
                    {
                        return (ShareOutcome.AlreadyShared, new ShareRecipient(id, recipient, name, reader.GetFieldValue<DateTimeOffset>(2), mode));
                    }

                    outcome = ShareOutcome.ModeChanged;
                }
                else
                {
                    id = Guid.NewGuid();
                }
            }

            if (outcome == ShareOutcome.ModeChanged)
            {
                await using var change = new NpgsqlCommand("update shares set mode = $2 where id = $1", connection, transaction);
                change.Parameters.Add(new NpgsqlParameter { Value = id });
                change.Parameters.Add(new NpgsqlParameter { Value = mode });
                await change.ExecuteNonQueryAsync(ct);
            }
            else
            {
                await using var insert = new NpgsqlCommand("insert into shares (id, notebook_id, owner_id, recipient_id, mode, created_at) values ($1, $2, $3, $4, $5, $6)", connection, transaction);
                insert.Parameters.Add(new NpgsqlParameter { Value = id });
                insert.Parameters.Add(new NpgsqlParameter { Value = notebook });
                insert.Parameters.Add(new NpgsqlParameter { Value = owner });
                insert.Parameters.Add(new NpgsqlParameter { Value = recipient });
                insert.Parameters.Add(new NpgsqlParameter { Value = mode });
                insert.Parameters.Add(new NpgsqlParameter { Value = now });
                await insert.ExecuteNonQueryAsync(ct);
            }

            // a new share needs the whole notebook again; a changed mode only the root
            var everything = outcome == ShareOutcome.Created;
            await using (var stamp = new NpgsqlCommand(
                "update entities set seq = nextval('change_seq') where owner_id = $1 and (kind = 'notebook' and id = $2" + (everything
                    ? " or kind = 'page' and parent_id = $2 or kind in ('stroke', 'object') and parent_id in (select id from entities where kind = 'page' and parent_id = $2 and owner_id = $1)"
                    : string.Empty) + ")", connection, transaction))
            {
                stamp.Parameters.Add(new NpgsqlParameter { Value = owner });
                stamp.Parameters.Add(new NpgsqlParameter { Value = notebook });
                await stamp.ExecuteNonQueryAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return (outcome, new ShareRecipient(id, recipient, name, now, mode));
        }

        // The live shares of one notebook of this owner, oldest first. (Whether the notebook is the owner's is for the caller to check.)
        public async Task<IReadOnlyList<ShareRecipient>> ForNotebookAsync(Guid owner, Guid notebook, CancellationToken ct)
        {
            await using var command = data.CreateCommand("select s.id, s.recipient_id, u.name, s.created_at, s.mode from shares s join users u on u.id = s.recipient_id where s.notebook_id = $1 and s.owner_id = $2 and s.revoked_at is null order by s.created_at, s.id");
            command.Parameters.Add(new NpgsqlParameter { Value = notebook });
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            await using var reader = await command.ExecuteReaderAsync(ct);
            var list = new List<ShareRecipient>();
            while (await reader.ReadAsync(ct))
            {
                list.Add(new ShareRecipient(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetString(4)));
            }

            return list;
        }

        // Takes a share back; only its owner can. The notebook and the name of the recipient come back for the log, or nothing when the share is not this owner's (or is gone already).
        // The place in the order of changes is noted (under the lock of the sync): the recipient's next pull deletes the notebook on her devices.
        public async Task<(Guid Notebook, string Recipient)?> RevokeAsync(Guid owner, Guid share, CancellationToken ct)
        {
            await using var connection = await data.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using (var gate = new NpgsqlCommand("select pg_advisory_xact_lock($1)", connection, transaction) { Parameters = { new() { Value = JuNotes.Backend.Service.SyncService.PushLock } } })
            {
                await gate.ExecuteNonQueryAsync(ct);
            }

            await using var command = new NpgsqlCommand("update shares s set revoked_at = $3, revoked_seq = nextval('change_seq') where s.id = $1 and s.owner_id = $2 and s.revoked_at is null returning s.notebook_id, (select name from users where id = s.recipient_id)", connection, transaction);
            command.Parameters.Add(new NpgsqlParameter { Value = share });
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            command.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow() });
            (Guid, string)? taken = null;
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                {
                    taken = (reader.GetGuid(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1));
                }
            }

            await transaction.CommitAsync(ct);
            return taken;
        }

        // The live shares made with this person (the notebook has to be still the sharer's, and the sharer still there).
        public async Task<IReadOnlyList<Share>> ForRecipientAsync(Guid recipient, CancellationToken ct)
        {
            await using var command = data.CreateCommand("select s.id, s.notebook_id, s.owner_id, u.name, s.mode from shares s join users u on u.id = s.owner_id and u.state = 'active' and u.hub_ended_at is null join entities e on e.id = s.notebook_id and e.kind = 'notebook' and e.owner_id = s.owner_id where s.recipient_id = $1 and s.revoked_at is null order by s.created_at, s.id");
            command.Parameters.Add(new NpgsqlParameter { Value = recipient });
            return await ReadSharesAsync(command, ct);
        }

        // The share that lets this person read this notebook, or nothing. Asked at every request.
        public async Task<Share?> FindAsync(Guid recipient, Guid notebook, CancellationToken ct)
        {
            await using var command = data.CreateCommand("select s.id, s.notebook_id, s.owner_id, u.name, s.mode from shares s join users u on u.id = s.owner_id and u.state = 'active' and u.hub_ended_at is null join entities e on e.id = s.notebook_id and e.kind = 'notebook' and e.owner_id = s.owner_id where s.recipient_id = $1 and s.notebook_id = $2 and s.revoked_at is null ");
            command.Parameters.Add(new NpgsqlParameter { Value = recipient });
            command.Parameters.Add(new NpgsqlParameter { Value = notebook });
            return (await ReadSharesAsync(command, ct)).FirstOrDefault();
        }

        // The share through which this person may read this page: the page has to lie in a notebook that is shared with them by the person who owns the page.
        public async Task<Share?> FindForPageAsync(Guid recipient, Guid page, CancellationToken ct)
        {
            await using var command = data.CreateCommand("select s.id, s.notebook_id, s.owner_id, u.name, s.mode from shares s join users u on u.id = s.owner_id and u.state = 'active' and u.hub_ended_at is null join entities p on p.kind = 'page' and p.parent_id = s.notebook_id and p.owner_id = s.owner_id join entities e on e.id = s.notebook_id and e.kind = 'notebook' and e.owner_id = s.owner_id where p.id = $2 and s.recipient_id = $1 and s.revoked_at is null ");
            command.Parameters.Add(new NpgsqlParameter { Value = recipient });
            command.Parameters.Add(new NpgsqlParameter { Value = page });
            return (await ReadSharesAsync(command, ct)).FirstOrDefault();
        }

        // Does this file occur in the shared notebook: as its cover, as the scan or PDF of one of its pages, as the paper of one (a template), or as a picture, sticker or recording on one of them? The notebook itself
        // has to be live: not deleted, not in the trash and not locked (DECISIONS 33: a locked notebook gives nobody a file, so a file seen before the lock is a 404 after it); rows in the trash and
        // deleted rows do not count either. Whether the file belongs to the owner is for the caller to check (a notebook can name any id).
        public async Task<bool> AssetInNotebookAsync(Guid owner, Guid notebook, Guid asset, CancellationToken ct)
        {
            await using var command = data.CreateCommand("""
                select exists (
                    select 1 from entities n
                    where n.kind = 'notebook' and n.id = $2 and n.owner_id = $1 and not n.deleted and n.payload->>'trashedAt' is null and coalesce(n.payload->>'locked', 'false') <> 'true'
                      and (lower(n.payload->'cover'->>'assetID') = $3
                        or exists (select 1 from entities p
                                   where p.kind = 'page' and p.parent_id = n.id and p.owner_id = $1 and not p.deleted and p.payload->>'trashedAt' is null and (lower(p.payload->'content'->>'assetID') = $3 or lower(p.payload->'paper'->>'assetID') = $3))
                        or exists (select 1 from entities o join entities p on p.id = o.parent_id and p.kind = 'page' and p.owner_id = $1
                                   where o.kind = 'object' and o.owner_id = $1 and p.parent_id = n.id and not o.deleted and not p.deleted and p.payload->>'trashedAt' is null and lower(o.payload->>'assetID') = $3)))
                """);
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            command.Parameters.Add(new NpgsqlParameter { Value = notebook });
            command.Parameters.Add(new NpgsqlParameter { Value = asset.ToString("D") });
            return (bool)(await command.ExecuteScalarAsync(ct))!;
        }

        // Is this file of the owner used only in locked notebooks (it occurs in at least one and in no unlocked one)? DECISIONS 33: a locked notebook gives no content on the web, also not to its owner,
        // so such a file is not served by id. A file no notebook uses is not "in a locked notebook" and stays the owner's.
        public async Task<bool> OnlyInLockedNotebooksAsync(Guid owner, Guid asset, CancellationToken ct)
        {
            await using var command = data.CreateCommand("""
                with refs as (
                    select n.id as notebook_id from entities n
                    where n.kind = 'notebook' and n.owner_id = $1 and not n.deleted and lower(n.payload->'cover'->>'assetID') = $2
                  union
                    select p.parent_id from entities p
                    where p.kind = 'page' and p.owner_id = $1 and not p.deleted and (lower(p.payload->'content'->>'assetID') = $2 or lower(p.payload->'paper'->>'assetID') = $2)
                  union
                    select p.parent_id from entities o join entities p on p.id = o.parent_id and p.kind = 'page' and p.owner_id = $1
                    where o.kind = 'object' and o.owner_id = $1 and not o.deleted and not p.deleted and lower(o.payload->>'assetID') = $2),
                 books as (
                    select coalesce(n.payload->>'locked', 'false') = 'true' as locked from refs r join entities n on n.id = r.notebook_id and n.kind = 'notebook' and n.owner_id = $1 and not n.deleted)
                select exists (select 1 from books where locked) and not exists (select 1 from books where not locked)
                """);
            command.Parameters.Add(new NpgsqlParameter { Value = owner });
            command.Parameters.Add(new NpgsqlParameter { Value = asset.ToString("D") });
            return (bool)(await command.ExecuteScalarAsync(ct))!;
        }

        // Whose file this is, when it occurs in a notebook that is shared with this person (the owner has to hold the file; the answer is nothing for any other file).
        public async Task<Guid?> OwnerOfSharedAssetAsync(Guid recipient, Guid asset, CancellationToken ct)
        {
            foreach (var share in await ForRecipientAsync(recipient, ct))
            {
                if (await AssetInNotebookAsync(share.OwnerId, share.NotebookId, asset, ct))
                {
                    return share.OwnerId;
                }
            }

            return null;
        }

        private static async Task<List<Share>> ReadSharesAsync(NpgsqlCommand command, CancellationToken ct)
        {
            await using var reader = await command.ExecuteReaderAsync(ct);
            var list = new List<Share>();
            while (await reader.ReadAsync(ct))
            {
                list.Add(new Share(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetString(4)));
            }

            return list;
        }
    }
}
