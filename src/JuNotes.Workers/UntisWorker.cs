using JuNotes.Backend.School;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace JuNotes.Workers
{
    // Looks once a minute whose planned fetch from Untis has come (UntisPlan decides when that is: a few times a school week).
    public sealed partial class UntisWorker(UntisSync sync, TimeProvider time, ILogger<UntisWorker> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), time);
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    try
                    {
                        await sync.RunDueAsync(stoppingToken);
                    }
                    catch (NpgsqlException failure)
                    {
                        // the database is away for a moment: the next minute tries again
                        LogFailed(logger, failure.GetType().Name);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Stopping.
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "The planned fetches could not be read: {Error}")]
        private static partial void LogFailed(ILogger logger, string error);
    }
}
