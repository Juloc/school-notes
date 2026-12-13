using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace JuNotes.Backend.Backup
{
    public sealed class BackupOptions
    {
        public string Directory { get; set; } = "backups";

        // Automatic and before-migration backups kept together; manual ones stay.
        public int Keep { get; set; } = 7;

        // Local hour of the nightly backup.
        public int Hour { get; set; } = 3;

        public string PgDump { get; set; } = "pg_dump";

        public bool BeforeMigration { get; set; } = true;

        // Scans and PDFs; zipped next to each dump. Set from Assets:Directory.
        public string? AssetsDirectory { get; set; }

        // A second folder every backup is copied to, such as a share of the NAS mounted into the container.
        public string? CopyTo { get; set; }

        // The key file of the server (the base keeps the secrets of the accounts under it). It goes along with a copy only when the copy is encrypted: next to a dump in the
        // clear it would undo the point of the key. Null when the key comes from a setting and not from a file.
        public string? KeyFile { get; set; }

        // Copies that leave the server are encrypted with it first. Without one nothing leaves (the mirror is held), whatever the folder or Drive settings say.
        public string? Passphrase { get; set; }

        public DriveOptions Drive { get; set; } = new();

        // A wrong hour fails at the start with a clear message, not as an error of the worker every night (K13).
        public void Validate()
        {
            if (Hour is < 0 or > 23)
            {
                throw new InvalidOperationException($"Backup:Hour must be a whole hour from 0 to 23, not {Hour}.");
            }
        }
    }

    public sealed class BackupFailedException(string message) : Exception(message);

    // Where the copies go, read anew for every backup: the settings page of the administration can change it at any time (PLAN-1.0 A7).
    public interface IBackupMirrorSource
    {
        Task<BackupMirror?> CurrentAsync(CancellationToken ct);
    }

    public sealed partial class BackupService(string connectionString, BackupOptions options, TimeProvider time, ILogger<BackupService> logger, BackupMirror? mirror = null, IBackupMirrorSource? source = null) : IDisposable
    {
        // One backup at a time: the nightly run and a click on "Jetzt sichern" never overlap.
        private readonly SemaphoreSlim _gate = new(1, 1);

        public BackupOptions Options => options;

        // The copies of the settings when there is a source of them, else the fixed ones (tests, and a server without the settings page).
        public async Task<BackupMirror?> MirrorAsync(CancellationToken ct) => source is null ? mirror : await source.CurrentAsync(ct);

        public BackupFile? Latest() => BackupFiles.List(options.Directory) is { Count: > 0 } files ? files[0] : null;

        public void Dispose() => _gate.Dispose();

        public async Task<BackupFile> RunAsync(BackupKind kind, CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            try
            {
                Directory.CreateDirectory(options.Directory);
                var at = time.GetUtcNow();
                var final = Path.Combine(options.Directory, BackupFiles.NameFor(at, kind));
                // Written under another name and renamed when done, so a crash never leaves something that looks like a backup.
                var partial = final + ".partial";
                var archived = false;
                try
                {
                    await DumpAsync(partial, ct);
                    archived = ArchiveAssets(BackupFiles.AssetsArchiveFor(final));
                    File.Move(partial, final, overwrite: true);
                }
                catch
                {
                    File.Delete(partial);
                    if (archived)
                    {
                        // The scans of a dump that never came to be would stay as an orphan nothing rotates (K11).
                        File.Delete(BackupFiles.AssetsArchiveFor(final));
                    }

                    throw;
                }

                var removed = BackupFiles.Rotate(options.Directory, options.Keep);
                var bytes = new FileInfo(final).Length;
                if (await MirrorAsync(ct) is { IsActive: true } mirror)
                {
                    // A copy that fails is reported and logged, never allowed to fail the backup that is already safe here.
                    var files = new List<BackupMirror.MirrorFile> { new(final, Path.GetFileName(final)) };
                    if (File.Exists(BackupFiles.AssetsArchiveFor(final)))
                    {
                        files.Add(new(BackupFiles.AssetsArchiveFor(final), Path.GetFileName(BackupFiles.AssetsArchiveFor(final))));
                    }

                    // The key of the server goes with an encrypted copy, under the name of the backup (so pruning keeps and removes them together). It is encrypted straight from
                    // its file: no copy in the clear is ever made.
                    if (mirror.Encrypts && options.KeyFile is { } keyFile && File.Exists(keyFile))
                    {
                        files.Add(new(keyFile, BackupFiles.KeyFileFor(final), EncryptBesideSource: false));
                    }

                    await mirror.MirrorAsync(files, prune: true, ct);
                }

                LogWritten(logger, kind, bytes, removed.Count);
                return new BackupFile(final, new DateTimeOffset(at.UtcDateTime, TimeSpan.Zero), kind, bytes);
            }
            finally
            {
                _gate.Release();
            }
        }

        [LoggerMessage(Level = LogLevel.Information, Message = "Backup {Kind} written ({Bytes} bytes), {Removed} old removed")]
        private static partial void LogWritten(ILogger logger, BackupKind kind, long bytes, int removed);

        // The files are archived under another name first, like the dump, and only the finished archive is kept. Returns whether there is one. A file that was deleted
        // while the archive was made is left out (K11); the archive is readable by its owner only (K5).
        private bool ArchiveAssets(string archive)
        {
            if (options.AssetsDirectory is not { } directory || !System.IO.Directory.Exists(directory) || !System.IO.Directory.EnumerateFiles(directory).Any(file => !file.EndsWith(".partial", StringComparison.Ordinal)))
            {
                return false;
            }

            var partial = archive + ".partial";
            try
            {
                File.Delete(partial);
                using (var stream = BackupFiles.CreateOwnerOnly(partial, FileMode.CreateNew, FileAccess.ReadWrite))
                using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
                {
                    foreach (var file in System.IO.Directory.EnumerateFiles(directory).Where(file => !file.EndsWith(".partial", StringComparison.Ordinal)))
                    {
                        try
                        {
                            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, file, Path.GetFileName(file), System.IO.Compression.CompressionLevel.NoCompression);
                        }
                        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                        {
                            // Deleted since the listing.
                        }
                    }
                }

                File.Move(partial, archive, overwrite: true);
                return true;
            }
            finally
            {
                File.Delete(partial);
            }
        }

        private async Task DumpAsync(string path, CancellationToken ct)
        {
            var source = new NpgsqlConnectionStringBuilder(connectionString);
            var start = new ProcessStartInfo(options.PgDump)
            {
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var argument in new[] { "--format=custom", "--no-owner", "--file=" + path, "--host=" + source.Host, "--port=" + source.Port, "--username=" + source.Username, "--dbname=" + source.Database })
            {
                start.ArgumentList.Add(argument);
            }

            // The password goes through the environment, never onto a command line.
            if (!string.IsNullOrEmpty(source.Password))
            {
                start.Environment["PGPASSWORD"] = source.Password;
            }

            // The dump is created here, readable by its owner only, and pg_dump writes into it: it never exists with wider rights (K5).
            await using (BackupFiles.CreateOwnerOnly(path, FileMode.Create, FileAccess.Write))
            {
            }

            Process process;
            try
            {
                process = Process.Start(start) ?? throw new BackupFailedException("pg_dump did not start.");
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                throw new BackupFailedException($"pg_dump could not be started ({error.Message}). Install the PostgreSQL client or set Backup:PgDump.");
            }

            using (process)
            {
                var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
                try
                {
                    await process.WaitForExitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    // A stopped server or a cancelled backup must not leave pg_dump (and what it started) running; the caller removes the partial file (K4).
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                    throw;
                }

                if (process.ExitCode != 0)
                {
                    throw new BackupFailedException("pg_dump failed: " + (await errors).Trim());
                }
            }
        }
    }
}
