import Foundation

/// Nothing is gone at once: deleting moves a notebook or page to the trash, and it stays there for thirty days.
public enum Trash {
    public static let retention: TimeInterval = 30 * 24 * 3600

    public static func isTrashed(_ trashedAt: Date?) -> Bool { trashedAt != nil }

    /// The day it will be deleted for good, for a line such as "wird am 12.12. endgültig gelöscht".
    public static func purgeDate(trashedAt: Date) -> Date { trashedAt.addingTimeInterval(retention) }

    public static func isPurgeable(trashedAt: Date?, now: Date) -> Bool {
        guard let trashedAt else { return false }
        return now >= purgeDate(trashedAt: trashedAt)
    }

    /// Whole days left before it is gone, never below zero.
    public static func daysLeft(trashedAt: Date, now: Date) -> Int {
        let left = purgeDate(trashedAt: trashedAt).timeIntervalSince(now)
        return max(0, Int((left / 86400).rounded(.up)))
    }
}

extension Notebook {
    public func movedToTrash(at date: Date) -> Notebook {
        var copy = self
        copy.trashedAt = date
        return copy
    }

    public func restored() -> Notebook {
        var copy = self
        copy.trashedAt = nil
        return copy
    }
}

extension Page {
    public func movedToTrash(at date: Date) -> Page {
        var copy = self
        copy.trashedAt = date
        return copy
    }

    public func restored() -> Page {
        var copy = self
        copy.trashedAt = nil
        return copy
    }
}

/// A page in the trash with the place it had in its notebook ("Seite 3"), counted with the other pages in the trash, so the number is the one she remembers.
public struct TrashedPage: Identifiable, Equatable, Sendable {
    public let page: Page
    public let number: Int
    public var id: UUID { page.id }
}

/// The pages in the trash of one notebook, newest first (PLAN-1.0 A2).
public struct TrashedPageGroup: Identifiable, Equatable, Sendable {
    public let notebook: Notebook
    public let pages: [TrashedPage]
    public var id: UUID { notebook.id }
}

extension Trash {
    /// Groups the pages in the trash by notebook. `pagesOf` gives every page of a notebook, the trashed ones included, in their order. Pages whose notebook is
    /// gone for good are left out (there is nothing to put them back into); the group whose page went last comes first.
    public static func pageGroups(trashed: [Page], notebook: (UUID) -> Notebook?, pagesOf: (UUID) -> [Page]) -> [TrashedPageGroup] {
        let byNotebook = Dictionary(grouping: trashed, by: \.notebookID)
        let groups: [TrashedPageGroup] = byNotebook.compactMap { id, pages in
            guard let book = notebook(id) else { return nil }
            let order = pagesOf(id).map(\.id)
            let items = pages
                .map { TrashedPage(page: $0, number: (order.firstIndex(of: $0.id) ?? order.count) + 1) }
                .sorted { ($0.page.trashedAt ?? .distantPast, $1.number) > ($1.page.trashedAt ?? .distantPast, $0.number) }
            return TrashedPageGroup(notebook: book, pages: items)
        }
        return groups.sorted { newest($0) > newest($1) || (newest($0) == newest($1) && $0.notebook.title < $1.notebook.title) }
    }

    private static func newest(_ group: TrashedPageGroup) -> Date { group.pages.first?.page.trashedAt ?? .distantPast }
}

/// The line "Neue Seite für jetzt" puts at the top of a page.
public enum PageHeading {
    private static let weekdays = ["So", "Mo", "Di", "Mi", "Do", "Fr", "Sa"]

    /// "Do 19.11. · Mathe"
    public static func make(date: Date, subject: String, calendar: Calendar = .current) -> String {
        let parts = calendar.dateComponents([.weekday, .day, .month], from: date)
        let weekday = weekdays[((parts.weekday ?? 1) - 1) % 7]
        return "\(weekday) \(parts.day ?? 1).\(parts.month ?? 1). · \(subject)"
    }
}
