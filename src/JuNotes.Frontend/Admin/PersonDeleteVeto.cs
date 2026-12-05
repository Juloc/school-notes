using Base.Core;
using Base.Web;
using Npgsql;

namespace JuNotes.Frontend.Admin
{
    // STOPGAP for base BeforeDeletePerson (C-14, docs/BASE-MOVE.md): the base (1.x) has no hook before it deletes a person, and its delete service cannot be wrapped
    // (DeletePerson and PeopleService are sealed; the post that meets a missing step-up is run again inside /confirm, where no path check sees it). So the veto is a trigger on
    // the delete of a row of users (database/migrations/0017_person_delete_veto.sql), which every path passes, in the very transaction of the delete:
    //  - a person who owns notebooks or files is refused (SQLSTATE JN001, nothing changes);
    //  - any other person is deleted and, in the same statement, their device tokens are revoked and their pairing codes dropped.
    // This class only (1) checks at start that the trigger is there, so a server never runs without it, and (2) turns the refusal into 409 person.has_notes
    // instead of the 500 page of the base. The rule is the one the old PersonDeleteGuard had for notes and files; a device alone no longer blocks, it is revoked.
    public static class PersonDeleteVeto
    {
        public const string SqlState = "JN001";
        public const string Code = "person.has_notes";
        public const string TriggerName = "junotes_before_delete_person";

        public static readonly Error Refusal = Error.Conflict(Code, "This person still has notebooks or files here. Block her instead, or delete her notes for good under Verwaltung, Geräte, first.");

        // Stops the start when the trigger is missing (fail closed): the migration puts it on "users" once the base has made that table.
        public static async Task EnsureInstalledAsync(NpgsqlDataSource data, CancellationToken ct)
        {
            await using var command = data.CreateCommand("select count(*) from pg_trigger t join pg_class c on c.oid = t.tgrelid where t.tgname = $1 and c.relname = 'users' and not t.tgisinternal");
            command.Parameters.AddWithValue(TriggerName);
            if ((long)(await command.ExecuteScalarAsync(ct))! != 1)
            {
                throw new InvalidOperationException($"The trigger {TriggerName} on users is missing: without it a person who owns notes could be deleted (docs/BASE-MOVE.md).");
            }
        }

        public static bool IsRefusal(Exception error)
        {
            for (var inner = error; inner is not null; inner = inner.InnerException)
            {
                if (inner is PostgresException { SqlState: SqlState })
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Sits after the base's own middleware, so it sees the refusal before the error page of the base turns it into a 500. Only a refusal of the trigger is caught;
    // an answer that has begun is left alone (it cannot be changed any more).
    public sealed class PersonDeleteVetoRefusal(RequestDelegate next)
    {
        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await next(context);
            }
            catch (Exception error) when (PersonDeleteVeto.IsRefusal(error) && !context.Response.HasStarted)
            {
                await PersonDeleteVeto.Refusal.ToHttp().ExecuteAsync(context);
            }
        }
    }
}
