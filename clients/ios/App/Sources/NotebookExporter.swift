import JuNotesCore
import CoreText
import PDFKit
import PencilKit
import UIKit

/// A notebook as a PDF (PLAN-1.0 F1): every page with its printed lines, scans and the text the app printed; her strokes as vector paths (sharp at any zoom, nothing rasterised),
/// an invisible text layer from the recognition of her handwriting so the file can be searched, and the outline of the notebook (named bookmarks, chapters of imported PDFs)
/// as the bookmarks of the PDF. All in one file, whole or a few pages; where she can open it in any other app.
enum NotebookExporter {
    @MainActor
    static func pdf(for notebook: Notebook, store: SQLiteStore, only pageIDs: Set<UUID>? = nil) async throws -> Data {
        // all pages, or only the ones chosen (PLAN-1.0 C5), in the order of the notebook
        let pages = try await store.pages(notebookID: notebook.id).filter { pageIDs?.contains($0.id) ?? true }
        func bounds(of page: Page?) -> CGRect {
            let size = PageGeometry.size(for: notebook, page: page)
            return CGRect(x: 0, y: 0, width: size.width, height: size.height)
        }

        var rendered: [(Page, [Stroke], String)] = []
        for page in pages { rendered.append((page, try await store.strokes(pageID: page.id), (try await store.indexedText(pageID: page.id)) ?? "")) }

        let info: [String: Any] = [kCGPDFContextTitle as String: notebook.title, kCGPDFContextCreator as String: "School Notes"]
        let format = UIGraphicsPDFRendererFormat()
        format.documentInfo = info
        let data = UIGraphicsPDFRenderer(bounds: bounds(of: pages.first), format: format).pdfData { context in
            for (page, strokes, text) in rendered {
                // every page in its own size (A5, Letter, landscape ...)
                let pageBounds = bounds(of: page)
                context.beginPage(withBounds: pageBounds, pageInfo: [:])
                draw(page, strokes: strokes, notebook: notebook, in: pageBounds, context: context.cgContext)
                drawInvisibleText(text, in: pageBounds, context: context.cgContext)
            }
            if rendered.isEmpty { context.beginPage() }
        }
        var outlines: [UUID: [PDFOutlineItem]] = [:]
        for page in pages {
            if case .pdf(let asset, _) = page.content, outlines[asset] == nil { outlines[asset] = PDFPages.shared.outline(asset) }
        }
        return addBookmarks(NotebookOutline.entries(pages: pages, pdfOutlines: outlines), to: data)
    }

    /// The outline of the notebook as the bookmarks of the PDF, nested by level.
    private static func addBookmarks(_ entries: [OutlineEntry], to data: Data) -> Data {
        guard !entries.isEmpty, let document = PDFDocument(data: data) else { return data }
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
        return document.dataRepresentation() ?? data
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

    @MainActor
    private static func draw(_ page: Page, strokes: [Stroke], notebook: Notebook, in bounds: CGRect, context: CGContext) {
        UIColor.white.setFill()
        context.fill(bounds)

        switch page.content {
        case .drawing:
            if let paper = page.customPaper {
                let image = paper.isPDF ? PDFPages.shared.image(assetID: paper.assetID, pageIndex: paper.pageIndex, width: bounds.width * 2) : AssetFiles.image(for: paper.assetID)
                UIImage.fitting(image, in: bounds)
            } else {
                drawPaper(page.template ?? notebook.template, in: bounds, context: context)
            }
        case .scan(let id): UIImage.fitting(AssetFiles.image(for: id), in: bounds)
        case .pdf(let id, let index): UIImage.fitting(PDFPages.shared.image(assetID: id, pageIndex: index, width: bounds.width), in: bounds)
        }

        let margin = bounds.width * 0.12
        if let heading = page.heading {
            (heading as NSString).draw(at: CGPoint(x: margin, y: 14), withAttributes: [.font: UIFont.systemFont(ofSize: 10), .foregroundColor: UIColor(white: 0.45, alpha: 1)])
        }
        if let printed = page.printedText {
            (printed as NSString).draw(in: CGRect(x: margin, y: bounds.width * 0.08, width: bounds.width - margin - bounds.width * 0.06, height: bounds.height * 0.5), withAttributes: [.font: UIFont.systemFont(ofSize: 12), .foregroundColor: UIColor.black])
        }

        drawStrokes(strokes, context: context)

        if !page.additions.isEmpty {
            let text = "Ergänzungen\n" + page.additions.joined(separator: "\n")
            let box = CGRect(x: 14, y: bounds.height - 90, width: bounds.width - 28, height: 76)
            UIColor(red: 0.88, green: 0.96, blue: 0.9, alpha: 1).setFill()
            UIBezierPath(roundedRect: box, cornerRadius: 6).fill()
            (text as NSString).draw(in: box.insetBy(dx: 8, dy: 6), withAttributes: [.font: UIFont.systemFont(ofSize: 10), .foregroundColor: UIColor.black])
        }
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
