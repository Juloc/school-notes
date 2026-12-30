using System.Collections.Concurrent;
using Base.Accounts;
using JuNotes.Backend.Assets;
using JuNotes.Backend.Data.Sync;
using JuNotes.Backend.Service;
using Npgsql;

namespace JuNotes.Frontend.Admin
{
    // What the instance token stands for right now.
    public enum TokenState
    {
        // No account exists at all yet: everything is as it was and the rows belong to nobody (until the first account claims them).
        Ownerless,

        // A person: the first administrator, written down once and read from there ever after.
        Person,

        // The person written down is gone, blocked or no longer active, or no administrator exists although accounts do: the token opens nothing, and nobody else is chosen.
        Refused,

        // The giving of the old rows to the person did not work (it is logged and tried again at the next start): the door says so instead of working with rows nobody owns.
        Pending,
    }

    // Privileged: may use what the server holds only once for everybody (the AI of the installation and its daily limit, the school news and the state of the school feed, the archive of Paperless). That is the person
    // the shared token was written down for (and the shared token itself), and the administrators; a member's device is not, until those things are per person (milestone 4 to 6).
    public sealed record TokenOwner(TokenState State, SyncOwner? Person = null, bool Privileged = false);

    // A connection of its own without a time limit for the work that may take long on a big table: the claim and the upgrade of the schema.
    public sealed record MaintenanceData(NpgsqlDataSource Source);

    // Who the instance token of the iPad app stands for: the first administrator, as long as the app knows no token per person (milestone 3). The person is written down once
    // (a line in app_instance_settings, key token_owner) and read from there; it is never chosen again, also not when that person is demoted, blocked or deleted: then the token
    // opens nothing (401), because the iPad would otherwise write as somebody else. Rows and files that belong to nobody yet (everything made before the first account existed)
    // are given to that person once, in one statement on a connection without a time limit.
    public sealed partial class OwnerDirectory(NpgsqlDataSource data, MaintenanceData maintenance, AssetService assets, IHostApplicationLifetime lifetime, ILogger<OwnerDirectory> log) : IDisposable
    {
        private const string Key = "token_owner";
        private readonly SemaphoreSlim _gate = new(1, 1);
        private volatile bool _claimed;
        private volatile bool _failed;
        private volatile object? _pinned; // a boxed Guid: one reference, so a read never sees half of it

        // True when giving the old rows to their owner failed: the door of the app answers 503 until the server is restarted (the administration shows it).
        public bool ClaimFailed => _failed;

        public async Task<TokenOwner> TokenOwnerAsync(CancellationToken ct)
        {
            var pinned = await ReadPinAsync(ct);
            if (pinned is null)
            {
                if (!await AnyAccountAsync(ct))
                {
                    return new TokenOwner(TokenState.Ownerless, Privileged: true);
                }

                await using var first = data.CreateCommand("select id from users where 'admin' = any(roles) and state = 'active' and hub_ended_at is null and (totp_confirmed or hub_sub is not null) order by created_at, id limit 1");
                if (await first.ExecuteScalarAsync(ct) is not Guid candidate)
                {
                    return new TokenOwner(TokenState.Refused);
                }

                await using (var pin = data.CreateCommand("insert into app_instance_settings (key, value) values ($1, $2) on conflict (key) do nothing"))
                {
                    pin.Parameters.Add(new NpgsqlParameter { Value = Key });
                    pin.Parameters.Add(new NpgsqlParameter { Value = candidate.ToString() });
                    await pin.ExecuteNonQueryAsync(ct);
                }

                pinned = await ReadPinAsync(ct);
            }

            await using var who = data.CreateCommand("select name, case when hub_ended_at is null then state else 'ended' end from users where id = $1");
            who.Parameters.Add(new NpgsqlParameter { Value = pinned!.Value });
            await using var reader = await who.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct) || reader.GetString(1) != "active")
            {
                return new TokenOwner(TokenState.Refused);
            }

