using JuNotes.Backend.Backup;
using Microsoft.Extensions.Logging.Abstractions;

namespace JuNotes.Backend.Tests
{
    // How the backup treats files and processes: owner-only files, a cancelled dump, leftovers, the hour setting. A stand-in for pg_dump (a script) is used, so these run
    // without a database and where the real pg_dump is of another version.
    public sealed class BackupHardeningTests : IDisposable
    {
        private const string Connection = "Host=127.0.0.1;Port=1;Username=x;Password=y;Database=z";
        private static readonly UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "junotes-hardening-" + Guid.NewGuid().ToString("N"));

        public BackupHardeningTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private sealed class FixedTime(DateTimeOffset now) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => now;
        }

        private string Script(string body)
        {
            var path = Path.Combine(_folder, "pg_dump");
            File.WriteAllText(path, "#!/bin/sh\n" + body);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return path;
        }

        private string WritingDump() => Script("for a in \"$@\"; do case \"$a\" in --file=*) printf 'dump' > \"${a#--file=}\";; esac; done\n");

        private BackupService Service(string dump, string? assets = null, TimeProvider? time = null)
            => new(Connection, new BackupOptions { Directory = Path.Combine(_folder, "backups"), PgDump = dump, AssetsDirectory = assets }, time ?? TimeProvider.System, NullLogger<BackupService>.Instance);

        private string Assets(params string[] names)
        {
            var assets = Path.Combine(_folder, "assets");
            Directory.CreateDirectory(assets);
            foreach (var name in names)
            {
                File.WriteAllText(Path.Combine(assets, name), "scan");
            }

            return assets;
        }

        [Fact]
        public async Task The_dump_and_the_scans_archive_are_readable_by_their_owner_only()
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            using var service = Service(WritingDump(), Assets("abc"));

            var backup = await service.RunAsync(BackupKind.Automatic, CancellationToken.None);

            Assert.Equal(OwnerOnly, File.GetUnixFileMode(backup.Path));
            Assert.Equal(OwnerOnly, File.GetUnixFileMode(BackupFiles.AssetsArchiveFor(backup.Path)));
        }

        private static bool Alive(int pid) => File.Exists($"/proc/{pid}/stat") && !File.ReadAllText($"/proc/{pid}/stat").Contains(") Z", StringComparison.Ordinal);

        [Fact]
        public async Task A_cancelled_backup_stops_pg_dump_and_what_it_started_and_leaves_nothing()
        {
            if (!OperatingSystem.IsLinux())
            {
                return;
            }

            var pidFile = Path.Combine(_folder, "child.pid");
            using var service = Service(Script($"sleep 300 &\necho $! > '{pidFile}'\nwait\n"));
            using var stop = new CancellationTokenSource();
            var running = service.RunAsync(BackupKind.Manual, stop.Token);
            for (var waited = 0; !File.Exists(pidFile) || new FileInfo(pidFile).Length == 0; waited++)
            {
                Assert.True(waited < 100, "the stand-in did not start");
                await Task.Delay(50);
            }

            var child = int.Parse((await File.ReadAllTextAsync(pidFile)).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(Alive(child));
            await stop.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

            for (var waited = 0; Alive(child) && waited < 100; waited++)
            {
                await Task.Delay(50);
            }

            Assert.False(Alive(child));
            Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "backups")));
        }

        [Fact]
        public async Task A_scan_deleted_while_the_archive_is_made_is_skipped()
        {
            var assets = Assets("kept");
            // Listed, but gone when it is opened: a link to nothing.
            File.CreateSymbolicLink(Path.Combine(assets, "gone"), Path.Combine(_folder, "nowhere"));
            using var service = Service(WritingDump(), assets);

            var backup = await service.RunAsync(BackupKind.Automatic, CancellationToken.None);

            using var zip = System.IO.Compression.ZipFile.OpenRead(BackupFiles.AssetsArchiveFor(backup.Path));
            Assert.Equal(["kept"], zip.Entries.Select(entry => entry.Name));
        }

        [Fact]
        public async Task A_dump_that_cannot_be_moved_into_place_takes_its_scans_archive_with_it()
        {
            var at = new DateTimeOffset(2026, 11, 19, 3, 0, 0, TimeSpan.Zero);
            var final = Path.Combine(_folder, "backups", BackupFiles.NameFor(at, BackupKind.Automatic));
            // A folder in the place of the file makes the last step fail.
            Directory.CreateDirectory(final);
            using var service = Service(WritingDump(), Assets("abc"), new FixedTime(at));

            await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(BackupKind.Automatic, CancellationToken.None));

            Assert.False(File.Exists(BackupFiles.AssetsArchiveFor(final)));
            Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "backups")));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(3, true)]
        [InlineData(23, true)]
        [InlineData(24, false)]
        [InlineData(-1, false)]
        public void The_hour_of_the_nightly_backup_is_checked_at_the_start(int hour, bool valid)
        {
            var options = new BackupOptions { Hour = hour };

            if (valid)
            {
                options.Validate();
            }
            else
            {
                Assert.Contains("0 to 23", Assert.Throws<InvalidOperationException>(options.Validate).Message, StringComparison.Ordinal);
            }
        }
    }
}
