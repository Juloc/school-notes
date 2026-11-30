import JuNotesCore
import CoreText
import PDFKit
import PencilKit
import UIKit

/// A notebook as a PDF (PLAN-1.0 F1): every page with its printed lines, scans and the text the app printed; her strokes as vector paths (sharp at any zoom, nothing rasterised),
/// an invisible text layer from the recognition of her handwriting so the file can be searched, and the outline of the notebook (named bookmarks, chapters of imported PDFs)
/// as the bookmarks of the PDF. All in one file, whole or a few pages; where she can open it in any other app.
enum NotebookExporter {
    /// What one page needs to be drawn; plain values, so it can go to a task off the main actor.
    private struct PageData: Sendable {
        var page: Page
        var strokes: [Stroke]
        var objects: [PageObject]
        var text: String
    }

    /// Writes the notebook as a PDF file at `url` (the share sheet takes it from there). The reading from the store and all the drawing run off the main actor (a notebook of
    /// hundreds of pages must not freeze the screen); `progress` says where it is and may be called from any thread. The PDF goes straight into a file, and the bookmarks are
    /// set in a second file that then replaces the first, so the PDF is never held in memory twice.
    static func pdf(for notebook: Notebook, store: SQLiteStore, only pageIDs: Set<UUID>? = nil, to url: URL, progress: @escaping @Sendable (String) -> Void = { _ in }) async throws {
        try await Task.detached(priority: .userInitiated) {
            // all pages, or only the ones chosen (PLAN-1.0 C5), in the order of the notebook
            let pages = try await store.pages(notebookID: notebook.id).filter { pageIDs?.contains($0.id) ?? true }
            var data: [PageData] = []
            for (index, page) in pages.enumerated() {
                progress("PDF wird vorbereitet: Seite \(index + 1) von \(pages.count)")
                data.append(PageData(page: page, strokes: try await store.strokes(pageID: page.id), objects: try await store.objects(pageID: page.id), text: (try await store.indexedText(pageID: page.id)) ?? ""))
            }
            try render(notebook: notebook, pages: data, to: url, progress: progress)
        }.value
    }

    /// The drawing itself: synchronous, and not bound to the main actor. PDF files are opened here by this task alone (never the shared ones of the screen), one document each.
    private static func render(notebook: Notebook, pages data: [PageData], to url: URL, progress: @Sendable (String) -> Void) throws {
        func bounds(of page: Page?) -> CGRect {
            let size = PageGeometry.size(for: notebook, page: page)
            return CGRect(x: 0, y: 0, width: size.width, height: size.height)
        }

        let reader = PDFReader()
        let format = UIGraphicsPDFRendererFormat()
        format.documentInfo = [kCGPDFContextTitle as String: notebook.title, kCGPDFContextCreator as String: "School Notes"]
        let renderer = UIGraphicsPDFRenderer(bounds: bounds(of: data.first?.page), format: format)
        try renderer.writePDF(to: url) { context in
            for (index, entry) in data.enumerated() {
                progress("PDF wird gezeichnet: Seite \(index + 1) von \(data.count)")
                // every page in its own size (A5, Letter, landscape ...)
                let pageBounds = bounds(of: entry.page)
                context.beginPage(withBounds: pageBounds, pageInfo: [:])
                draw(entry.page, strokes: entry.strokes, objects: entry.objects, notebook: notebook, in: pageBounds, context: context.cgContext, reader: reader)
                drawInvisibleText(entry.text, in: pageBounds, context: context.cgContext)
            }
            if data.isEmpty { context.beginPage() }
        }
        var outlines: [UUID: [PDFOutlineItem]] = [:]
        for entry in data {
            if case .pdf(let asset, _) = entry.page.content, outlines[asset] == nil { outlines[asset] = reader.outline(asset) }
        }
        progress("PDF wird fertig gemacht")
        addBookmarks(NotebookOutline.entries(pages: data.map(\.page), pdfOutlines: outlines), to: url)
    }

