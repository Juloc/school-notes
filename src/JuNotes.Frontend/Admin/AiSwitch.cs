using Base.Web.Settings;
using Npgsql;

namespace JuNotes.Frontend.Admin
{
    // The switch for all AI functions, one per person (PLAN-1.0 D3): off means no AI anywhere for this person, in the app and in the web. It lives in the settings of the person
    // (the base keeps them), is on unless it was switched off, and the administrator can see who has it off (the parents of a child's account see the state, they do not change it).
    public sealed class AiSwitch(SettingsStore store, NpgsqlDataSource data)
    {
        public const string Key = "notes.ai_enabled";

        public async Task<bool> IsOnAsync(Guid person, CancellationToken ct) =>
            !(await store.GetAllAsync(person, ct)).TryGetValue(Key, out var json) || !string.Equals(json, "false", StringComparison.Ordinal);

        public Task SetAsync(Guid person, bool on, CancellationToken ct) => store.SetAsync(person, Key, on ? "true" : "false", ct);

        // The people who switched it off.
        public async Task<HashSet<Guid>> OffAsync(CancellationToken ct)
        {
            var off = new HashSet<Guid>();
            await using var command = data.CreateCommand("select user_id from user_settings where key = $1 and value = 'false'::jsonb");
            command.Parameters.Add(new NpgsqlParameter { Value = Key });
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                off.Add(reader.GetGuid(0));
            }

            return off;
        }
    }
}
