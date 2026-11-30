import Foundation
import Testing
@testable import JuNotesCore

struct TabsAndZoomTests {
    private func id(_ n: Int) -> UUID { UUID(uuidString: String(format: "00000000-0000-0000-0000-%012d", n))! }

    @Test func openingAnOpenNotebookGoesToItsTabWithoutMovingIt() {
        var tabs = OpenTabs()
        tabs.open(id(1)); tabs.open(id(2)); tabs.open(id(3))
        tabs.open(id(1))
        #expect(tabs.ids == [id(1), id(2), id(3)] && tabs.active == id(1))
    }

    @Test func atMostEightAndTheOneInUseNeverGoes() {
        var tabs = OpenTabs()
        for n in 1...8 { tabs.open(id(n)) }
        tabs.open(id(1))                                  // the first tab is in use
        tabs.open(id(9))
        #expect(tabs.ids.count == 8 && tabs.ids.contains(id(1)) && tabs.ids.contains(id(9)) && !tabs.ids.contains(id(2)))
        #expect(tabs.active == id(9))
    }

    @Test func theTabUsedLongestAgoGoesNotTheLeftmost() {
        var tabs = OpenTabs()
        for n in 1...8 { tabs.open(id(n)) }
        tabs.open(id(1)); tabs.open(id(2))                // 1 and 2 were used just now, 3 longest ago
        tabs.open(id(9))
        #expect(tabs.ids == [id(1), id(2), id(4), id(5), id(6), id(7), id(8), id(9)])
        tabs.open(id(10))                                 // now 4
        #expect(!tabs.ids.contains(id(4)) && tabs.ids.contains(id(1)) && tabs.active == id(10))
    }

