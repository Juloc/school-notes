using Base.Accounts;
using Base.Data;
using Base.Service;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // A person whose access ends (C-32): their devices are out for good, and while the access does not hold nobody shares with them.
    public sealed class AccessEndingTests
    {
        [RequiresDatabaseFact]
        public async Task The_devices_and_the_waiting_code_end_with_the_access()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);
            var (person, _) = await host.SignedInPersonAsync("member");
            var devices = host.Services.GetRequiredService<DeviceStore>();
            var data = host.Services.GetRequiredService<DataSources>();
            await data.Write.ExecAsync("insert into device_tokens (id, person_id, name, hash) values ($1, $2, 'iPad', 'h1')", default, Guid.NewGuid(), person);
            await data.Write.ExecAsync("insert into pairing_codes (id, person_id, hash, expires_at) values ($1, $2, 'h2', now() + interval '10 minutes')", default, Guid.NewGuid(), person);
            Assert.Single(await devices.ListAsync(person, default));

            await using (var tx = await SqlTx.BeginAsync(data.Write, default))
            {
                foreach (var hook in host.Services.GetServices<IAccessEnding>())
                {
                    await hook.EndAsync(tx, person, default);
                }

                await tx.CommitAsync(default);
            }

            Assert.Empty(await devices.ListAsync(person, default));
            Assert.Equal(0, await data.Write.ScalarAsync<long>("select count(*) from pairing_codes where person_id = $1", default, person));
        }

        [RequiresDatabaseFact]
        public async Task A_person_whose_access_does_not_hold_is_nobody_to_share_with()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);
            var (person, _) = await host.SignedInPersonAsync("member");
            var shares = host.Services.GetRequiredService<ShareStore>();
            var data = host.Services.GetRequiredService<DataSources>();
            Assert.Contains(await shares.PeopleAsync(Guid.Empty, default), one => one.Id == person);

            await data.Write.ExecAsync("update users set hub_ended_at = now() where id = $1", default, person);

            Assert.DoesNotContain(await shares.PeopleAsync(Guid.Empty, default), one => one.Id == person);
        }
    }
}
