import Foundation

/// One entry of the outline of an imported PDF (its own table of contents), by page of the PDF.
public struct PDFOutlineItem: Sendable, Equatable {
    public var title: String
    public var pageIndex: Int
    public var level: Int

    public init(title: String, pageIndex: Int, level: Int) {
        self.title = title
        self.pageIndex = pageIndex
        self.level = level
    }
}

/// A line of the table of contents of a notebook (PLAN-1.0 C4): a bookmark (with the name she gave it) or a chapter of an imported PDF, and the page it leads to.
public struct OutlineEntry: Sendable, Equatable, Identifiable {
    public enum Source: Sendable, Equatable { case bookmark, pdf }

    public var pageID: UUID
    public var pageNumber: Int
    public var title: String
    public var level: Int
    public var source: Source
    /// Its place in the table of contents: two chapters of the same name on one page are still two lines (review C8).
    public var position: Int

    public init(pageID: UUID, pageNumber: Int, title: String, level: Int, source: Source, position: Int = 0) {
        self.pageID = pageID
        self.pageNumber = pageNumber
        self.title = title
        self.level = level
        self.source = source
        self.position = position
    }

    public var id: String { "\(position)-\(pageID.uuidString)-\(source == .bookmark ? "b" : "p")" }
}

public enum NotebookOutline {
    /// The table of contents in the order of the pages: a bookmark is named after what she called it, else the heading of the page, else "Seite n"; a page of an imported
    /// PDF where a chapter of the PDF begins carries the title of that chapter. `pdfOutlines` holds the outline of each PDF file by its asset id.
    public static func entries(pages: [Page], pdfOutlines: [UUID: [PDFOutlineItem]]) -> [OutlineEntry] {
        var result: [OutlineEntry] = []
        for (index, page) in pages.enumerated() where page.trashedAt == nil {
            let number = index + 1
            if case .pdf(let asset, let pageIndex) = page.content, let items = pdfOutlines[asset] {
                for item in items where item.pageIndex == pageIndex {
                    result.append(OutlineEntry(pageID: page.id, pageNumber: number, title: item.title, level: item.level, source: .pdf, position: result.count))
                }
            }
            if page.bookmarked {
                let named = page.bookmarkTitle?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                let title = !named.isEmpty ? named : (page.heading ?? "Seite \(number)")
                result.append(OutlineEntry(pageID: page.id, pageNumber: number, title: title, level: 0, source: .bookmark, position: result.count))
            }
        }
        return result
    }
}