            var owner = new SyncOwner(pinned.Value, reader.GetString(0), "app-token", AdoptsUnowned: true);
            await reader.DisposeAsync();
            return await ClaimAsync(owner.Id, ct) ? new TokenOwner(TokenState.Person, owner, Privileged: true) : new TokenOwner(TokenState.Pending);
        }

        // The person behind a device token: always that person, whatever their role, and only their rows (the old rows without an owner are given to the pinned person alone).
        // The device does not depend on the pinned person: if the old token is refused (that person gone or blocked) the devices of everybody else keep working. Only while the
        // giving of the old rows to their owner has not worked (Pending) the door says 503 for devices too, as it does for the old token.
        public async Task<TokenOwner> ForDeviceAsync(DeviceHit device, CancellationToken ct)
        {
            if (_failed)
            {
                return new TokenOwner(TokenState.Pending);
            }

            if (!_claimed && (await TokenOwnerAsync(ct)).State == TokenState.Pending)
            {
                return new TokenOwner(TokenState.Pending);
            }

            var pinnedPerson = _pinned is Guid pinned && pinned == device.PersonId;
            return new TokenOwner(TokenState.Person, new SyncOwner(device.PersonId, device.PersonName, device.DeviceName, AdoptsUnowned: pinnedPerson), Privileged: pinnedPerson || device.IsAdmin);
        }

        // Called whenever somebody signs in or the server starts, so the claim does not wait for the first request of the app. It never fails the caller.
        public async Task EnsureClaimedAsync(CancellationToken ct)
        {
            if (_claimed || _failed)
            {
                return;
            }

            try
            {
                _ = await TokenOwnerAsync(ct);
            }
            catch (Exception error) when (error is NpgsqlException or InvalidOperationException)
            {
                LogFailed(log, error.Message);
            }
        }

        // The person the shared token stands for, once one is pinned; null before. Only reads: nothing is pinned or claimed by asking.
        public Task<Guid?> PinnedAsync(CancellationToken ct) => ReadPinAsync(ct);

        private async Task<Guid?> ReadPinAsync(CancellationToken ct)
        {
            await using var command = data.CreateCommand("select value from app_instance_settings where key = $1");
            command.Parameters.Add(new NpgsqlParameter { Value = Key });
            var pinned = await command.ExecuteScalarAsync(ct) is string text && Guid.TryParse(text, out var id) ? id : (Guid?)null;
            // Written once and never changed: kept, so a device of that person is known as theirs without asking again.
            _pinned = pinned is { } found ? found : _pinned;
            return pinned;
        }

        // Any account that can sign in, whatever its state: from then on the server is no longer "new".
        private async Task<bool> AnyAccountAsync(CancellationToken ct)
        {
            await using var command = data.CreateCommand("select exists (select 1 from users where totp_confirmed or hub_sub is not null)");
            return (bool)(await command.ExecuteScalarAsync(ct))!;
        }

        // One at a time; a failed claim is written to the log and not tried again before the next start (false: the door answers 503).
        private async Task<bool> ClaimAsync(Guid owner, CancellationToken ct)
        {
            if (_claimed)
            {
                return true;
            }

            if (_failed)
            {
                return false;
            }

            await _gate.WaitAsync(ct);
            try
            {
                if (_claimed)
                {
                    return true;
                }

                if (_failed)
                {
                    return false;
                }

                try
                {
                    // It runs until it is done or the program ends, not until the request that happened to start it gives up.
                    await SyncService.ClaimAsync(owner, maintenance.Source, lifetime.ApplicationStopping);
                    await assets.ClaimFilesAsync(owner, maintenance.Source, lifetime.ApplicationStopping);
                    _claimed = true;
                    return true;
                }
                catch (Exception error) when (error is NpgsqlException or IOException or InvalidOperationException)
                {
                    _failed = true;
                    LogFailed(log, error.Message);
                    return false;
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose() => _gate.Dispose();

        [LoggerMessage(Level = LogLevel.Error, Message = "Giving the rows without an owner to the first administrator failed. The app cannot sync until it works: fix the cause (see the message) and restart the server, it is tried again at the start: {Message}")]
        private static partial void LogFailed(ILogger logger, string message);
    }

    // The security log of the base takes the broken rules: who (the person), from which device, which rule, how many. At most one line a minute for each person and rule,
    // so a device that keeps sending the same thing cannot fill the log; the lines that were left out are counted in the next one.
    public sealed partial class SecurityLog(AuditStore audit, TimeProvider time, ILogger<SecurityLog> log) : ISecurityLog
    {
        private static readonly TimeSpan Gap = TimeSpan.FromMinutes(1);
        private readonly ConcurrentDictionary<(Guid, string), (DateTimeOffset Last, int Left)> _seen = new();

        public void RuleBroken(SyncOwner owner, string rule, int count)
        {
            var now = time.GetUtcNow();
            var key = (owner.Id, rule);
            var left = 0;
            var write = false;
            _seen.AddOrUpdate(
                key,
                _ =>
                {
                    write = true;
                    return (now, 0);
                },
                (_, old) =>
                {
                    if (now - old.Last >= Gap)
                    {
                        write = true;
                        left = old.Left;
                        return (now, 0);
                    }

                    write = false;
                    return (old.Last, old.Left + count);
                });
            if (!write)
            {
                return;
            }

            _ = WriteAsync(owner, rule, count, left);
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "The security log could not be written: {Message}")]
        private static partial void LogFailed(ILogger logger, string message);

        private async Task WriteAsync(SyncOwner owner, string rule, int count, int left)
        {
            try
            {
                var detail = $"{count} change(s) refused, device {owner.Device}" + (left > 0 ? $"; {left} more since the last line" : string.Empty);
                await audit.AddAsync(owner.Name, rule, null, detail);
            }
            catch (Exception error) when (error is NpgsqlException or InvalidOperationException)
            {
                LogFailed(log, error.Message);
            }
        }
    }
}

