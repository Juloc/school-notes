#if canImport(SQLite3)
import Foundation
import Testing
@testable import JuNotesCore

struct SQLiteStoreTests {
    let created = Date(timeIntervalSince1970: 1_800_000_000)

    func store() throws -> SQLiteStore { try SQLiteStore(path: ":memory:") }

    @Test func theStoreListsTrashedPagesOfEveryNotebookAndRestoresThem() async throws {
        let store = try store()
        let page = Page(id: uuid(5), notebookID: uuid(2), sort: "a")
        try await store.put(Notebook(id: uuid(2), title: "Mathe", createdAt: created))
        try await store.put(page)
        try await store.put(Page(id: uuid(6), notebookID: uuid(2), sort: "b"))
        #expect(try await store.trashedPages().isEmpty)

        try await store.put(page.movedToTrash(at: created))
        #expect(try await store.trashedPages().map(\.id) == [uuid(5)])
        #expect(try await store.pages(notebookID: uuid(2)).map(\.id) == [uuid(6)])

        try await store.put(page.movedToTrash(at: created).restored())
        #expect(try await store.trashedPages().isEmpty)
        #expect(try await store.pages(notebookID: uuid(2)).map(\.id) == [uuid(5), uuid(6)])
    }

    @Test func aLocalWriteShowsAtOnceAndWaitsInTheOutbox() async throws {
        let store = try store()
        try await store.put(Subject(id: uuid(1), name: "Mathe"))

        #expect(try await store.subjects().map(\.name) == ["Mathe"])
        #expect(try await store.pendingCount() == 1)
        let pending = try await store.pendingChanges(limit: 10)
        #expect(pending.first?.change.kind == .subject)
    }

    @Test func markingPushedEmptiesTheOutbox() async throws {
        let store = try store()
        try await store.put(Subject(id: uuid(1), name: "Mathe"))
        let pending = try await store.pendingChanges(limit: 10)

        try await store.markPushed(pending.map(\.outboxID))

        #expect(try await store.pendingCount() == 0)
        #expect(try await store.subjects().count == 1)
    }

    @Test func theTreeComesBackInOrder() async throws {
        let store = try store()
        try await store.put(Subject(id: uuid(1), name: "Mathe"))
        try await store.put(Notebook(id: uuid(2), subjectID: uuid(1), title: "Brüche", createdAt: created))
        try await store.put(Notebook(id: uuid(3), subjectID: uuid(1), title: "Gleichungen", createdAt: created + 10))
        try await store.put(Page(id: uuid(10), notebookID: uuid(2), sort: "j"))
        try await store.put(Page(id: uuid(11), notebookID: uuid(2), sort: "b"))

        #expect(try await store.notebooks(subjectID: uuid(1)).map(\.title) == ["Brüche", "Gleichungen"])
        #expect(try await store.pages(notebookID: uuid(2)).map(\.id) == [uuid(11), uuid(10)])
        #expect(try await store.notebooks(subjectID: uuid(99)).isEmpty)
    }

    @Test func trashedNotebooksAreHiddenButListed() async throws {
        let store = try store()
        let notebook = Notebook(id: uuid(2), subjectID: uuid(1), title: "Alt", createdAt: created)
        try await store.put(notebook)
        try await store.put(notebook.movedToTrash(at: created))

        #expect(try await store.notebooks(subjectID: uuid(1)).isEmpty)
        #expect(try await store.notebooks(subjectID: uuid(1), includeTrashed: true).count == 1)
        #expect(try await store.trashedNotebooks().map(\.title) == ["Alt"])
    }

    @Test func strokesAreAddedAndDeleted() async throws {
        let store = try store()
        let first = Stroke(id: uuid(101), points: [StrokePoint(x: 1, y: 2)])
        let second = Stroke(id: uuid(102), points: [StrokePoint(x: 3, y: 4)])
        try await store.put(first, on: uuid(10))
        try await store.put(second, on: uuid(10))
        try await store.remove(first, on: uuid(10))

        #expect(try await store.strokes(pageID: uuid(10)).map(\.id) == [uuid(102)])
    }

