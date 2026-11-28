import Foundation

public enum NotebookTitle {
    /// A notebook title from the name of an imported file: "GoodNotes_-_Mathe-Heft_2026.pdf" becomes "GoodNotes - Mathe-Heft 2026".
    public static func fromFileName(_ fileName: String) -> String {
        var name = fileName
        // ".pdf" on its own counts as a hidden file without an ending for the path functions, so the ending is taken off by hand.
        if name.lowercased().hasSuffix(".pdf") { name.removeLast(4) } else { name = (name as NSString).deletingPathExtension }
        name = name.replacingOccurrences(of: "_", with: " ")
        while name.contains("  ") { name = name.replacingOccurrences(of: "  ", with: " ") }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? "Importiertes Heft" : String(trimmed.prefix(120))
    }
}