    /// Opens the PDF files of imported notebooks for one export (a task of its own, not the shared pages of the screen) and draws their pages as images.
    private final class PDFReader {
        private var documents: [UUID: PDFDocument] = [:]

        func document(_ id: UUID) -> PDFDocument? {
            if let known = documents[id] { return known }
            guard AssetFiles.exists(id), let document = PDFDocument(url: AssetFiles.url(for: id)) else { return nil }
            documents[id] = document
            return document
        }

        func image(_ id: UUID, pageIndex: Int, width: CGFloat) -> UIImage? { document(id).flatMap { PDFPages.image(in: $0, pageIndex: pageIndex, width: width) } }

        func outline(_ id: UUID) -> [PDFOutlineItem] { document(id).map { PDFPages.outline(of: $0) } ?? [] }
    }

    /// The outline of the notebook as the bookmarks of the PDF, nested by level. They are set by PDFKit in a second file that replaces the first; if that does not work the PDF
    /// stays as it is, without bookmarks, and is still a good PDF.
    private static func addBookmarks(_ entries: [OutlineEntry], to url: URL) {
        guard !entries.isEmpty, let document = PDFDocument(url: url) else { return }
        let root = PDFOutline()
        var parents: [PDFOutline] = [root]
        for entry in entries {
            guard let page = document.page(at: entry.pageNumber - 1) else { continue }
            let item = PDFOutline()
            item.label = entry.title
            item.destination = PDFDestination(page: page, at: CGPoint(x: 0, y: page.bounds(for: .mediaBox).height))
            let level = min(entry.level, parents.count - 1)
            let parent = parents[level]
            parent.insertChild(item, at: parent.numberOfChildren)
            parents = Array(parents.prefix(level + 1)) + [item]
        }
        document.outlineRoot = root
        let second = url.deletingLastPathComponent().appendingPathComponent("bookmarks-\(UUID().uuidString).pdf")
        defer { try? FileManager.default.removeItem(at: second) }
        guard document.write(to: second) else { return }
        _ = try? FileManager.default.replaceItemAt(url, withItemAt: second)
    }

    /// The text the recognition read from her handwriting, laid on the page where nobody sees it, so a search in any PDF viewer finds the page.
    private static func drawInvisibleText(_ text: String, in bounds: CGRect, context: CGContext) {
        let clean = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clean.isEmpty else { return }
        context.saveGState()
        context.setTextDrawingMode(.invisible)
        let font = CTFontCreateWithName("Helvetica" as CFString, 10, nil)
        var y: CGFloat = 24
        for line in clean.split(separator: "\n", omittingEmptySubsequences: true) {
            let attributed = NSAttributedString(string: String(line), attributes: [kCTFontAttributeName as NSAttributedString.Key: font])
            // the PDF context is turned upside down for UIKit, so the text is turned back
            context.textMatrix = CGAffineTransform(scaleX: 1, y: -1)
            context.textPosition = CGPoint(x: 24, y: min(y, bounds.height - 4))
            CTLineDraw(CTLineCreateWithAttributedString(attributed), context)
            y += 12
        }
        context.restoreGState()
    }