    @Test func aStrokeDeletedHereStaysDeletedWhenTheServerSendsItAgain() async throws {
        let store = try store()
        let stroke = Stroke(id: uuid(101), points: [StrokePoint(x: 1, y: 2)])
        try await store.put(stroke, on: uuid(10))
        try await store.remove(stroke, on: uuid(10))
        let record = SyncRecord(kind: .stroke, id: uuid(101), parentID: uuid(10), payload: try stroke.change(pageID: uuid(10)).payload, seq: 5)

        try await store.apply([record], cursor: 5)

        #expect(try await store.strokes(pageID: uuid(10)).isEmpty)
    }

    @Test func aDeletionFromTheServerRemovesAStroke() async throws {
        let store = try store()
        let stroke = Stroke(id: uuid(101), points: [StrokePoint(x: 1, y: 2)])
        try await store.apply([SyncRecord(kind: .stroke, id: uuid(101), parentID: uuid(10), payload: try stroke.change(pageID: uuid(10)).payload, seq: 1)], cursor: 1)
        try await store.apply([SyncRecord(kind: .stroke, id: uuid(101), parentID: uuid(10), payload: nil, deleted: true, seq: 2)], cursor: 2)

        #expect(try await store.strokes(pageID: uuid(10)).isEmpty)
    }

    @Test func applyingRecordsMovesTheCursorWithThem() async throws {
        let store = try store()
        #expect(try await store.cursor() == 0)
        let change = try Subject(id: uuid(1), name: "Mathe").change()

        try await store.apply([SyncRecord(kind: .subject, id: uuid(1), payload: change.payload, seq: 7)], cursor: 7)

        #expect(try await store.cursor() == 7)
        #expect(try await store.subjects().count == 1)
        #expect(try await store.pendingCount() == 0)
    }

    @Test func aWaitingLocalEditIsNotOverwrittenByAnOlderServerVersion() async throws {
        let store = try store()
        let old = try Subject(id: uuid(1), name: "Mathe").change()
        try await store.apply([SyncRecord(kind: .subject, id: uuid(1), payload: old.payload, seq: 1)], cursor: 1)
        try await store.put(Subject(id: uuid(1), name: "Mathematik"))

        try await store.apply([SyncRecord(kind: .subject, id: uuid(1), payload: old.payload, seq: 2)], cursor: 2)

        #expect(try await store.subjects().map(\.name) == ["Mathematik"])
    }

    @Test func theStoreWorksAsTheSyncEnginesLocalSide() async throws {
        let server = InMemoryServer()
        let store = try store()
        try await store.put(Subject(id: uuid(1), name: "Mathe"))
        try await store.put(Stroke(id: uuid(101), points: [StrokePoint(x: 1, y: 2)]), on: uuid(10))

        let result = await SyncEngine(transport: server, store: store).sync()

        guard case .synced(let pushed, _, _) = result else { Issue.record("not synced: \(result)"); return }
        #expect(pushed == 2)
        #expect(try await store.pendingCount() == 0)
        #expect(await server.entities.count == 2)
        #expect(try await store.strokes(pageID: uuid(10)).count == 1)
    }

    @Test func searchFindsHandwritingByPrefixAndShowsTheMatch() async throws {
        let store = try store()
        try await store.index(pageID: uuid(10), notebookID: uuid(2), text: "Gleiche Nenner: nur die Zähler addieren")
        try await store.index(pageID: uuid(11), notebookID: uuid(3), text: "Photosynthese braucht Licht")

        let hits = try await store.search("nenn")

        #expect(hits.map(\.pageID) == [uuid(10)])
        #expect(hits.first?.snippet.contains("«Nenner»") == true)
        // Accents are ignored, so "zahler" finds "Zähler". Writing "ae" for "ä" is not matched.
        #expect(try await store.search("zahler").map(\.pageID) == [uuid(10)])
        #expect(try await store.search("   ").isEmpty)
    }

    @Test func indexingAPageAgainReplacesItsText() async throws {
        let store = try store()
        try await store.index(pageID: uuid(10), notebookID: uuid(2), text: "alt")
        try await store.index(pageID: uuid(10), notebookID: uuid(2), text: "neu")

        #expect(try await store.search("alt").isEmpty)
        #expect(try await store.search("neu").count == 1)
    }