    @Test func savedTabsWithoutAnOrderOfUseStillLoad() {
        let old = Data(#"{"ids":["00000000-0000-0000-0000-000000000001","00000000-0000-0000-0000-000000000002"],"active":"00000000-0000-0000-0000-000000000001"}"#.utf8)
        var tabs = OpenTabs.decode(old)
        #expect(tabs.ids == [id(1), id(2)] && tabs.active == id(1))
        #expect(tabs.used == [id(2), id(1)])
        tabs.open(id(3))
        #expect(OpenTabs.decode(tabs.encoded()) == tabs)
    }

    @Test func closingPassesTheActiveTabToItsNeighbour() {
        var tabs = OpenTabs(ids: [id(1), id(2), id(3)], active: id(2))
        tabs.close(id(2))
        #expect(tabs.active == id(3))
        tabs.close(id(3))
        #expect(tabs.active == id(1))
        tabs.close(id(1))
        #expect(tabs.active == nil && tabs.ids.isEmpty)
    }

    @Test func tabsSurviveARestartAndDropWhatIsGone() {
        let tabs = OpenTabs(ids: [id(1), id(2), id(3)], active: id(2))
        let back = OpenTabs.decode(tabs.encoded())
        #expect(back == tabs)
        let kept = back.restoring(existing: [id(1), id(3)])
        #expect(kept.ids == [id(1), id(3)] && kept.active == id(3))
        #expect(OpenTabs.decode(Data("kaputt".utf8)) == OpenTabs())
    }

    // MARK: Zoom window

    private let frame = ZoomWindow(x: 0, y: 100, width: 200, height: 60)

    @Test func theFrameStaysWhilethePenIsInTheMiddle() {
        #expect(frame.following(penX: 100, penY: 130, pageWidth: 595, pageHeight: 842) == frame)
    }

    @Test func theFrameMovesOnJustFarEnoughWhenThePenLeavesTheMiddle() {
        let moved = frame.following(penX: 190, penY: 130, pageWidth: 595, pageHeight: 842)
        #expect(moved.x == 190 - 200 * 0.8 && moved.y == 100)
        #expect(moved.following(penX: 190, penY: 130, pageWidth: 595, pageHeight: 842) == moved)
    }

    @Test func theFrameJumpsToTheNextLineWhenThePenGoesBackAndDown() {
        let far = ZoomWindow(x: 380, y: 100, width: 200, height: 60)
        let next = far.following(penX: 30, penY: 150, pageWidth: 595, pageHeight: 842)
        #expect(next.x == 0 && next.y > 100 && next.y <= 150)
    }

    @Test func theFrameNeverLeavesThePage() {
        let corner = frame.following(penX: 590, penY: 840, pageWidth: 595, pageHeight: 842)
        #expect(corner.x == 595 - 200 && corner.y == 842 - 60)
        #expect(frame.following(penX: 2, penY: 2, pageWidth: 595, pageHeight: 842).x == 0)
    }

    @Test func theStripShowsAnEnlargedPartOfThePage() {
        let size = ZoomWindow.frame(forStripWidth: 700, stripHeight: 140, magnification: 3.5)
        #expect(size.width == 200 && size.height == 40)
    }

    @Test func aStrokeWrittenInTheStripGoesBackToThePageSmallerWithItsInk() {
        let mapping = ZoomMapping(frame: ZoomWindow(x: 100, y: 200, width: 200, height: 60), magnification: 3.5)
        let written = Stroke(color: "#112233", width: 7, points: [StrokePoint(x: 35, y: 70), StrokePoint(x: 350, y: 140)])
        let onPage = mapping.toPage(written)
        #expect(onPage.points.map(\.x) == [110, 200] && onPage.points.map(\.y) == [220, 240])
        #expect(onPage.width == 2 && onPage.color == "#112233")
        let back = mapping.toStrip(onPage)
        #expect(back.points.map(\.x) == [35, 350] && back.width == 7)
    }

    @Test func theStripShowsOnlyWhatTouchesTheFrame() {
        let mapping = ZoomMapping(frame: ZoomWindow(x: 100, y: 200, width: 200, height: 60), magnification: 3)
        #expect(mapping.shows(Stroke(points: [StrokePoint(x: 150, y: 220)])))
        #expect(!mapping.shows(Stroke(points: [StrokePoint(x: 500, y: 700)])))
    }
}

struct PageSizeTests {
    private func notebook(_ size: PageSizeKind? = nil, landscape: Bool = false, type: NotebookKind = .pages) -> Notebook {
        Notebook(title: "Heft", type: type, createdAt: Date(timeIntervalSince1970: 1_800_000_000), pageSize: size, landscape: landscape)
    }

    @Test func aPageWithoutAnythingIsAnA4SheetAsBefore() {
        let size = PageGeometry.size(for: notebook(), page: nil)
        #expect(size.width == 595 && size.height == 842)
    }

    @Test func theNotebooksSizeAndTurningApplyUnlessThePageHasItsOwn() {
        let book = notebook(.a5, landscape: true)
        let inherits = Page(notebookID: book.id, sort: "a")
        let own = Page(notebookID: book.id, sort: "b", pageSize: .letter, landscape: false)
        let onlyTurned = Page(notebookID: book.id, sort: "c", landscape: false)
        #expect(PageGeometry.size(for: book, page: inherits) == (595, 420))
        #expect(PageGeometry.size(for: book, page: own) == (612, 792))
        #expect(PageGeometry.size(for: book, page: onlyTurned) == (420, 595))
    }

    @Test func aSmallerOrTurnedSheetAsksOnlyWhenWritingWouldLieOutside() {
        let a4 = PageSizeKind.a4.upright, a5 = PageSizeKind.a5.upright
        let low = SelectionBox(minX: 40, minY: 600, maxX: 300, maxY: 700)
        let top = SelectionBox(minX: 40, minY: 40, maxX: 300, maxY: 200)
        let wide = SelectionBox(minX: 40, minY: 40, maxX: 560, maxY: 200)
        #expect(PageGeometry.hidesContent(low, from: a4, to: a5))
        #expect(!PageGeometry.hidesContent(top, from: a4, to: a5))
        #expect(!PageGeometry.hidesContent(nil, from: a4, to: a5))
        // Turned: A4 across is 842 wide and 595 high.
        #expect(PageGeometry.hidesContent(low, from: a4, to: (a4.height, a4.width)))
        #expect(!PageGeometry.hidesContent(top, from: a4, to: (a4.height, a4.width)))
        // Growing never asks, and a stroke that only touches the new edge does not count.
        #expect(!PageGeometry.hidesContent(wide, from: a5, to: a4))
        #expect(!PageGeometry.hidesContent(SelectionBox(minX: 0, minY: 0, maxX: 420.5, maxY: 100), from: a4, to: a5))
    }