    private static func draw(_ page: Page, strokes: [Stroke], objects: [PageObject], notebook: Notebook, in bounds: CGRect, context: CGContext, reader: PDFReader) {
        UIColor.white.setFill()
        context.fill(bounds)

        switch page.content {
        case .drawing:
            if let paper = page.customPaper {
                let image = paper.isPDF ? reader.image(paper.assetID, pageIndex: paper.pageIndex, width: bounds.width * 2) : AssetFiles.image(for: paper.assetID)
                UIImage.fitting(image, in: bounds)
            } else {
                drawPaper(page.template ?? notebook.template, in: bounds, context: context)
            }
        case .scan(let id): UIImage.fitting(AssetFiles.image(for: id), in: bounds)
        case .pdf(let id, let index): UIImage.fitting(reader.image(id, pageIndex: index, width: bounds.width), in: bounds)
        }

        let margin = bounds.width * 0.12
        if let heading = page.heading {
            (heading as NSString).draw(at: CGPoint(x: margin, y: 14), withAttributes: [.font: UIFont.systemFont(ofSize: 10), .foregroundColor: UIColor(white: 0.45, alpha: 1)])
        }
        if let printed = page.printedText {
            (printed as NSString).draw(in: CGRect(x: margin, y: bounds.width * 0.08, width: bounds.width - margin - bounds.width * 0.06, height: bounds.height * 0.5), withAttributes: [.font: UIFont.systemFont(ofSize: 12), .foregroundColor: UIColor.black])
        }

        // as on the page (PageView): photos, text boxes, stickers and tape lie under her handwriting; links, strips and recordings lie on top of it
        let order = objects.sorted { $0.z < $1.z }
        for object in order where !onTop(object) { drawObject(object, context: context) }
        drawStrokes(strokes, context: context)
        for object in order where onTop(object) { drawObject(object, context: context) }

        if !page.additions.isEmpty {
            let text = "Ergänzungen\n" + page.additions.joined(separator: "\n")
            let box = CGRect(x: 14, y: bounds.height - 90, width: bounds.width - 28, height: 76)
            UIColor(red: 0.88, green: 0.96, blue: 0.9, alpha: 1).setFill()
            UIBezierPath(roundedRect: box, cornerRadius: 6).fill()
            (text as NSString).draw(in: box.insetBy(dx: 8, dy: 6), withAttributes: [.font: UIFont.systemFont(ofSize: 10), .foregroundColor: UIColor.black])
        }
    }

    private static func onTop(_ object: PageObject) -> Bool { object.type == .audio || object.type == .link || object.type == .cover }

    /// One object of the page, with the same bounds as the server's picture of it (nothing from the data is trusted to be finite or small). A strip that hides an answer on the
    /// screen is only an outline here, so the PDF hides nothing; a recording is a mark with its place, since a PDF cannot play it.
    private static func drawObject(_ object: PageObject, context: CGContext) {
        func clamp(_ value: Double, _ low: Double, _ high: Double) -> CGFloat { CGFloat(value.isFinite ? min(high, max(low, value)) : low) }
        let x = clamp(object.x, -5000, 5000), y = clamp(object.y, -5000, 5000), width = clamp(object.width, 1, 5000), height = clamp(object.height, 1, 5000)
        let rect = CGRect(x: x, y: y, width: width, height: height)
        let accent = UIColor(red: 0.424, green: 0.361, blue: 0.906, alpha: 1)
        context.saveGState()
        context.translateBy(x: rect.midX, y: rect.midY)
        context.rotate(by: clamp(object.rotation, -3600, 3600) * .pi / 180)
        context.translateBy(x: -rect.midX, y: -rect.midY)
        func color(_ fallback: String) -> UIColor { StrokeConversion.color(hex: object.color ?? fallback) }
        func centered(_ text: String, size: CGFloat, color: UIColor) {
            let attributes: [NSAttributedString.Key: Any] = [.font: UIFont.systemFont(ofSize: size), .foregroundColor: color]
            let measured = (text as NSString).size(withAttributes: attributes)
            (text as NSString).draw(at: CGPoint(x: rect.midX - measured.width / 2, y: rect.midY - measured.height / 2), withAttributes: attributes)
        }
        switch object.type {
        case .text:
            context.saveGState()
            context.clip(to: rect)
            (printable(object.text) as NSString).draw(in: rect, withAttributes: [.font: UIFont.systemFont(ofSize: clamp(object.fontSize, 6, 200)), .foregroundColor: color("#1d1d1f")])
            context.restoreGState()
        case .image:
            if let id = object.assetID, let image = AssetFiles.image(for: id), image.size.width > 0, image.size.height > 0 {
                // filled and cut to the box, as on the screen
                let scale = max(rect.width / image.size.width, rect.height / image.size.height)
                let size = CGSize(width: image.size.width * scale, height: image.size.height * scale)
                context.saveGState()
                context.clip(to: rect)
                image.draw(in: CGRect(x: rect.midX - size.width / 2, y: rect.midY - size.height / 2, width: size.width, height: size.height))
                context.restoreGState()
            } else {
                UIColor(white: 0.93, alpha: 1).setFill()
                context.fill(rect)
            }
        case .sticker:
            let tint = color("#ff9f0a")
            if let name = object.text, let symbol = UIImage(systemName: name)?.withTintColor(tint, renderingMode: .alwaysOriginal) {
                UIImage.fitting(symbol, in: rect)
            } else {
                centered(printable(object.text).isEmpty ? "⭐️" : printable(object.text), size: min(rect.width, rect.height) * 0.8, color: .black)
            }
        case .tape:
            color("#ffd15c").withAlphaComponent(0.62).setFill()
            context.fill(rect)
        case .cover:
            // only the outline: the strip must not hide the answer in a file she hands on
            context.setStrokeColor(color("#6c5ce7").withAlphaComponent(0.5).cgColor)
            context.setLineWidth(1.5)
            context.setLineDash(phase: 0, lengths: [6, 4])
            context.addPath(UIBezierPath(roundedRect: rect, cornerRadius: 5).cgPath)
            context.strokePath()
        case .link:
            let chip = UIBezierPath(roundedRect: rect, cornerRadius: rect.height / 2)
            accent.withAlphaComponent(0.14).setFill()
            chip.fill()
            accent.setStroke()
            chip.lineWidth = 1
            chip.stroke()
            centered("↪ " + printable(object.text), size: min(14, rect.height * 0.45), color: accent)
        case .audio:
            accent.setFill()
            UIBezierPath(roundedRect: rect, cornerRadius: rect.height / 2).fill()
            centered("▶ Aufnahme", size: min(14, rect.height * 0.45), color: .white)
        }
        context.restoreGState()
    }