    @Test func gradesComeBackPerSubjectNewestFirst() async throws {
        let store = try store()
        let old = Grade(id: uuid(1), subjectID: uuid(10), value: 3, date: created, title: "alt")
        let new = Grade(id: uuid(2), subjectID: uuid(10), value: 2, date: created + 100, title: "neu")
        let other = Grade(id: uuid(3), subjectID: uuid(11), value: 1, date: created)
        try await store.put(old)
        try await store.put(new)
        try await store.put(other)

        #expect(try await store.grades(subjectID: uuid(10)).map(\.title) == ["neu", "alt"])
        #expect(try await store.grades().count == 3)
    }

    @Test func coverPicturesAreReferencedAssetsToo() async throws {
        let store = try store()
        let folderPicture = uuid(21)
        let notebookPicture = uuid(22)
        try await store.put(Subject(id: uuid(1), name: "Schule", isSubject: false, cover: Cover.plain(color: "#000000").withImage(folderPicture)))
        try await store.put(Notebook(id: uuid(2), subjectID: uuid(1), title: "Heft", cover: Cover.plain(color: "#000000").withImage(notebookPicture)))

        #expect(Set(try await store.referencedAssetIDs()) == [folderPicture, notebookPicture])
    }

    @Test func aFolderInsideAFolderIsReadBackWithItsParent() async throws {
        let store = try store()
        try await store.put(Subject(id: uuid(1), name: "Schule", isSubject: false))
        try await store.put(Subject(id: uuid(2), name: "Mathe", folderID: uuid(1)))

        let folders = try await store.subjects()
        #expect(folders.first { $0.id == uuid(2) }?.folderID == uuid(1))
        #expect(folders.first { $0.id == uuid(1) }?.isSubject == false)
    }

    @Test func singleEntitiesCanBeLookedUp() async throws {
        let store = try store()
        try await store.put(Subject(id: uuid(1), name: "Mathe"))
        let notebook = Notebook(id: uuid(2), subjectID: uuid(1), title: "Brüche", createdAt: created)
        try await store.put(notebook)
        try await store.put(Page(id: uuid(3), notebookID: uuid(2), sort: "i"))

        #expect(try await store.subject(id: uuid(1))?.name == "Mathe")
        #expect(try await store.notebook(id: uuid(2)) == notebook)
        #expect(try await store.page(id: uuid(3))?.notebookID == uuid(2))
        #expect(try await store.notebook(id: uuid(99)) == nil)
    }

    @Test func assetsAreSentOnceAndAllReferencedOnesAreListed() async throws {
        let store = try store()
        try await store.registerAsset(uuid(7))
        try await store.registerAsset(uuid(8))
        try await store.markAssetUploaded(uuid(7))
        try await store.registerAsset(uuid(7))

        #expect(try await store.pendingAssetUploads() == [uuid(8)])

        try await store.put(Page(id: uuid(3), notebookID: uuid(2), sort: "i", content: .scan(assetID: uuid(7))))
        try await store.put(Page(id: uuid(4), notebookID: uuid(2), sort: "j", content: .pdf(assetID: uuid(9), pageIndex: 2)))
        try await store.put(Page(id: uuid(5), notebookID: uuid(2), sort: "k"))

        #expect(Set(try await store.referencedAssetIDs()) == [uuid(7), uuid(9)])
    }

    @Test func aForgottenFileIsNotSent() async throws {
        let store = try store()
        try await store.registerAsset(uuid(50))
        try await store.registerAsset(uuid(51))
        try await store.forgetAsset(uuid(50))

        #expect(try await store.pendingAssetUploads() == [uuid(51)])
    }

    @Test func thePicturesOfAHandwrittenCardAreReferencedAssets() async throws {
        let store = try store()
        try await store.put(Flashcard(id: uuid(40), subjectID: uuid(1), front: "", back: "", frontImageID: uuid(41), backImageID: uuid(42)))
        try await store.put(Flashcard(id: uuid(43), subjectID: uuid(1), front: "Frage", back: "", backImageID: uuid(44)))

        #expect(Set(try await store.referencedAssetIDs()) == [uuid(41), uuid(42), uuid(44)])
    }

    @Test func theFileOfATemplateUsedAsPaperIsAReferencedAsset() async throws {
        let store = try store()
        try await store.put(Page(id: uuid(3), notebookID: uuid(2), sort: "i", customPaper: CustomPaper(assetID: uuid(31), isPDF: true, pageIndex: 1)))
        try await store.put(Page(id: uuid(4), notebookID: uuid(2), sort: "j", content: .scan(assetID: uuid(7)), customPaper: CustomPaper(assetID: uuid(32), isPDF: false)))

        #expect(Set(try await store.referencedAssetIDs()) == [uuid(31), uuid(32), uuid(7)])
    }

