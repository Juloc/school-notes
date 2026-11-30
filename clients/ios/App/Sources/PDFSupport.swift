import JuNotesCore
import PDFKit
import UIKit

/// Pages of imported PDFs, shown like scans: drawn once at the size needed and kept while the document is open.
@MainActor
final class PDFPages {
    static let shared = PDFPages()
    private var documents: [UUID: PDFDocument] = [:]

    func document(_ assetID: UUID) -> PDFDocument? {
        if let known = documents[assetID] { return known }
        guard AssetFiles.exists(assetID), let document = PDFDocument(url: AssetFiles.url(for: assetID)) else { return nil }
        documents[assetID] = document
        return document
    }

    func pageCount(_ assetID: UUID) -> Int { document(assetID)?.pageCount ?? 0 }

    /// The page as an image `width` points wide, sharp enough for a retina screen. PDFKit takes care of the page's own rotation.
    func image(assetID: UUID, pageIndex: Int, width: CGFloat) -> UIImage? {
        document(assetID).flatMap { Self.image(in: $0, pageIndex: pageIndex, width: width) }
    }

    /// The same for a document that is not the shared one, so a task off the main actor (the export) can draw with a document of its own.
    nonisolated static func image(in document: PDFDocument, pageIndex: Int, width: CGFloat) -> UIImage? {
        guard let page = document.page(at: pageIndex) else { return nil }
        let box = page.bounds(for: .cropBox)
        guard box.width > 0, box.height > 0 else { return nil }
        let pixels = CGSize(width: width * 2, height: width * 2 * box.height / box.width)
        return page.thumbnail(of: pixels, for: .cropBox)
    }

    /// The table of contents of a PDF, flattened, with the level of each chapter (PLAN-1.0 C4).
    func outline(_ assetID: UUID) -> [PDFOutlineItem] {
        document(assetID).map { Self.outline(of: $0) } ?? []
    }

    nonisolated static func outline(of document: PDFDocument) -> [PDFOutlineItem] {
        guard let root = document.outlineRoot else { return [] }
        var items: [PDFOutlineItem] = []
        func walk(_ node: PDFOutline, level: Int) {
            for index in 0..<node.numberOfChildren {
                guard let child = node.child(at: index) else { continue }
                if let title = child.label, !title.isEmpty, let page = child.destination?.page {
                    items.append(PDFOutlineItem(title: title, pageIndex: document.index(for: page), level: level))
                }
                walk(child, level: level + 1)
            }
        }
        walk(root, level: 0)
        return items
    }

    /// The links on one page of a PDF, with where they lie on the page (0 to 1 from the top left) and where they lead (PLAN-1.0 C4).
    func links(assetID: UUID, pageIndex: Int) -> [PDFPageLink] {
        guard let document = document(assetID), let page = document.page(at: pageIndex) else { return [] }
        let box = page.bounds(for: .cropBox)
        guard box.width > 0, box.height > 0 else { return [] }
        var result: [PDFPageLink] = []
        for annotation in page.annotations {
            let target: PDFPageLink.Target
            if let url = annotation.url {
                target = .url(url)
            } else if let destination = annotation.destination ?? (annotation.action as? PDFActionGoTo)?.destination, let linked = destination.page {
                target = .page(document.index(for: linked))
            } else {
                continue
            }
            let bounds = annotation.bounds
            let rect = CGRect(x: (bounds.minX - box.minX) / box.width, y: 1 - (bounds.maxY - box.minY) / box.height, width: bounds.width / box.width, height: bounds.height / box.height)
            result.append(PDFPageLink(rect: rect, target: target))
        }
        return result
    }

    /// The text a PDF carries itself, which is better than reading the picture of it when it is there.
    func text(assetID: UUID, pageIndex: Int) -> String? {
        document(assetID)?.page(at: pageIndex)?.string?.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}

/// A link on a page of a PDF.
struct PDFPageLink {
    enum Target { case page(Int), url(URL) }
    var rect: CGRect
    var target: Target
}

/// Where a tap on a link leads: another page of the notebook (a link she made), a page of the PDF that is part of it, or an address outside.
struct LinkRequest: Equatable {
    var pageID: UUID?
    var pdfAsset: UUID?
    var pdfIndex = 0
    var url: URL?
}