namespace JuNotes.Frontend.Admin
{
    // Wrong tokens are counted for each address. More than ten in a minute marks the address as "locked" for the rest of the minute: the door
    // then refuses every token from it, a right one too, until the minute is over (V1Door; another address is not touched, a device token is not either). The first lock of an address is written to the security log, and at most once an hour for the same address, so nobody can push the real entries
    // (sign-ins, new devices, password changes) out of the log. Never the token that was tried.
    public sealed class TokenBrake
    {
        private readonly Base.Web.RateLimit limit;
        private readonly TimeProvider time;
        private readonly HourlyLines _pairLines;
        private readonly HourlyLines _tokenLines;

        public TokenBrake(Base.Web.RateLimit limit, AuditStore audit, TimeProvider time, ILogger<TokenBrake>? log = null)
        {
            this.limit = limit;
            this.time = time;
            _pairLines = new HourlyLines(audit, log);
            _tokenLines = new HourlyLines(audit, log);
        }

        public const int FailuresPerMinute = 10;

        // Pairing is stricter (a code is short and nobody sends one all day): after this many wrong codes from an address even a right code is refused until the minute is over.
        public const int PairFailuresBeforeLock = 3;
        private static readonly TimeSpan LogGap = TimeSpan.FromHours(1);

        private readonly ConcurrentDictionary<string, DateTimeOffset> _locked = new();
        private readonly ConcurrentDictionary<string, DateTimeOffset> _logged = new();
        private readonly ConcurrentDictionary<string, DateTimeOffset> _pairLocked = new();
        private DateTimeOffset _swept;

        public bool IsLocked(string address) => _locked.TryGetValue(address, out var until) && until > time.GetUtcNow();

        // Seconds left of the lock of an address for pairing, 0 when it is free. Looked at before the code is looked at, and it counts nothing itself.
        public int PairWait(string address) => _pairLocked.TryGetValue(address, out var until) && until > time.GetUtcNow() ? (int)Math.Ceiling((until - time.GetUtcNow()).TotalSeconds) : 0;