    @Test func theRecognisedTextOfPagesCanBeReadBackInPageOrder() async throws {
        let store = try store()
        try await store.put(Page(id: uuid(10), notebookID: uuid(2), sort: "b"))
        try await store.put(Page(id: uuid(11), notebookID: uuid(2), sort: "a"))
        try await store.index(pageID: uuid(10), notebookID: uuid(2), text: "zweite Seite")
        try await store.index(pageID: uuid(11), notebookID: uuid(2), text: "erste Seite")
        try await store.index(pageID: uuid(12), notebookID: uuid(3), text: "anderes Heft")

        #expect(try await store.indexedText(pageID: uuid(10)) == "zweite Seite")
        #expect(try await store.indexedText(pageID: uuid(99)) == nil)
        #expect(try await store.indexedTexts(notebookID: uuid(2)).map(\.text) == ["erste Seite", "zweite Seite"])
    }

    @Test func cardsComeBackPerSubject() async throws {
        let store = try store()
        try await store.put(Flashcard(id: uuid(1), subjectID: uuid(10), front: "a", back: "b"))
        try await store.put(Flashcard(id: uuid(2), subjectID: uuid(11), front: "c", back: "d"))

        #expect(try await store.cards(subjectID: uuid(10)).map(\.id) == [uuid(1)])
        #expect(try await store.cards().count == 2)
    }

    @Test func allNotebooksOfAllSubjectsComeBackWithoutTheTrashed() async throws {
        let store = try store()
        try await store.put(Notebook(id: uuid(1), subjectID: uuid(10), title: "A", createdAt: created))
        try await store.put(Notebook(id: uuid(2), subjectID: uuid(11), title: "B", createdAt: created))
        try await store.put(Notebook(id: uuid(3), subjectID: nil, title: "C", createdAt: created))
        try await store.put(Notebook(id: uuid(4), subjectID: uuid(10), title: "D", createdAt: created, trashedAt: created))

        #expect(Set(try await store.allNotebooks().map(\.title)) == ["A", "B", "C"])
    }

    // ---------- shared notebooks (PLAN-1.0 H1, H2) ----------

    private func sharedRoot(_ mode: String, seq: Int64 = 1) -> SyncRecord {
        SyncRecord(kind: .notebook, id: uuid(40), payload: .object(["title": .string("Brüche"), "createdAt": .string("2026-11-01T08:00:00Z"), "sharedBy": .string("Ada"), "shareMode": .string(mode)]), seq: seq)
    }

    private func sharedRows(_ mode: String) -> [SyncRecord] {
        [
            sharedRoot(mode),
            SyncRecord(kind: .page, id: uuid(41), parentID: uuid(40), payload: .object(["sort": .string("a")]), seq: 2),
            SyncRecord(kind: .stroke, id: uuid(42), parentID: uuid(41), payload: .object(["id": .string(uuid(42).uuidString), "tool": .string("pen"), "color": .string("#000000"), "width": .number(2), "points": .array([])]), seq: 3),
        ]
    }

    @Test func aNotebookSharedForReadingShowsButNothingOfHersGoesIntoIt() async throws {
        let store = try store()
        try await store.apply(sharedRows("read"), cursor: 3)
        #expect(try await store.notebook(id: uuid(40))?.sharedBy == "Ada")

        try await store.put(Stroke(id: uuid(43), points: []), on: uuid(41))
        try await store.put(Page(id: uuid(44), notebookID: uuid(40), sort: "b"))
        var renamed = try #require(try await store.notebook(id: uuid(40)))
        renamed.title = "Umgetauft"
        try await store.put(renamed)

        #expect(try await store.pendingCount() == 0)
        #expect(try await store.strokes(pageID: uuid(41)).map(\.id) == [uuid(42)])
        #expect(try await store.notebook(id: uuid(40))?.title == "Brüche")
    }

