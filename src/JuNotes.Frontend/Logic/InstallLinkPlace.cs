namespace JuNotes.Frontend.Logic;

// The Docker app of JulOS writes the install link (`install.json`) into the root of the app's data volume (`/data`), and the base reads it from BASE_DATA. Every other app of the family has
// BASE_DATA=/data; School Notes keeps the base's files in `/data/base` (beside assets, backups and the AI's folder), and an installation keeps its key file there, so BASE_DATA cannot move.
// So the link is moved into BASE_DATA once at the start, before the base looks for it (DECISIONS 39). Remove this once the Docker app writes the link into BASE_DATA itself (docs/STATE.md).
// The link keeps its mode (0600) stays with the rename; a failure is written and the app starts anyway.
public static class InstallLinkPlace
{
    public const string FileName = "install.json";

    /// <summary>Moves `install.json` from the folder above <paramref name="baseData"/> into it (a newer link replaces one the base has not read yet). True when a file was moved.</summary>
    public static bool MoveIntoBaseData(string? baseData, TextWriter errors)
    {
        if (string.IsNullOrWhiteSpace(baseData)) return false;
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseData));
        var root = Path.GetDirectoryName(target);
        if (root is null) return false;
        var from = Path.Combine(root, FileName);
        if (!File.Exists(from)) return false;
        try
        {
            Directory.CreateDirectory(target);
            File.Move(from, Path.Combine(target, FileName), overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            errors.WriteLine($"The install link {from} could not be moved into {target}: {e.Message}");
            return false;
        }
    }
}