        // A wrong code from this address. The third one in a minute locks the address for the rest of that minute, and the lock is written to the log (once an hour for an address).
        public void PairFailed(string address)
        {
            var now = time.GetUtcNow();
            Sweep(now);
            if (limit.Allow("v1-pair", address, PairFailuresBeforeLock - 1, out var wait))
            {
                return;
            }

            _pairLocked[address] = now.AddSeconds(wait);
            if (!_logged.TryGetValue("pair|" + address, out var last) || now - last >= LogGap)
            {
                _logged["pair|" + address] = now;
                _pairLines.Write(now, address, "api.pair_refused", $"{PairFailuresBeforeLock} wrong pairing codes in a minute from this address (at most one line an hour for it)");
            }
        }

        public void Failed(string address)
        {
            var now = time.GetUtcNow();
            Sweep(now);
            if (limit.Allow("v1-token", address, FailuresPerMinute, out var wait))
            {
                return;
            }

            _locked[address] = now.AddSeconds(wait);
            if (!_logged.TryGetValue(address, out var last) || now - last >= LogGap)
            {
                _logged[address] = now;
                _tokenLines.Write(now, address, "api.token_refused", $"more than {FailuresPerMinute} wrong tokens in a minute from this address (at most one line an hour for it)");
            }
        }

        // Once an hour what has run out is forgotten, so the lists do not grow with every address that was ever locked.
        private void Sweep(DateTimeOffset now)
        {
            if (now - _swept < TimeSpan.FromHours(1))
            {
                return;
            }

            _swept = now;
            foreach (var (address, until) in _locked)
            {
                if (until <= now)
                {
                    _locked.TryRemove(address, out _);
                }
            }

            foreach (var (address, until) in _pairLocked)
            {
                if (until <= now)
                {
                    _pairLocked.TryRemove(address, out _);
                }
            }

            foreach (var (address, at) in _logged)
            {
                if (now - at >= LogGap)
                {
                    _logged.TryRemove(address, out _);
                }
            }
        }
    }

    // Lines of the log for locked addresses, with a budget: an address gets at most one line an hour (the callers see to that), and all addresses together at most three lines
    // an hour for one kind of event. What is left out is counted and written as one line when the next hour begins, so a flood of addresses cannot push the other entries out of
    // the log, and a person reading it still sees that it happened and how often.
    internal sealed partial class HourlyLines(AuditStore audit, ILogger? log)
    {
        public const int LinesPerHour = 3;
        private readonly object _gate = new();
        private DateTimeOffset _start;
        private int _used;
        private int _left;

        public void Write(DateTimeOffset now, string address, string evt, string detail)
        {
            int? summary = null;
            bool own;
            lock (_gate)
            {
                if (now - _start >= TimeSpan.FromHours(1))
                {
                    summary = _left > 0 ? _left : null;
                    _start = now;
                    _used = 0;
                    _left = 0;
                }

                own = _used < LinesPerHour;
                if (own)
                {
                    _used++;
                }
                else
                {
                    _left++;
                }
            }

            if (summary is { } many)
            {
                _ = TryAddAsync(evt + "_summary", null, $"{many} more address(es) were locked in the previous hour (only the first {LinesPerHour} an hour get a line of their own)");
            }

            if (own)
            {
                _ = TryAddAsync(evt, address, detail);
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "The security log could not be written: {Message}")]
        private static partial void LogFailed(ILogger logger, string message);

        private async Task TryAddAsync(string evt, string? address, string detail)
        {
            try
            {
                await audit.AddAsync("app-token", evt, address, detail);
            }
            catch (Exception error) when (error is NpgsqlException or InvalidOperationException)
            {
                if (log is not null)
                {
                    LogFailed(log, error.Message);
                }
            }
        }
    }
}
