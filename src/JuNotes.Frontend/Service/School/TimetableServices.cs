using Base.Core;
using Base.Service;
using Base.Web;
using JuNotes.Backend.School;

namespace JuNotes.Frontend.Service.School
{
    // The person's own connection to Untis (docs/ARCHITECTURE.md 8). Every service works on the caller's own row only (the caller's UserId goes into every statement). Nothing here returns the key, and nothing
    // of it is a tool: connecting a school account is the person's own step. All are Op.Execute because UntisSync and its store (the worker uses them too) own their connections.

    /// <summary>What the settings page shows. <c>Problem</c> is a word of <see cref="UntisProblems"/>; no key, ever.</summary>
    public sealed record TimetableState(bool Connected, string? School = null, DateTimeOffset? ConnectedAt = null, DateTimeOffset? LastSuccess = null, DateTimeOffset? NextTry = null, string? Problem = null);

    /// <summary>The text of the QR code as the person pasted it.</summary>
    public sealed record ConnectInput(string? Code);

    internal static class TimetableErrors
    {
        public static Error Of(UntisQrProblem problem) => Error.Invalid("untis." + problem switch
        {
            UntisQrProblem.Insecure => "qr_http",
            UntisQrProblem.ForeignHost => "qr_host",
            UntisQrProblem.Missing => "qr_missing",
            UntisQrProblem.BadKey => "qr_key",
            _ => "qr_not_a_code",
        }, "The text is not a usable code of Untis Mobile.");

        public static Error Of(UntisOutcome outcome) => outcome.Problem switch
        {
            // not ErrorKind.TooMany: the base would answer "too many attempts", and this is one press a moment after a fetch
            UntisProblems.TooSoon => new Error(ErrorKind.Conflict, "untis.too_soon", "Fetched a moment ago."),
            UntisProblems.Unreachable or UntisProblems.Clock => new Error(ErrorKind.BadGateway, "untis." + outcome.Problem, "Untis gave no usable answer."),
            _ => Error.Invalid("untis." + outcome.Problem, "Untis refused the request."),
        };
    }

    [NoTool("The connection to a school account is the person's own business.")]
    internal sealed class ReadTimetable(UntisStore store) : Service<None, TimetableState>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<TimetableState>> Run(Call<None> c) =>
            await store.GetAsync(c.UserId, c.Ct) is { } found
                ? new TimetableState(true, found.School, found.ConnectedAt, found.LastSuccess, found.NextTry, found.LastError)
                : new TimetableState(false);
    }

    /// <summary>Reads the code, asks Untis once for real and stores the connection only when that worked.</summary>
    [NoTool("A key of a school account is typed in by the person; never by an AI.")]
    internal sealed class ConnectTimetable(UntisSync sync, RateLimit limit) : Service<ConnectInput, None>
    {
        /// <summary>Tries a minute: a wrong code asks the service, and it is not to be hammered.</summary>
        private const int PerMinute = 5;

        public override ServiceInfo Info => new(Op.Execute, Perm.Read) { Secret = true };

        protected override async ValueTask<Result<None>> Run(Call<ConnectInput> c)
        {
            if (UntisAccount.TryParse(c.In.Code, out var problem) is not { } account)
            {
                return TimetableErrors.Of(problem);
            }

            if (!limit.Allow("untis-connect", c.UserId.ToString("N"), PerMinute, out var wait))
            {
                return Error.TooMany(wait);
            }

            var outcome = await sync.ConnectAsync(c.UserId, account, c.Ct);
            return outcome.Problem is null ? default(None) : TimetableErrors.Of(outcome);
        }
    }

    [NoTool("Asking the school's service is the person's own step.")]
    internal sealed class FetchTimetable(UntisSync sync) : Service<None, None>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<None>> Run(Call<None> c)
        {
            var outcome = await sync.FetchNowAsync(c.UserId, c.Ct);
            return outcome.Problem is null ? default(None) : TimetableErrors.Of(outcome);
        }
    }

    [NoTool("Disconnecting is the person's own step.")]
    internal sealed class DisconnectTimetable(UntisSync sync) : Service<None, None>
    {
        public override ServiceInfo Info => new(Op.Execute, Perm.Read);

        protected override async ValueTask<Result<None>> Run(Call<None> c)
        {
            await sync.DisconnectAsync(c.UserId, c.Ct);
            return default(None);
        }
    }
}
