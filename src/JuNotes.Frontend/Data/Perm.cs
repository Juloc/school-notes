namespace JuNotes.Frontend;

/// <summary>The permissions of the app (SEC-03), named once; the table that maps roles to them is in Program.cs. The base's own two (base.people, base.settings) are the administrator's only.</summary>
public static class Perm
{
    /// <summary>See notebooks, pages, cards and grades of one's own and of what is shared.</summary>
    public const string Read = "notes.read";

    /// <summary>Write notebooks, pages, cards and grades, share and sync.</summary>
    public const string Write = "notes.write";

    /// <summary>Let the AI work on one's notes (together with the person's own AI switch, DECISIONS 13). A role without it keeps the AI away.</summary>
    public const string Ai = "notes.ai";

    /// <summary>The administration of the installation: overview, AI profiles, devices, backups, school import.</summary>
    public const string Admin = "notes.admin";
}
