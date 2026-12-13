namespace JuNotes.Backend.Library
{
    public static class FolderPath
    {
        // "Schule / Mathe": the folder's place in the tree, so nested folders read the way she sorted them.
        // A parent that is missing ends the walk, and so does a circle in the data.
        public static string Of(SubjectInfo folder, IReadOnlyDictionary<Guid, SubjectInfo> byId) => string.Join(" / ", Walk(folder, byId));

        // The names from the top folder down to the one with this id (empty for no folder or an unknown one); the export writes them as a list.
        public static string[] Names(IReadOnlyDictionary<Guid, SubjectInfo> byId, Guid? start)
            => start is { } id && byId.TryGetValue(id, out var folder) ? [.. Walk(folder, byId)] : [];

        private static List<string> Walk(SubjectInfo folder, IReadOnlyDictionary<Guid, SubjectInfo> byId)
        {
            var names = new List<string>();
            var seen = new HashSet<Guid>();
            for (var current = folder; seen.Add(current.Id);)
            {
                names.Add(current.Name);
                if (current.ParentId is not { } parent || !byId.TryGetValue(parent, out var next))
                {
                    break;
                }

                current = next;
            }

            names.Reverse();
            return names;
        }
    }
}