    @Test func aNotebookSharedForWritingTakesHerStrokesAndPagesButNotAChangeOfItself() async throws {
        let store = try store()
        try await store.apply(sharedRows("write"), cursor: 3)

        try await store.put(Stroke(id: uuid(43), points: []), on: uuid(41))
        try await store.put(Page(id: uuid(44), notebookID: uuid(40), sort: "b"))
        var renamed = try #require(try await store.notebook(id: uuid(40)))
        renamed.title = "Umgetauft"
        try await store.put(renamed)

        #expect(try await store.pendingCount() == 2)
        #expect(try await store.notebook(id: uuid(40))?.title == "Brüche")
    }

    @Test func takingAShareBackRemovesTheNotebookItsPagesItsStrokesItsSearchAndWhatWaits() async throws {
        let store = try store()
        try await store.apply(sharedRows("write"), cursor: 3)
        try await store.put(Stroke(id: uuid(43), points: []), on: uuid(41))
        try await store.index(pageID: uuid(41), notebookID: uuid(40), text: "geteilt")
        try await store.put(Notebook(id: uuid(50), title: "Meins", createdAt: created))

        try await store.apply([SyncRecord(kind: .notebook, id: uuid(40), payload: .object(["sharedRevoked": .bool(true)]), deleted: true, seq: 9)], cursor: 9)

        #expect(try await store.notebook(id: uuid(40)) == nil)
        #expect(try await store.page(id: uuid(41)) == nil)
        #expect(try await store.strokes(pageID: uuid(41)).isEmpty)
        #expect(try await store.search("geteilt").isEmpty)
        #expect(try await store.pendingChanges(limit: 10).map(\.change.id) == [uuid(50)])
        #expect(try await store.cursor() == 9)

        // shared again: everything comes back
        try await store.apply(sharedRows("read").map { var record = $0; record.seq += 10; return record }, cursor: 13)
        #expect(try await store.strokes(pageID: uuid(41)).map(\.id) == [uuid(42)])
    }

    @Test func aSharedNotebookInTheOwnersTrashIsNotInHers() async throws {
        let store = try store()
        var root = sharedRoot("read")
        if case .object(var fields)? = root.payload { fields["trashedAt"] = .string("2026-11-20T08:00:00Z"); root.payload = .object(fields) }
        try await store.apply([root], cursor: 1)

        #expect(try await store.trashedNotebooks().isEmpty)
        #expect(try await store.notebooks(subjectID: nil).isEmpty)
    }

    @Test func reloadingFromTheServerEmptiesTheDeviceAndStartsTheCursorAgain() async throws {
        let store = try store()
        try await store.apply(sharedRows("read"), cursor: 3)
        try await store.put(Notebook(id: uuid(50), title: "Meins", createdAt: created))

        try await store.reloadFromServer()

        #expect(try await store.allNotebooks().isEmpty)
        #expect(try await store.pendingCount() == 0)
        #expect(try await store.cursor() == 0)
    }