    /// Text from the data without control characters (newline and tab stay).
    private static func printable(_ text: String?) -> String {
        String(String.UnicodeScalarView((text ?? "").unicodeScalars.filter { $0.value >= 0x20 || $0 == "\n" || $0 == "\t" }))
    }

    /// Her strokes as paths of the PDF, so they stay sharp however far the page is enlarged. A marker is see-through (it lies over the writing like the highlighter does);
    /// the thickness is the average of the stroke, since a PDF path has one.
    private static func drawStrokes(_ strokes: [Stroke], context: CGContext) {
        context.saveGState()
        context.setLineCap(.round)
        context.setLineJoin(.round)
        for stroke in strokes where !stroke.points.isEmpty {
            let color = StrokeConversion.color(hex: stroke.color)
            let alpha: CGFloat = stroke.tool == .marker ? 0.45 : 1
            context.setStrokeColor(color.withAlphaComponent(alpha).cgColor)
            context.setLineWidth(CGFloat(min(max(stroke.width, 0.5), 60)))
            let points = stroke.points.map { CGPoint(x: $0.x, y: $0.y) }
            context.beginPath()
            context.move(to: points[0])
            if points.count == 1 {
                context.addLine(to: CGPoint(x: points[0].x + 0.01, y: points[0].y))
            } else if points.count == 2 {
                context.addLine(to: points[1])
            } else {
                // smooth through the points: curves between the middles of the segments
                for index in 1..<(points.count - 1) {
                    let middle = CGPoint(x: (points[index].x + points[index + 1].x) / 2, y: (points[index].y + points[index + 1].y) / 2)
                    context.addQuadCurve(to: middle, control: points[index])
                }
                context.addLine(to: points[points.count - 1])
            }
            context.strokePath()
        }
        context.restoreGState()
    }

