using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace JuNotes.Backend.Tests
{
    // A write tool that does not say whether it goes out asks every time (TOOL-03), so every write says it.
    public sealed class GoesOutTests
    {
        [RequiresDatabaseFact]
        public async Task Every_write_tool_says_whether_it_goes_out()
        {
            await using var database = await TestDatabase.CreateAsync();
            using var fake = new FakeCodex("exit 0");
            using var host = new AdminHost(database, fake.Executable);

            var unsaid = host.Services.GetServices<IService>().Where(s => ToolMarks.IsTool(s.GetType()) && !s.Info.IsRead && s.Info.GoesOut is null).Select(s => s.GetType().Name).Order().ToList();

            Assert.Empty(unsaid);
        }
    }
}
