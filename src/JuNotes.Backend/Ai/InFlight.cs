namespace JuNotes.Backend.Ai
{
    // Identical requests that run at the same moment are one request (PLAN-1.0 E, "keine doppelten Anfragen"): the second waits for the answer of the first. The call is
    // cancelled when every one who waits for it has gone (a person who leaves the page stops her own call, never the call another still waits for).
    public sealed class InFlight<T>
    {
        private sealed class Entry
        {
            public required Task<T> Task { get; init; }

            public required CancellationTokenSource Cancel { get; init; }

            public int Waiting;
        }

        private readonly Dictionary<string, Entry> _running = [];
        private readonly object _lock = new();

        public async Task<T> JoinAsync(string key, Func<CancellationToken, Task<T>> start, CancellationToken ct)
        {
            Entry entry;
            lock (_lock)
            {
                if (!_running.TryGetValue(key, out var existing) || existing.Task.IsCompleted || existing.Cancel.IsCancellationRequested)
                {
                    var cancel = new CancellationTokenSource();
                    var created = new Entry { Cancel = cancel, Task = start(cancel.Token) };
                    existing = created;
                    _running[key] = created;
                    _ = Forget(key, created);
                }

                entry = existing;
                entry.Waiting++;
            }

            // Whoever stops waiting, by an answer or by leaving, is taken off; the last one to go stops a call that is still running. (This is done here and not in a callback
            // of the token: waiting on the call ends before such a callback is run, and it would never be.)
            try
            {
                return await entry.Task.WaitAsync(ct);
            }
            finally
            {
                lock (_lock)
                {
                    if (--entry.Waiting == 0 && !entry.Task.IsCompleted)
                    {
                        try
                        {
                            entry.Cancel.Cancel();
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    }
                }
            }
        }

        // The entry leaves the table as soon as the call is over, whatever came of it.
        private async Task Forget(string key, Entry entry)
        {
            try
            {
                await entry.Task;
            }
            catch (Exception)
            {
            }
            finally
            {
                lock (_lock)
                {
                    if (_running.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                    {
                        _running.Remove(key);
                    }
                }

                entry.Cancel.Dispose();
            }
        }
    }
}