    @Test func aMovedPageKeepsTheSizeItHadInItsNotebook() {
        let book = notebook(.a5, landscape: true)
        let follows = Page(notebookID: book.id, sort: "a").pinningSize(of: book)
        #expect(follows.pageSize == .a5 && follows.landscape == true)
        let own = Page(notebookID: book.id, sort: "b", pageSize: .letter, landscape: false).pinningSize(of: book)
        #expect(own.pageSize == .letter && own.landscape == false)
        let plain = Page(notebookID: book.id, sort: "c").pinningSize(of: notebook())
        #expect(plain.pageSize == .a4 && plain.landscape == false)
        let board = Page(notebookID: book.id, sort: "d").pinningSize(of: notebook(type: .whiteboard))
        #expect(board.pageSize == nil && board.landscape == nil)
    }

    @Test func aWhiteboardKeepsItsOwnSize() {
        let size = PageGeometry.size(for: notebook(.a5, landscape: true, type: .whiteboard), page: nil)
        #expect(size.width == 3000 && size.height == 2000)
    }

    @Test func theNewFieldsTravelInThePayloadAndAnOldPayloadStillReads() throws {
        let book = notebook(.letter, landscape: true)
        let change = try book.change()
        let record = SyncRecord(kind: .notebook, id: book.id, parentID: nil, payload: change.payload, deleted: false, seq: 1)
        let back = try Notebook.decode(record)
        #expect(back.pageSize == .letter && back.landscape)
        let page = Page(notebookID: book.id, sort: "a", pageSize: .a5, landscape: true)
        let pageRecord = SyncRecord(kind: .page, id: page.id, parentID: book.id, payload: try page.change().payload, deleted: false, seq: 2)
        #expect(try Page.decode(pageRecord).pageSize == .a5)
        // an unknown name from a newer version is no size, not a failure
        let odd = SyncRecord(kind: .page, id: page.id, parentID: book.id, payload: .object(["sort": .string("a"), "pageSize": .string("tabloid")]), deleted: false, seq: 3)
        #expect(try Page.decode(odd).pageSize == nil)
        let old = SyncRecord(kind: .notebook, id: book.id, parentID: nil, payload: .object(["title": .string("Alt"), "createdAt": .string("2026-11-10T08:00:00Z")]), deleted: false, seq: 4)
        #expect(try Notebook.decode(old).pageSize == nil)
    }
}

struct NewPageTests {
    @Test func aNewPageTakesThePaperAndTheSheetOfThePageBeforeButNotItsContent() {
        let notebook = UUID()
        var before = Page(notebookID: notebook, sort: "a", template: .grid, content: .scan(assetID: UUID()), heading: "Do", pageSize: .a5, landscape: true)
        before.printedText = "Aufgabe"
        let next = Page.following(before, in: notebook, sort: "b", autoCreated: true)
        #expect(next.template == .grid && next.pageSize == .a5 && next.landscape == true)
        #expect(next.content == .drawing && next.heading == nil && next.printedText == nil && next.autoCreated)
        let first = Page.following(nil, in: notebook, sort: "i", autoCreated: false)
        #expect(first.template == nil && first.pageSize == nil && first.landscape == nil)
    }
}

struct PaperTemplateTests {
    private func template(_ name: String, file: UUID = UUID()) -> PaperTemplate { PaperTemplate(name: name, paper: CustomPaper(assetID: file, isPDF: false)) }