    /// I4: the pages of a notebook that goes for good, also those in the trash, and what lies on them, are deleted on the server too.
    @Test func purgingANotebookDeletesItsPagesStrokesAndObjectsToo() async throws {
        let store = try store()
        try await store.put(Notebook(id: uuid(2), title: "Mathe", createdAt: created))
        try await store.put(Page(id: uuid(5), notebookID: uuid(2), sort: "a"))
        try await store.put(Page(id: uuid(6), notebookID: uuid(2), sort: "b", trashedAt: created))
        try await store.put(Stroke(id: uuid(101), points: [StrokePoint(x: 1, y: 2)]), on: uuid(5))
        try await store.put(PageObject(id: uuid(201), pageID: uuid(6), type: .text, x: 1, y: 1, text: "x"))
        try await store.index(pageID: uuid(5), notebookID: uuid(2), text: "Bruch")
        try await store.put(Notebook(id: uuid(3), title: "Deutsch", createdAt: created))
        try await store.put(Page(id: uuid(7), notebookID: uuid(3), sort: "a"))
        try await store.markPushed(try await store.pendingChanges(limit: 100).map(\.outboxID))

        try await store.purge(notebook: uuid(2))

        let sent = try await store.pendingChanges(limit: 100).map(\.change)
        #expect(sent.allSatisfy { $0.deleted })
        #expect(Set(sent.map { "\($0.kind.rawValue):\($0.id)" }) == Set<String>([
            "notebook:\(uuid(2))", "page:\(uuid(5))", "page:\(uuid(6))", "stroke:\(uuid(101))", "object:\(uuid(201))",
        ]))
        #expect(try await store.notebook(id: uuid(2)) == nil)
        #expect(try await store.trashedPages().isEmpty)
        #expect(try await store.strokes(pageID: uuid(5)).isEmpty)
        #expect(try await store.search("Bruch").isEmpty)
        // the other notebook is untouched
        #expect(try await store.pages(notebookID: uuid(3)).map(\.id) == [uuid(7)])
    }

    @Test func aNotebookSharedWithHerIsNotPurgedByHer() async throws {
        let store = try store()
        let payload: JSONValue = .object(["title": .string("Brüche"), "createdAt": .string("2026-11-01T08:00:00Z"), "sharedBy": .string("Ada"), "shareMode": .string("write")])
        try await store.apply([SyncRecord(kind: .notebook, id: uuid(2), payload: payload, seq: 1)], cursor: 1)

        try await store.purge(notebook: uuid(2))

        #expect(try await store.pendingCount() == 0)
        #expect(try await store.notebook(id: uuid(2)) != nil)
    }

    /// I5: the trash page of the app lists only what she can restore.
    @Test func trashedPagesLeaveOutThoseOfSharedNotebooks() async throws {
        let store = try store()
        let shared: JSONValue = .object(["title": .string("Brüche"), "createdAt": .string("2026-11-01T08:00:00Z"), "sharedBy": .string("Ada"), "shareMode": .string("write")])
        try await store.apply([SyncRecord(kind: .notebook, id: uuid(2), payload: shared, seq: 1)], cursor: 1)
        let theirs = Page(id: uuid(5), notebookID: uuid(2), sort: "a", trashedAt: created)
        try await store.apply([SyncRecord(kind: .page, id: uuid(5), parentID: uuid(2), payload: theirs.change().payload, seq: 2)], cursor: 2)
        try await store.put(Notebook(id: uuid(3), title: "Deutsch", createdAt: created))
        try await store.put(Page(id: uuid(6), notebookID: uuid(3), sort: "a", trashedAt: created))

        #expect(try await store.trashedPages().map(\.id) == [uuid(6)])
    }

    /// I8: an outbox row that cannot be read is dropped and counted, and the readable ones around it still go out.
    @Test func anUnreadableOutboxRowIsDroppedAndCountedNotFatal() async throws {
        let path = NSTemporaryDirectory() + "outbox-\(UUID().uuidString).sqlite"
        defer { for suffix in ["", "-wal", "-shm"] { try? FileManager.default.removeItem(atPath: path + suffix) } }
        let store = try SQLiteStore(path: path)
        try await store.put(Subject(id: uuid(1), name: "Mathe"))
        let damage = try SQLiteConnection(path: path)
        try damage.run("insert into outbox (kind, id, parent_id, payload, deleted) values ('hologram', ?, null, null, 0)", [.text(uuid(9).uuidString)])
        try damage.run("insert into outbox (kind, id, parent_id, payload, deleted) values ('subject', ?, null, '{not json', 0)", [.text(uuid(8).uuidString)])
        try await store.put(Subject(id: uuid(2), name: "Deutsch"))

        let pending = try await store.pendingChanges(limit: 100)

        #expect(pending.map(\.change.id) == [uuid(1), uuid(2)])
        #expect(try await store.pendingCount() == 2)
        #expect(try await store.takeDroppedCount() == 2)
        #expect(try await store.takeDroppedCount() == 0)
    }

    @Test func aWholeBatchOfUnreadableRowsDoesNotHideTheRowsBehindIt() async throws {
        let path = NSTemporaryDirectory() + "outbox-\(UUID().uuidString).sqlite"
        defer { for suffix in ["", "-wal", "-shm"] { try? FileManager.default.removeItem(atPath: path + suffix) } }
        let store = try SQLiteStore(path: path)
        let damage = try SQLiteConnection(path: path)
        for n in 1...2 { try damage.run("insert into outbox (kind, id, parent_id, payload, deleted) values ('hologram', ?, null, null, 0)", [.text(uuid(n).uuidString)]) }
        try await store.put(Subject(id: uuid(3), name: "Mathe"))

        #expect(try await store.pendingChanges(limit: 2).map(\.change.id) == [uuid(3)])
        #expect(try await store.takeDroppedCount() == 2)
    }
}
#endif
