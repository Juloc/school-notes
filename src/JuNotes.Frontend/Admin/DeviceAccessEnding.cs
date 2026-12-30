using Base.Accounts;
using Base.Data;

namespace JuNotes.Frontend.Admin
{
    // A person whose access ends keeps no device (AUTH-14): the keys of their iPads are revoked and a pairing code that still waits is deleted, so no device comes back with the person. Notes stay.
    public sealed class DeviceAccessEnding(TimeProvider time) : IAccessEnding
    {
        public async Task EndAsync(SqlTx tx, Guid person, CancellationToken ct)
        {
            await tx.ExecAsync("update device_tokens set revoked_at = $2 where person_id = $1 and revoked_at is null", ct, person, time.GetUtcNow());
            await tx.ExecAsync("delete from pairing_codes where person_id = $1", ct, person);
        }
    }
}