    @Test func theCollectionKeepsTheNewestFirstNoTwoOfTheSameFileAndAtMostThirty() {
        var all = PaperTemplates()
        let file = UUID()
        let first = all.add(template("Linien", file: file))
        let again = all.add(template("Doppelt", file: file))
        let second = all.add(template("Noten"))
        #expect(first && !again && second)
        #expect(all.items.map(\.name) == ["Noten", "Linien"])
        for n in 0..<40 { all.add(template("T\(n)")) }
        #expect(all.items.count == 30)
    }

    @Test func renamingKeepsAShortNonEmptyNameAndTheCollectionSurvivesTheStore() {
        var all = PaperTemplates()
        let first = template("Linien")
        all.add(first)
        all.rename(first.id, to: "  ")
        #expect(all.items[0].name == "Linien")
        all.rename(first.id, to: String(repeating: "x", count: 100))
        #expect(all.items[0].name.count == 60)
        #expect(PaperTemplates.decode(all.encoded()) == all)
        #expect(PaperTemplates.decode(Data("kaputt".utf8)) == PaperTemplates())
    }

    @Test func aPageKeepsItsTemplateInThePayloadAndTheNextPageFollowsIt() throws {
        let book = UUID()
        let paper = CustomPaper(assetID: UUID(), isPDF: true, pageIndex: 2)
        let page = Page(notebookID: book, sort: "a", customPaper: paper)
        let record = SyncRecord(kind: .page, id: page.id, parentID: book, payload: try page.change().payload, deleted: false, seq: 1)
        #expect(try Page.decode(record).customPaper == paper)
        #expect(Page.following(page, in: book, sort: "b", autoCreated: false).customPaper == paper)
        let broken = SyncRecord(kind: .page, id: page.id, parentID: book, payload: .object(["sort": .string("a"), "paper": .string("kaputt")]), deleted: false, seq: 2)
        #expect(try Page.decode(broken).customPaper == nil)
    }
}

struct OutlineTests {
    @Test func theOutlineListsBookmarksByNameAndChaptersOfAPdfInPageOrder() {
        let book = UUID(), file = UUID()
        let pages = [
            Page(notebookID: book, sort: "a", content: .pdf(assetID: file, pageIndex: 0)),
            Page(notebookID: book, sort: "b", content: .pdf(assetID: file, pageIndex: 1), bookmarked: true, bookmarkTitle: "  Wichtig "),
            Page(notebookID: book, sort: "c", heading: "Do 19.11.", bookmarked: true),
            Page(notebookID: book, sort: "d", bookmarked: true),
            Page(notebookID: book, sort: "e", trashedAt: Date(), bookmarked: true),
        ]
        let outline = [PDFOutlineItem(title: "Kapitel 1", pageIndex: 0, level: 0), PDFOutlineItem(title: "Abschnitt 1.1", pageIndex: 1, level: 1)]
        let entries = NotebookOutline.entries(pages: pages, pdfOutlines: [file: outline])
        #expect(entries.map(\.title) == ["Kapitel 1", "Abschnitt 1.1", "Wichtig", "Do 19.11.", "Seite 4"])
        #expect(entries.map(\.pageNumber) == [1, 2, 2, 3, 4])
        #expect(entries[1].level == 1 && entries[1].source == .pdf && entries[2].source == .bookmark)
    }

    @Test func twoChaptersOfTheSameNameOnOnePageAreTwoLines() {
        let book = UUID(), file = UUID()
        let pages = [Page(notebookID: book, sort: "a", content: .pdf(assetID: file, pageIndex: 0), bookmarked: true, bookmarkTitle: "Übung")]
        let outline = [PDFOutlineItem(title: "Übung", pageIndex: 0, level: 0), PDFOutlineItem(title: "Übung", pageIndex: 0, level: 1)]
        let entries = NotebookOutline.entries(pages: pages, pdfOutlines: [file: outline])
        #expect(entries.count == 3)
        #expect(Set(entries.map(\.id)).count == 3)
    }