    /// The same printed paper as on screen: ruled with a margin, grid, dots or the Cornell layout.
    private static func drawPaper(_ template: PageTemplate, in bounds: CGRect, context: CGContext) {
        let line = UIColor(red: 0.78, green: 0.87, blue: 0.96, alpha: 1)
        let margin = UIColor(red: 0.96, green: 0.64, blue: 0.64, alpha: 1)

        func stroke(_ color: UIColor, _ from: CGPoint, _ to: CGPoint, _ width: CGFloat = 0.6) {
            context.setStrokeColor(color.cgColor)
            context.setLineWidth(width)
            context.move(to: from)
            context.addLine(to: to)
            context.strokePath()
        }
        func horizontal(spacing: CGFloat, top: CGFloat) {
            var y = max(top, spacing)
            while y < bounds.height {
                stroke(line, CGPoint(x: 0, y: y), CGPoint(x: bounds.width, y: y))
                y += spacing
            }
        }

        if let spacing = template.lineSpacing { horizontal(spacing: CGFloat(spacing), top: CGFloat(template.lineTop)) }
        if template.hasMargin { stroke(margin, CGPoint(x: 64, y: 0), CGPoint(x: 64, y: bounds.height), 1) }
        if let step = template.gridSpacing {
            let spacing = CGFloat(step)
            horizontal(spacing: spacing, top: 0)
            var x = spacing
            while x < bounds.width { stroke(line, CGPoint(x: x, y: 0), CGPoint(x: x, y: bounds.height)); x += spacing }
        }
        if let step = template.dotSpacing {
            let spacing = CGFloat(step)
            context.setFillColor(UIColor(white: 0.7, alpha: 1).cgColor)
            var y = spacing
            while y < bounds.height {
                var x = spacing
                while x < bounds.width { context.fillEllipse(in: CGRect(x: x - 0.9, y: y - 0.9, width: 1.8, height: 1.8)); x += spacing }
                y += spacing
            }
        }
        switch template {
        case .cornell:
            stroke(margin, CGPoint(x: 170, y: 70), CGPoint(x: 170, y: bounds.height - 150), 1)
            stroke(margin, CGPoint(x: 0, y: bounds.height - 150), CGPoint(x: bounds.width, y: bounds.height - 150), 1)
        case .checklist:
            var y: CGFloat = 70
            while y < bounds.height - 30 {
                stroke(line, CGPoint(x: 70, y: y), CGPoint(x: bounds.width - 40, y: y), 0.8)
                context.setStrokeColor(UIColor(white: 0.6, alpha: 1).cgColor)
                context.setLineWidth(1)
                context.stroke(CGRect(x: 40, y: y - 22, width: 18, height: 18))
                y += 38
            }
        case .planner:
            let days = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"]
            let top: CGFloat = 60, bottom = bounds.height - 40
            let block = (bottom - top) / 7
            let attributes: [NSAttributedString.Key: Any] = [.font: UIFont.systemFont(ofSize: 12, weight: .semibold), .foregroundColor: UIColor(white: 0.55, alpha: 1)]
            for index in 0..<7 {
                let y = top + block * CGFloat(index)
                stroke(margin, CGPoint(x: 30, y: y), CGPoint(x: bounds.width - 30, y: y), 1)
                (days[index] as NSString).draw(at: CGPoint(x: 36, y: y + 6), withAttributes: attributes)
            }
            stroke(margin, CGPoint(x: 30, y: bottom), CGPoint(x: bounds.width - 30, y: bottom), 1)
        default:
            break
        }
    }
}

extension UIImage {
    /// Draws `image` as large as possible inside `bounds` without distorting it, centred.
    @discardableResult
    static func fitting(_ image: UIImage?, in bounds: CGRect) -> Bool {
        guard let image, image.size.width > 0, image.size.height > 0 else { return false }
        let scale = min(bounds.width / image.size.width, bounds.height / image.size.height)
        let size = CGSize(width: image.size.width * scale, height: image.size.height * scale)
        image.draw(in: CGRect(x: bounds.midX - size.width / 2, y: bounds.midY - size.height / 2, width: size.width, height: size.height))
        return true
    }
}
