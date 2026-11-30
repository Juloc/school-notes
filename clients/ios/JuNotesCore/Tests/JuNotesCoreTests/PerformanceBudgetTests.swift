#if canImport(SQLite3)
import Foundation
import Testing
@testable import JuNotesCore

/// The speed the app promises (PLAN-1.0 F3), written down as limits: when a change makes the store slower than this, the test goes red. They run where the SQLite tests run (the
/// Mac of the CI); the limits are the plan's own, with room for a busy runner. What is measured is the data side of each promise: opening a notebook is reading its pages and the
/// strokes of the first page, searching is the full text search, and writing on page 700 must cost what writing on page 1 costs. Drawing a page is done only when it is on
/// the screen (LazyVStack, PDFPages draw on demand); the time of that is for the device (STATUS.md, "Nicht geprüft").
@Suite(.serialized)
struct PerformanceBudgetTests {
    let created = Date(timeIntervalSince1970: 1_800_000_000)
    static let pageCount = 800

    private func uuid(_ n: Int) -> UUID { UUID(uuidString: String(format: "00000000-0000-0000-0000-%012d", n))! }

    private func clock<T>(_ work: () async throws -> T) async rethrows -> (value: T, seconds: Double) {
        let start = ContinuousClock.now
        let value = try await work()
        let elapsed = ContinuousClock.now - start
        return (value, Double(elapsed.components.seconds) + Double(elapsed.components.attoseconds) / 1e18)
    }

    /// A notebook of 800 pages with a few lines of handwriting each, and the text the recognition read from them.
    private func bigNotebook() async throws -> (store: SQLiteStore, notebook: Notebook, pages: [Page]) {
        let store = try SQLiteStore(path: ":memory:")
        let notebook = Notebook(id: uuid(1), title: "Großes Heft", createdAt: created)
        try await store.put(notebook)
        var pages: [Page] = []
        for index in 0..<Self.pageCount {
            let page = Page(id: uuid(1000 + index), notebookID: notebook.id, sort: PageOrder.key(after: pages.last?.sort, before: nil))
            pages.append(page)
            try await store.put(page)
            // pages 0 and 699 get real handwriting; the rest a few strokes, enough to be a library and not an empty shelf
            let strokeCount = (index == 0 || index == 699) ? 40 : 3
            for s in 0..<strokeCount {
                let points = (0..<60).map { StrokePoint(x: 20 + Double($0) * 4, y: 40 + Double(s) * 12 + sin(Double($0) / 5) * 3, time: Double($0) * 0.004) }
                try await store.put(Stroke(points: points), on: page.id)
            }
            try await store.index(pageID: page.id, notebookID: notebook.id, text: "Seite \(index) Bruchrechnung Zähler Nenner erweitern kürzen Aufgabe \(index % 37)")
        }
        return (store, notebook, pages)
    }

    @Test func aNotebookOf800PagesOpensInHalfASecond() async throws {
        let (store, notebook, pages) = try await bigNotebook()
        let opened = try await clock { () async throws -> (Int, Int) in
            let all = try await store.pages(notebookID: notebook.id)
            let strokes = try await store.strokes(pageID: all[0].id)
            return (all.count, strokes.count)
        }
        #expect(opened.value.0 == Self.pageCount && opened.value.1 == 40)
        #expect(opened.seconds < 0.5, "opening took \(opened.seconds) s, the limit is 0.5 s")
        _ = pages
    }

    @Test func aSearchAmong800PagesAnswersInAFifthOfASecond() async throws {
        let (store, _, _) = try await bigNotebook()
        let found = try await clock { try await store.search("zähler") }
        #expect(!found.value.isEmpty)
        #expect(found.seconds < 0.2, "the search took \(found.seconds) s, the limit is 0.2 s")
        let prefix = try await clock { try await store.search("bruch") }
        #expect(prefix.seconds < 0.2, "the search by a prefix took \(prefix.seconds) s, the limit is 0.2 s")
    }

    @Test func writingOnPage700CostsWhatWritingOnPage1Costs() async throws {
        let (store, _, pages) = try await bigNotebook()
        func write(on page: Page) async throws -> Double {
            try await clock {
                for s in 0..<30 {
                    let points = (0..<60).map { StrokePoint(x: 20 + Double($0) * 4, y: 500 + Double(s), time: Double($0) * 0.004) }
                    try await store.put(Stroke(points: points), on: page.id)
                }
            }.seconds
        }
        let first = try await write(on: pages[0])
        let late = try await write(on: pages[699])
        // the same work, so about the same time: never more than three times and never slow in itself (a stroke is saved within 20 ms)
        #expect(late < max(first * 3, 0.05), "page 700 took \(late) s, page 1 took \(first) s")
        #expect(late / 30 < 0.02, "a stroke on page 700 took \(late / 30) s, the limit is 0.02 s")

        // the best of three after a first read, so a busy CI runner's first-call noise does not decide; the limit stays the same
        _ = try await store.strokes(pageID: pages[699].id)
        var reading = try await clock { try await store.strokes(pageID: pages[699].id) }
        for _ in 0..<2 {
            let again = try await clock { try await store.strokes(pageID: pages[699].id) }
            if again.seconds < reading.seconds { reading = again }
        }
        #expect(reading.value.count == 70)
        #expect(reading.seconds < 0.1, "reading the strokes of page 700 took \(reading.seconds) s at best of three, the limit is 0.1 s")
    }
}
#endif