    @Test func aLinkObjectKeepsItsTargetAndAnOldAppIgnoresWhatItDoesNotKnow() throws {
        let target = UUID()
        let link = PageObject(pageID: UUID(), type: .link, x: 10, y: 20, text: "Seite 4", targetPageID: target)
        #expect(link.width == 170 && link.height == 36)
        let record = SyncRecord(kind: .object, id: link.id, parentID: link.pageID, payload: try link.change().payload, deleted: false, seq: 1)
        #expect(try PageObject.decode(record).targetPageID == target)
        let page = Page(notebookID: UUID(), sort: "a", bookmarked: true, bookmarkTitle: "Satz des Pythagoras")
        let pageRecord = SyncRecord(kind: .page, id: page.id, parentID: page.notebookID, payload: try page.change().payload, deleted: false, seq: 2)
        #expect(try Page.decode(pageRecord).bookmarkTitle == "Satz des Pythagoras")
    }
}

struct HandwrittenCardTests {
    @Test func aCardMadeOfHandwritingKeepsItsPicturesAndAnOldCardStillReads() throws {
        let front = UUID(), back = UUID(), subject = UUID()
        let card = Flashcard(subjectID: subject, front: "", back: "", frontImageID: front, backImageID: back)
        let record = SyncRecord(kind: .card, id: card.id, parentID: subject, payload: try card.change().payload, deleted: false, seq: 1)
        let read = try Flashcard.decode(record)
        #expect(read.frontImageID == front && read.backImageID == back && read.front.isEmpty)
        let old = SyncRecord(kind: .card, id: card.id, parentID: subject, payload: .object(["front": .string("Frage"), "back": .string("Antwort")]), deleted: false, seq: 2)
        #expect(try Flashcard.decode(old).frontImageID == nil)
        // a picture-only card from a newer app without any text is no failure either
        let bare = SyncRecord(kind: .card, id: card.id, parentID: subject, payload: .object(["frontImageID": .string(front.uuidString), "backImageID": .string(back.uuidString)]), deleted: false, seq: 3)
        #expect(try Flashcard.decode(bare).front.isEmpty)
    }

    @Test func aCardNeedsThePicturesOfItsSides() {
        let front = UUID(), back = UUID()
        #expect(Flashcard(subjectID: UUID(), front: "a", back: "b").assetIDs.isEmpty)
        #expect(Flashcard(subjectID: UUID(), front: "", back: "", frontImageID: front, backImageID: back).assetIDs == [front, back])
        #expect(Flashcard(subjectID: UUID(), front: "a", back: "", backImageID: back).assetIDs == [back])
    }

    @Test func aCoverStripIsAnObjectWithADefaultSize() {
        let strip = PageObject(pageID: UUID(), type: .cover, x: 0, y: 0)
        #expect(strip.width == 240 && strip.height == 44)
    }
}

struct RecognizedTextTests {
    @Test func theRecognisedTextTravelsInThePageAndOnlyAChangeIsAChange() throws {
        let page = Page(notebookID: UUID(), sort: "a")
        #expect(page.settingRecognizedText("   ") == nil)                       // nothing there, nothing read: no change
        let read = try #require(page.settingRecognizedText("  Zähler und Nenner \n"))
        #expect(read.recognizedText == "Zähler und Nenner")
        #expect(read.settingRecognizedText("Zähler und Nenner") == nil)           // the same again: nothing to send
        #expect(read.settingRecognizedText("")?.recognizedText == nil)            // the page was erased: the text goes too
        let record = SyncRecord(kind: .page, id: read.id, parentID: read.notebookID, payload: try read.change().payload, deleted: false, seq: 1)
        #expect(try Page.decode(record).recognizedText == "Zähler und Nenner")
    }

    @Test func aLongTextIsCut() {
        let page = Page(notebookID: UUID(), sort: "a")
        #expect(page.settingRecognizedText(String(repeating: "a", count: 50_000))?.recognizedText?.count == Page.maximumRecognizedText)
    }
}
