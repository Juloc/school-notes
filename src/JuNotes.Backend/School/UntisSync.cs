using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Accounts;
using Microsoft.Extensions.Logging;

namespace JuNotes.Backend.School
{
    /// <summary>The words of an outcome; also what is stored as the last error.</summary>
    public static class UntisProblems
    {
        public const string KeyRefused = "key_refused";
        public const string KeyLost = "key_lost";
        public const string SchoolUnknown = "school_unknown";
        public const string Unreachable = "unreachable";
        public const string NoRight = "no_right";
        public const string Clock = "clock";
        public const string NotConnected = "not_connected";
        public const string TooSoon = "too_soon";

        /// <summary>After one of these nothing is fetched until the person connects anew.</summary>
        public static bool IsFinal(string? problem) => problem is KeyRefused or KeyLost;

        public static string Of(UntisFailure failure) => failure switch
        {
            UntisFailure.KeyRefused => KeyRefused,
            UntisFailure.SchoolUnknown => SchoolUnknown,
            UntisFailure.NoRight => NoRight,
            UntisFailure.ClockWrong => Clock,
            _ => Unreachable,
        };
    }

    /// <summary>Null <c>Problem</c>: it worked. <c>WaitSeconds</c> for <see cref="UntisProblems.TooSoon"/>.</summary>
    public sealed record UntisOutcome(string? Problem = null, int WaitSeconds = 0)
    {
        public static readonly UntisOutcome Done = new();
    }

    /// <summary>
    /// Everything that asks Untis: connecting (with one real fetch), "Jetzt holen", the planned fetches and disconnecting. One run at a time for a person. Nothing here logs or returns the key, a user name or a
    /// text of the service.
    /// </summary>
    public sealed partial class UntisSync(UntisClient client, UntisStore store, RowSecret secrets, SchoolOptions options, TimeProvider time, ILogger<UntisSync> logger)
    {
        public static readonly TimeSpan ByHand = TimeSpan.FromMinutes(5);

        private const string Sealed = "untis_connections.key_sealed";

        // The span of the timetable: the week behind and the four ahead, so that holidays end inside it.
        private const int DaysBack = 7;
        private const int DaysAhead = 28;
        private const int ExamDays = 90;

        /// <summary>How long a run keeps the connection for itself: if its outcome is never stored (the database fails, the server stops), Untis is asked again only after this.</summary>
        public static readonly TimeSpan Claim = TimeSpan.FromMinutes(60);

        private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _people = new();

