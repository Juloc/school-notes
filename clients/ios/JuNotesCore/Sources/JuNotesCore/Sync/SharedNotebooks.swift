import Foundation

/// Notebooks somebody else shared with her (PLAN-1.0 H1, H2). The server sends the root row of such a notebook with two marks in its payload: who shared it
/// (`sharedBy`) and whether she may write in it (`shareMode`, "read" or "write"). This device never writes those marks; they come with every change of the root.
/// The rows of a shared notebook stay the owner's on the server: she may never change the notebook itself, and in a notebook shared for reading nothing at all.
extension Notebook {
    /// The name of the person who shared it with her, nil for her own notebooks.
    public var sharedBy: String? {
        if case .string(let name)? = unknownFields["sharedBy"] { return name }
        return nil
    }

    public var isShared: Bool { sharedBy != nil }

    /// Her own notebooks always; a shared one only when it was shared for writing.
    public var canWrite: Bool {
        guard isShared else { return true }
        if case .string("write")? = unknownFields["shareMode"] { return true }
        return false
    }
}

public enum SharedNotebooks {
    /// The record the server sends when a share is taken back: the root deleted, marked so the device removes everything of the notebook (rows, search, waiting changes).
    public static func isRevocation(_ record: SyncRecord) -> Bool {
        guard record.kind == .notebook, record.deleted, case .object(let fields)? = record.payload, case .bool(true)? = fields["sharedRevoked"] else { return false }
        return true
    }

    /// May this device keep and send a change of hers? `root` is the notebook the row belongs to (for a notebook, the notebook itself), nil when it belongs to none
    /// or the device does not know it. The notebook of somebody else is never changed; inside it only pages, strokes and objects, and only when it was shared for writing.
    public static func mayWrite(_ change: SyncChange, root: Notebook?) -> Bool {
        guard let root, root.isShared else { return true }
        switch change.kind {
        case .notebook: return false
        case .page, .stroke, .object: return root.canWrite
        case .subject, .grade, .card: return true
        }
    }
}
