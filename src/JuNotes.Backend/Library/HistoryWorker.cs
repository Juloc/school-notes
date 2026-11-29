using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JuNotes.Backend.Library
{
    // Earlier versions of rows are kept thirty days (PLAN-1.0 A6); this takes older ones away, a few minutes after the start and then every six hours.
    public sealed partial class HistoryWorker(NotebookHistory history, TimeProvider time, ILogger<HistoryWorker> logger) : BackgroundService
    {
        private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan Every = TimeSpan.FromHours(6);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var wait = StartDelay;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(wait, time, stoppingToken);
                    await history.PruneAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    LogFailed(logger, error);
                }

                wait = Every;
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Removing old versions of notes failed; it is tried again later")]
        private static partial void LogFailed(ILogger logger, Exception exception);
    }
}