        public async Task<UntisOutcome> ConnectAsync(Guid owner, UntisAccount account, CancellationToken ct)
        {
            var gate = await EnterAsync(owner, ct);
            try
            {
                var now = time.GetUtcNow();
                try
                {
                    var user = await client.UserDataAsync(account, ct);
                    var data = await FetchAsync(owner, account, user.Element, FetchKind.All, user.Names, now, ct);
                    var shift = TimeSpan.FromSeconds(RandomNumberGenerator.GetInt32((int)UntisPlan.MaxShift.TotalSeconds + 1));
                    var days = data.Events.Select(item => UntisPlan.DayOf(item.Start, options.Zone)).ToHashSet();
                    var next = UntisPlan.Next(now, days, now, shift, options.Zone);
                    await store.ConnectAsync(new UntisConnection(owner, account.Server, account.School, account.User, secrets.Seal(Sealed, owner, account.Key), user.Element, now, now, now, null, 0, next.At, next.Kind, shift), data, ct);
                    return UntisOutcome.Done;
                }
                catch (UntisException failure)
                {
                    LogFailed(logger, owner, failure.Failure, failure.Code);
                    return new UntisOutcome(UntisProblems.Of(failure.Failure));
                }
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>"Jetzt holen": at most every five minutes, and never again once the key was refused.</summary>
        public async Task<UntisOutcome> FetchNowAsync(Guid owner, CancellationToken ct)
        {
            var gate = await EnterAsync(owner, ct);
            try
            {
                if (await store.GetAsync(owner, ct) is not { } connection)
                {
                    return new UntisOutcome(UntisProblems.NotConnected);
                }

                if (UntisProblems.IsFinal(connection.LastError))
                {
                    return new UntisOutcome(connection.LastError);
                }

                var wait = connection.LastAttempt is { } last ? last + ByHand - time.GetUtcNow() : TimeSpan.Zero;
                return wait > TimeSpan.Zero
                    ? new UntisOutcome(UntisProblems.TooSoon, (int)Math.Ceiling(wait.TotalSeconds))
                    : await RunAsync(connection, FetchKind.All, byHand: true, ct);
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>Every connection whose planned time has come, one after the other. What goes wrong with one never keeps the others waiting, nor stops the worker.</summary>
        public async Task RunDueAsync(CancellationToken ct)
        {
            foreach (var due in await store.DueAsync(time.GetUtcNow(), ct))
            {
                var gate = await EnterAsync(due.Owner, ct);
                try
                {
                    // read again: the person may have fetched or disconnected while the ones before were asked
                    if (await store.GetAsync(due.Owner, ct) is { NextTry: { } next } connection && next <= time.GetUtcNow())
                    {
                        await RunAsync(connection, connection.NextKind, byHand: false, ct);
                    }
                }
                catch (Exception failure) when (failure is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // the claim of the run holds: the next try is an hour away, not a minute
                    LogBroken(logger, due.Owner, failure.GetType().Name);
                }
                finally
                {
                    gate.Release();
                }
            }
        }

        public async Task DisconnectAsync(Guid owner, CancellationToken ct) => await store.DeleteAsync(owner, ct);

        private async Task<SemaphoreSlim> EnterAsync(Guid owner, CancellationToken ct)
        {
            var gate = _people.GetOrAdd(owner, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            return gate;
        }

        private async Task<UntisOutcome> RunAsync(UntisConnection connection, FetchKind kind, bool byHand, CancellationToken ct)
        {
            var now = time.GetUtcNow();

            // the next try is written before Untis is asked, so a run that ends without its outcome cannot ask again every minute
            if (!await store.ClaimAsync(connection, now, byHand ? connection.NextTry : now + Claim, ct))
            {
                return new UntisOutcome(UntisProblems.NotConnected);
            }

            if (secrets.Open(Sealed, connection.Owner, connection.KeySealed) is not { } key)
            {
                await store.RecordAsync(connection with { LastAttempt = now, LastError = UntisProblems.KeyLost, NextTry = null }, null, ct);
                return new UntisOutcome(UntisProblems.KeyLost);
            }

            UntisData? data = null;
            var problem = (string?)null;
            try
            {
                var account = new UntisAccount(connection.Server, connection.School, connection.User, key);
                data = await FetchAsync(connection.Owner, account, connection.Element, kind, UntisNames.Empty(), now, ct);
            }
            catch (UntisException failure)
            {
                LogFailed(logger, connection.Owner, failure.Failure, failure.Code);
                problem = UntisProblems.Of(failure.Failure);
            }

            var days = data is null
                ? await store.SchoolDaysAsync(connection.Owner, now.AddDays(-1), options.Zone, ct)
                : data.Events.Select(item => UntisPlan.DayOf(item.Start, options.Zone)).ToHashSet();
            var lastSuccess = data is null ? connection.LastSuccess : now;
            var planned = UntisPlan.Next(now, days, lastSuccess, connection.Shift, options.Zone);
            UntisConnection after;
            if (problem is null)
            {
                after = connection with { LastAttempt = now, LastSuccess = now, LastError = null, Failures = 0, NextTry = planned.At, NextKind = planned.Kind };
            }
            else if (UntisProblems.IsFinal(problem))
            {
                after = connection with { LastAttempt = now, LastError = problem, NextTry = null };
            }
            else if (byHand)
            {
                // a try by hand does not change the plan
                after = connection with { LastAttempt = now, LastError = problem };
            }
            else
            {
                var failures = connection.Failures + 1;
                var next = UntisPlan.AfterFailure(failures, kind, now, planned);
                after = connection with { LastAttempt = now, LastError = problem, Failures = failures, NextTry = next.At, NextKind = next.Kind };
            }

            return await store.RecordAsync(after, data, ct) ? new UntisOutcome(problem) : new UntisOutcome(UntisProblems.NotConnected);
        }

        // The requests of one fetch, one after the other. Only the person's own: the timetable, the exams and homework of the same student, the messages of the day.
        private async Task<UntisData> FetchAsync(Guid owner, UntisAccount account, UntisElement element, FetchKind kind, UntisNames known, DateTimeOffset now, CancellationToken ct)
        {
            var zone = options.Zone;
            var today = UntisPlan.DayOf(now, zone);
            var timetable = await client.TimetableAsync(account, element, today.AddDays(-DaysBack), today.AddDays(DaysAhead), ct);
            var names = timetable.Names;
            names.Add(known);

            IReadOnlyList<UntisExam>? exams = null;
            IReadOnlyList<UntisHomework>? homework = null;
            if (kind == FetchKind.All)
            {
                exams = await ExtraAsync(owner, () => client.ExamsAsync(account, element, today, today.AddDays(ExamDays), ct));
                homework = await ExtraAsync(owner, () => client.HomeworkAsync(account, element, today.AddDays(-DaysBack), today.AddDays(DaysAhead), ct));
            }

            IReadOnlyList<UntisMessage>? messages = null;
            // the messages of the day the fetch is for: in the evening those of the school day to come
            var day = TimeZoneInfo.ConvertTime(now, zone).Hour >= 18 ? today.AddDays(1) : today;
            if (kind != FetchKind.Week)
            {
                messages = await ExtraAsync(owner, () => client.MessagesAsync(account, day, ct));
            }

            // A number the answer did not name is looked up once in the person's data.
            var subjects = timetable.Periods.SelectMany(period => period.Subjects).Concat(exams?.Select(exam => exam.SubjectId) ?? []).Concat(homework?.Select(item => item.SubjectId) ?? []).Where(id => id > 0);
            var rooms = timetable.Periods.SelectMany(period => period.Rooms);
            if (subjects.Any(id => !names.Subjects.ContainsKey(id)) || rooms.Any(id => !names.Rooms.ContainsKey(id)))
            {
                names.Add((await client.UserDataAsync(account, ct)).Names);
            }

            string? SubjectOf(long id) => names.Subjects.GetValueOrDefault(id)?.Full;
            return new UntisData(
                UntisEvents.From(timetable.Periods, names, zone),
                homework?.Select(item => new StoredHomework(item.Id, SubjectOf(item.SubjectId), item.Assigned, item.Due, item.Text, item.Remark, item.Done)).ToList(),
                exams?.Select(exam => new StoredExam(exam.Id, UntisEvents.At(exam.Start, zone), UntisEvents.At(exam.End, zone), SubjectOf(exam.SubjectId), exam.Name, exam.Text)).ToList(),
                messages?.Select(message => new StoredMessage(message.Id, day, message.Subject, message.Body)).ToList());
        }

        // The timetable decides whether a fetch worked. A school may not give exams, homework or messages to the app, or one of those calls fails: that part stays as it was. A refused key is never passed over.
        private async Task<T?> ExtraAsync<T>(Guid owner, Func<Task<T>> call) where T : class
        {
            try
            {
                return await call();
            }
            catch (UntisException failure) when (failure.Failure != UntisFailure.KeyRefused)
            {
                LogFailed(logger, owner, failure.Failure, failure.Code);
                return null;
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Untis fetch of {Person} failed: {Failure} ({Code})")]
        private static partial void LogFailed(ILogger logger, Guid person, UntisFailure failure, int code);

        [LoggerMessage(Level = LogLevel.Error, Message = "The planned Untis fetch of {Person} ended without a result: {Error}")]
        private static partial void LogBroken(ILogger logger, Guid person, string error);
    }
}
