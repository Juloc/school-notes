import Foundation
import Testing
@testable import JuNotesCore

struct TrashTests {
    let now = Date(timeIntervalSince1970: 1_800_000_000)

    @Test func itStaysForThirtyDays() {
        let trashed = now - 29 * 86400
        #expect(!Trash.isPurgeable(trashedAt: trashed, now: now))
        #expect(Trash.isPurgeable(trashedAt: now - 30 * 86400, now: now))
        #expect(Trash.isPurgeable(trashedAt: now - 90 * 86400, now: now))
    }

    @Test func nothingOutsideTheTrashIsPurgeable() { #expect(!Trash.isPurgeable(trashedAt: nil, now: now)) }

    @Test func daysLeftCountUpAndStopAtZero() {
        #expect(Trash.daysLeft(trashedAt: now, now: now) == 30)
        #expect(Trash.daysLeft(trashedAt: now - 29 * 86400 - 3600, now: now) == 1)
        #expect(Trash.daysLeft(trashedAt: now - 40 * 86400, now: now) == 0)
    }

    @Test func movingToTheTrashAndBackLeavesTheRestAlone() {
        let notebook = Notebook(id: uuid(2), title: "Mathe", createdAt: now)
        let trashed = notebook.movedToTrash(at: now)

        #expect(trashed.trashedAt == now)
        #expect(trashed.restored() == notebook)
        let page = Page(id: uuid(3), notebookID: uuid(2), sort: "i")
        #expect(page.movedToTrash(at: now).restored() == page)
    }

    @Test func thePurgeDateIsThirtyDaysOut() { #expect(Trash.purgeDate(trashedAt: now) == now + 30 * 86400) }

    @Test func trashedPagesAreGroupedByNotebookNewestFirstWithTheirNumber() {
        let mathe = Notebook(id: uuid(2), title: "Mathe", createdAt: now)
        let bio = Notebook(id: uuid(3), title: "Bio", createdAt: now)
        let all: [UUID: [Page]] = [
            uuid(2): [Page(id: uuid(20), notebookID: uuid(2), sort: "a"), Page(id: uuid(21), notebookID: uuid(2), sort: "b", trashedAt: now - 100), Page(id: uuid(22), notebookID: uuid(2), sort: "c", trashedAt: now - 50)],
            uuid(3): [Page(id: uuid(30), notebookID: uuid(3), sort: "a", trashedAt: now - 10)],
            // a notebook gone for good: nothing to put its page back into
            uuid(4): [Page(id: uuid(40), notebookID: uuid(4), sort: "a", trashedAt: now)],
        ]
        let trashed = all.values.flatMap { $0 }.filter { $0.trashedAt != nil }
        let books = [uuid(2): mathe, uuid(3): bio]

        let groups = Trash.pageGroups(trashed: trashed, notebook: { books[$0] }, pagesOf: { all[$0] ?? [] })

        #expect(groups.map { $0.notebook.title } == ["Bio", "Mathe"])
        #expect(groups[1].pages.map { $0.number } == [3, 2])
        #expect(groups[1].pages.map { $0.id } == [uuid(22), uuid(21)])
    }

}

struct PageHeadingMakeTests {
    @Test func theHeadingNamesTheDayAndTheSubject() {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Europe/Berlin")!
        let thursday = calendar.date(from: DateComponents(year: 2026, month: 11, day: 19, hour: 8))!
        let sunday = calendar.date(from: DateComponents(year: 2026, month: 11, day: 22, hour: 8))!

        #expect(PageHeading.make(date: thursday, subject: "Mathe", calendar: calendar) == "Do 19.11. · Mathe")
        #expect(PageHeading.make(date: sunday, subject: "Bio", calendar: calendar) == "So 22.11. · Bio")
    }
}
