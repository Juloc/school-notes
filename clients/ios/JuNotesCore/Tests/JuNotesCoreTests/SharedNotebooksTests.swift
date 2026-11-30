import Foundation
import Testing
@testable import JuNotesCore

/// Notebooks shared with her in the app (PLAN-1.0 H1, H2): what the marks of the server mean, and what the device keeps from writing.
struct SharedNotebooksTests {
    private func root(_ mode: String?) throws -> Notebook {
        var payload: [String: JSONValue] = ["title": .string("Brüche"), "createdAt": .string("2026-11-01T08:00:00Z")]
        if let mode {
            payload["sharedBy"] = .string("Ada")
            payload["shareMode"] = .string(mode)
        }
        return try Notebook.decode(SyncRecord(kind: .notebook, id: uuid(1), payload: .object(payload), seq: 1))
    }

    @Test func theMarksOfTheServerSayWhoSharedItAndWhetherSheMayWrite() throws {
        let own = try root(nil)
        #expect(own.sharedBy == nil)
        #expect(!own.isShared)
        #expect(own.canWrite)

        let reading = try root("read")
        #expect(reading.sharedBy == "Ada")
        #expect(reading.isShared)
        #expect(!reading.canWrite)

        #expect(try root("write").canWrite)
        #expect(try !root("something else").canWrite)
    }

    @Test func theNotebookOfSomebodyElseIsNeverChangedAndInsideItOnlyWithAWriteShare() throws {
        let page = SyncChange(kind: .page, id: uuid(2), parentID: uuid(1), payload: .object(["sort": .string("a")]))
        let line = stroke(1, page: 2)
        let rename = SyncChange(kind: .notebook, id: uuid(1), payload: .object(["title": .string("Umgetauft")]))

        for change in [page, line, rename] {
            #expect(SharedNotebooks.mayWrite(change, root: nil))
            #expect(SharedNotebooks.mayWrite(change, root: try root(nil)))
            #expect(!SharedNotebooks.mayWrite(change, root: try root("read")))
        }
        #expect(SharedNotebooks.mayWrite(page, root: try root("write")))
        #expect(SharedNotebooks.mayWrite(line, root: try root("write")))
        #expect(!SharedNotebooks.mayWrite(rename, root: try root("write")))
    }

    @Test func onlyTheMarkedDeletionOfARootIsATakingBack() {
        let marked = SyncRecord(kind: .notebook, id: uuid(1), payload: .object(["sharedRevoked": .bool(true)]), deleted: true, seq: 9)
        #expect(SharedNotebooks.isRevocation(marked))
        #expect(!SharedNotebooks.isRevocation(SyncRecord(kind: .notebook, id: uuid(1), deleted: true, seq: 9)))
        #expect(!SharedNotebooks.isRevocation(SyncRecord(kind: .page, id: uuid(1), payload: .object(["sharedRevoked": .bool(true)]), deleted: true, seq: 9)))
        #expect(!SharedNotebooks.isRevocation(SyncRecord(kind: .notebook, id: uuid(1), payload: .object(["sharedRevoked": .bool(true)]), deleted: false, seq: 9)))
    }

    @Test func theMarksAreNeverWrittenBackAsTheDevicesOwn() throws {
        // The device keeps unknown keys and writes them back; the marks would go with a change of the root. That change is never sent (see above), and a
        // notebook of her own never carries them.
        let shared = try root("write")
        #expect(!SharedNotebooks.mayWrite(try shared.change(), root: shared))
    }
}
