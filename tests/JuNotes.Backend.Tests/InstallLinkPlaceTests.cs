using JuNotes.Frontend.Logic;

namespace JuNotes.Backend.Tests
{
    public class InstallLinkPlaceTests
    {
        private static string NewRoot()
        {
            var root = Path.Combine(Path.GetTempPath(), "install-link-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return root;
        }

        [Fact]
        public void The_link_in_the_volume_root_moves_into_the_base_folder_and_keeps_its_mode()
        {
            var root = NewRoot();
            try
            {
                var from = Path.Combine(root, "install.json");
                File.WriteAllText(from, "{\"hub\":\"https://hub.example.com\"}");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(from, UnixFileMode.UserRead | UnixFileMode.UserWrite);

                Assert.True(InstallLinkPlace.MoveIntoBaseData(Path.Combine(root, "base"), TextWriter.Null));

                var to = Path.Combine(root, "base", "install.json");
                Assert.False(File.Exists(from));
                Assert.Equal("{\"hub\":\"https://hub.example.com\"}", File.ReadAllText(to));
                if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(to));
            }
            finally { Directory.Delete(root, recursive: true); }
        }

        [Fact]
        public void A_newer_link_replaces_one_the_base_has_not_read_and_without_a_link_nothing_happens()
        {
            var root = NewRoot();
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "base"));
                File.WriteAllText(Path.Combine(root, "base", "install.json"), "old");
                File.WriteAllText(Path.Combine(root, "install.json"), "new");
                Assert.True(InstallLinkPlace.MoveIntoBaseData(Path.Combine(root, "base") + Path.DirectorySeparatorChar, TextWriter.Null));
                Assert.Equal("new", File.ReadAllText(Path.Combine(root, "base", "install.json")));

                Assert.False(InstallLinkPlace.MoveIntoBaseData(Path.Combine(root, "base"), TextWriter.Null));
                Assert.False(InstallLinkPlace.MoveIntoBaseData(null, TextWriter.Null));
                Assert.False(InstallLinkPlace.MoveIntoBaseData("", TextWriter.Null));
            }
            finally { Directory.Delete(root, recursive: true); }
        }
    }
}
