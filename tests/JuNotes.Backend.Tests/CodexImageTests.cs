namespace JuNotes.Backend.Tests
{
    // The image holds one version of Codex, checked against its sum before it is unpacked. The values are those of the AI app (CodexRelease there); they change together.
    public sealed class CodexImageTests
    {
        private static string Dockerfile()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Dockerfile")))
            {
                folder = folder.Parent;
            }

            Assert.NotNull(folder);
            return File.ReadAllText(Path.Combine(folder.FullName, "Dockerfile"));
        }

        [Fact]
        public void The_image_holds_a_fixed_codex_that_is_checked_before_it_is_unpacked()
        {
            var file = Dockerfile();

            Assert.Contains("ARG CODEX_VERSION=0.171.0\n", file);
            Assert.Contains("ARG CODEX_SHA256_AMD64=01baa2e47809f8597be5b2f8abd4e4dfe3fb5bcb6e504c2fbaaad97056c15e8d\n", file);
            Assert.Contains("ARG CODEX_SHA256_ARM64=bcf50b836385e51bd2976ab2bbe92b1b08a1cbe37712eb8dbe378aa78d24871c\n", file);
            Assert.DoesNotContain("npm", file);
            Assert.True(file.IndexOf("sha256sum -c -", StringComparison.Ordinal) is var check and > 0 && check < file.IndexOf("tar -xzf", StringComparison.Ordinal));
        }
    }
}
