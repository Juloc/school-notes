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
}
#endif
