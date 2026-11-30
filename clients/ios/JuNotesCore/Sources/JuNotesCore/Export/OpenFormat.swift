import Foundation

/// A file of the export, by its path in the ZIP.
public struct ExportFile: Sendable, Equatable {
    public var path: String
    public var data: Data

    public init(path: String, data: Data) {
        self.path = path
        self.data = data
    }
}

/// One page with what lies on it, for the export.
public struct ExportPage: Sendable {
    public var page: Page
    public var strokes: [Stroke]
    public var objects: [PageObject]

    public init(page: Page, strokes: [Stroke], objects: [PageObject]) {
        self.page = page
        self.strokes = strokes
        self.objects = objects
    }
}

/// The open format (PLAN-1.0 F2, docs/OPEN-FORMAT.md, version 1): a notebook as JSON, every page as SVG, the files next to them. The same layout as the server's export, so a
/// ZIP from the iPad and one from the web read alike. This writes the text of it; the app puts the files and zips.
public enum OpenFormat {
    public static let format = "school-notes-export"
    public static let version = 1

    /// A name for a folder: lower case letters and digits, hyphens between, umlauts written out; never empty, never longer than 40.
    public static func slug(_ title: String) -> String {
        let spelled = title.lowercased().replacingOccurrences(of: "ä", with: "ae").replacingOccurrences(of: "ö", with: "oe").replacingOccurrences(of: "ü", with: "ue").replacingOccurrences(of: "ß", with: "ss")
        let plain = spelled.decomposedStringWithCanonicalMapping.unicodeScalars.filter { $0.properties.generalCategory != .nonspacingMark }
        var result = ""
        var pendingHyphen = false
        for scalar in plain {
            let value = scalar.value
            if (value >= 97 && value <= 122) || (value >= 48 && value <= 57) {
                if pendingHyphen, !result.isEmpty { result += "-" }
                pendingHyphen = false
                result.unicodeScalars.append(scalar)
            } else {
                pendingHyphen = true
            }
        }
        if result.isEmpty { return "heft" }
        return String(result.prefix(40)).trimmingCharacters(in: CharacterSet(charactersIn: "-"))
    }

    /// The name of a file in `files/`: the id without hyphens, lower case, and the extension from the first bytes. The same as the web export writes.
    public static func fileName(for asset: UUID, data: Data) -> String {
        asset.uuidString.lowercased().replacingOccurrences(of: "-", with: "") + "." + fileExtension(for: data)
    }

    /// The export could not be made (a value that cannot be written as JSON); the app says so and makes no ZIP.
    public struct Failure: Error, Sendable, Equatable {
        public var reason: String
    }

    public static func folderName(for notebook: Notebook) -> String { slug(notebook.title) + "-" + String(notebook.id.uuidString.lowercased().replacingOccurrences(of: "-", with: "").prefix(8)) }

    /// The extension of a file by its first bytes (the files are JPEG, PNG or PDF).
    public static func fileExtension(for data: Data) -> String {
        let head = [UInt8](data.prefix(8))
        if head.starts(with: [0xFF, 0xD8, 0xFF]) { return "jpg" }
        if head.starts(with: [0x89, 0x50, 0x4E, 0x47]) { return "png" }
        if head.starts(with: [0x25, 0x50, 0x44, 0x46]) { return "pdf" }
        return "bin"
    }

    /// `notebook.json` and the pages of one notebook as SVG; `fileNames` says which asset ended up under which name in `files/`.
    public static func files(notebook: Notebook, folder: [String], pages: [ExportPage], fileNames: [UUID: String], now: Date = Date()) throws -> [ExportFile] {
        var result: [ExportFile] = []
        var listed: [[String: Any]] = []
        for (index, entry) in pages.enumerated() {
            let number = index + 1
            let size = PageGeometry.size(for: notebook, page: entry.page)
            let name = String(format: "pages/%04d.svg", number)
            let page = entry.page
            let ruled = page.content == .drawing && page.customPaper == nil
            let template = ruled ? (page.template ?? notebook.template) : .blank
            result.append(ExportFile(path: name, data: Data(svg(size: size, template: template, strokes: entry.strokes, objects: entry.objects, fileNames: fileNames, backdrop: backdrop(of: page, fileNames: fileNames)).utf8)))
            var item: [String: Any] = ["id": page.id.uuidString.lowercased(), "number": number, "width": size.width, "height": size.height, "svg": name]
            if let template = page.template { item["template"] = template.rawValue }
            if let heading = page.heading { item["heading"] = heading }
            if let printed = page.printedText { item["printedText"] = printed }
            if let solution = page.solution { item["solution"] = solution }
            if !page.additions.isEmpty { item["additions"] = page.additions }
            switch page.content {
            case .drawing: item["content"] = ["type": "drawing"]
            case .scan(let asset): item["content"] = ["type": "scan", "file": fileNames[asset].map { "files/" + $0 } as Any]
            case .pdf(let asset, let pageIndex): item["content"] = ["type": "pdf", "file": fileNames[asset].map { "files/" + $0 } as Any, "pageIndex": pageIndex]
            }
            if let paper = page.customPaper { item["paper"] = ["file": fileNames[paper.assetID].map { "files/" + $0 } as Any, "type": paper.isPDF ? "pdf" : "image", "pageIndex": paper.pageIndex] }
            listed.append(item)
        }
        var book: [String: Any] = ["format": format, "version": version, "id": notebook.id.uuidString.lowercased(), "title": notebook.title, "type": notebook.type.rawValue, "template": notebook.template.rawValue, "folder": folder, "pages": listed]
        if let size = notebook.pageSize { book["pageSize"] = size.rawValue }
        if notebook.landscape { book["landscape"] = true }
        book["createdAt"] = ISO8601DateFormatter().string(from: notebook.createdAt)
        if let cover = notebook.cover {
            var entry: [String: Any] = ["style": cover.style.rawValue, "colorA": cover.colorA, "colorB": cover.colorB]
            if let emoji = cover.emoji { entry["emoji"] = emoji }
            if let asset = cover.assetID, let name = fileNames[asset] { entry["file"] = "files/" + name }
            book["cover"] = entry
        }
        result.append(ExportFile(path: "notebook.json", data: try json(book)))
        return result
    }

    /// The picture under the strokes: a scan, or a picture the page was given as paper; a PDF cannot be an image in a browser, so a PDF page has none (OPEN-FORMAT.md).
    static func backdrop(of page: Page, fileNames: [UUID: String]) -> String? {
        let asset: UUID?
        switch page.content {
        case .scan(let id): asset = id
        case .drawing: asset = page.customPaper.flatMap { $0.isPDF ? nil : $0.assetID }
        case .pdf: asset = nil
        }
        guard let asset, let name = fileNames[asset], name.hasSuffix(".jpg") || name.hasSuffix(".png") else { return nil }
        return name
    }

    public static func manifest(notebooks: [(id: UUID, title: String, path: String)], now: Date) throws -> ExportFile {
        let list = notebooks.map { ["id": $0.id.uuidString.lowercased(), "title": $0.title, "path": $0.path] }
        let object: [String: Any] = ["format": format, "version": version, "app": "School Notes", "exportedAt": ISO8601DateFormatter().string(from: now), "notebooks": list]
        return ExportFile(path: "manifest.json", data: try json(object))
    }

    public static let readme = """
    School Notes: Export
    ====================

    This folder holds notebooks in a form that needs no program of ours.

    manifest.json                         which notebooks there are (and the version of this format)
    notebooks/<name>/notebook.json        one notebook: its pages, their paper and size, headings, texts
    notebooks/<name>/pages/0001.svg       one page as a picture (open it in a browser)
    notebooks/<name>/files/               the scans, PDFs and photos the pages use

    Positions are in page points (an A4 sheet is 595 by 842). Strokes are drawn into the
    SVG as paths. Details: the file OPEN-FORMAT.md of the project.
    """

    static func json(_ object: [String: Any]) throws -> Data {
        guard JSONSerialization.isValidJSONObject(object) else { throw Failure(reason: "not valid JSON") }
        do { return try JSONSerialization.data(withJSONObject: object, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]) } catch { throw Failure(reason: "\(error)") }
    }

    // MARK: A page as SVG

    public static func svg(size: (width: Double, height: Double), template: PageTemplate, strokes: [Stroke], objects: [PageObject], fileNames: [UUID: String], backdrop: String? = nil) -> String {
        var out = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 \(num(size.width)) \(num(size.height))\" width=\"\(num(size.width))\" height=\"\(num(size.height))\">"
        out += "<rect width=\"\(num(size.width))\" height=\"\(num(size.height))\" fill=\"#ffffff\"/>"
        out += paper(template: template, width: size.width, height: size.height)
        if let backdrop { out += "<image href=\"../files/\(escape(backdrop))\" x=\"0\" y=\"0\" width=\"\(num(size.width))\" height=\"\(num(size.height))\" preserveAspectRatio=\"xMidYMid meet\"/>" }
        for object in objects.sorted(by: { $0.z < $1.z }) where object.type != .audio { out += item(object, fileNames: fileNames) }
        out += "<g fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">"
        for stroke in strokes where !stroke.points.isEmpty { out += path(stroke) }
        out += "</g>"
        for object in objects where object.type == .audio { out += item(object, fileNames: fileNames) }
        return out + "</svg>"
    }

    private static func paper(template: PageTemplate, width: Double, height: Double) -> String {
        var out = "<g stroke=\"#c7ddf5\" stroke-width=\"0.6\">"
        if let spacing = template.lineSpacing {
            var y = max(template.lineTop, spacing)
            while y < height {
                out += "<line x1=\"0\" y1=\"\(num(y))\" x2=\"\(num(width))\" y2=\"\(num(y))\"/>"
                y += spacing
            }
        }
        if let step = template.gridSpacing {
            var y = step
            while y < height {
                out += "<line x1=\"0\" y1=\"\(num(y))\" x2=\"\(num(width))\" y2=\"\(num(y))\"/>"
                y += step
            }
            var x = step
            while x < width {
                out += "<line x1=\"\(num(x))\" y1=\"0\" x2=\"\(num(x))\" y2=\"\(num(height))\"/>"
                x += step
            }
        }
        out += "</g>"
        if template.hasMargin { out += "<line x1=\"64\" y1=\"0\" x2=\"64\" y2=\"\(num(height))\" stroke=\"#f5a3a3\" stroke-width=\"1\"/>" }
        if let step = template.dotSpacing {
            out += "<g fill=\"#b3b3b3\">"
            var y = step
            while y < height {
                var x = step
                while x < width {
                    out += "<circle cx=\"\(num(x))\" cy=\"\(num(y))\" r=\"0.9\"/>"
                    x += step
                }
                y += step
            }
            out += "</g>"
        }
        return out
    }

    private static func path(_ stroke: Stroke) -> String {
        let marker = stroke.tool == .marker
        let width = clamp(stroke.width, 0.5, 60)
        var d = "M\(num(stroke.points[0].x)) \(num(stroke.points[0].y))"
        if stroke.points.count == 1 { d += " l0.01 0" }
        for point in stroke.points.dropFirst() { d += " L\(num(point.x)) \(num(point.y))" }
        return "<path d=\"\(d)\" stroke=\"\(safeColor(stroke.color, "#000000"))\" stroke-width=\"\(num(width))\"\(marker ? " stroke-opacity=\"0.45\"" : "")/>"
    }

    private static func item(_ object: PageObject, fileNames: [UUID: String]) -> String {
        // the same bounds as the server's renderer: nothing from the data is trusted to be finite or small
        let x = clamp(object.x, -5000, 5000), y = clamp(object.y, -5000, 5000), w = clamp(object.width, 1, 5000), h = clamp(object.height, 1, 5000)
        var out = "<g transform=\"rotate(\(num(clamp(object.rotation, -3600, 3600))) \(num(x + w / 2)) \(num(y + h / 2)))\">"
        switch object.type {
        case .text:
            let lines = (object.text ?? "").split(separator: "\n", omittingEmptySubsequences: false)
            let size = clamp(object.fontSize, 6, 200)
            out += "<text font-family=\"sans-serif\" font-size=\"\(num(size))\" fill=\"\(safeColor(object.color, "#1d1d1f"))\">"
            for (index, line) in lines.enumerated() { out += "<tspan x=\"\(num(x))\" y=\"\(num(y + size * Double(index + 1)))\">\(escape(String(line)))</tspan>" }
            out += "</text>"
        case .image:
            if let asset = object.assetID, let name = fileNames[asset] {
                out += "<image href=\"../files/\(escape(name))\" x=\"\(num(x))\" y=\"\(num(y))\" width=\"\(num(w))\" height=\"\(num(h))\" preserveAspectRatio=\"xMidYMid slice\"/>"
            } else {
                out += "<rect x=\"\(num(x))\" y=\"\(num(y))\" width=\"\(num(w))\" height=\"\(num(h))\" fill=\"#eeeeee\"/>"
            }
        case .sticker:
            let glyph = (object.text ?? "").contains(where: { $0.isASCII && $0.isLetter }) || (object.text ?? "").isEmpty ? "★" : (object.text ?? "★")
            out += "<text x=\"\(num(x + w / 2))\" y=\"\(num(y + h / 2))\" font-size=\"\(num(min(w, h) * 0.8))\" text-anchor=\"middle\" dominant-baseline=\"central\">\(escape(glyph))</text>"
        case .tape:
            out += "<rect x=\"\(num(x))\" y=\"\(num(y))\" width=\"\(num(w))\" height=\"\(num(h))\" fill=\"\(safeColor(object.color, "#ffd15c"))\" fill-opacity=\"0.62\"/>"
        case .link:
            out += "<rect x=\"\(num(x))\" y=\"\(num(y))\" width=\"\(num(w))\" height=\"\(num(h))\" rx=\"\(num(h / 2))\" fill=\"#ece9fd\" stroke=\"#6c5ce7\"/><text x=\"\(num(x + w / 2))\" y=\"\(num(y + h / 2))\" font-size=\"\(num(min(14, h * 0.45)))\" text-anchor=\"middle\" dominant-baseline=\"central\" fill=\"#3d2fb5\">↪ \(escape(object.text ?? ""))</text>"
        case .cover:
            out += "<rect x=\"\(num(x))\" y=\"\(num(y))\" width=\"\(num(w))\" height=\"\(num(h))\" rx=\"4\" fill=\"\(safeColor(object.color, "#6c5ce7"))\" fill-opacity=\"0.12\" stroke=\"\(safeColor(object.color, "#6c5ce7"))\" stroke-opacity=\"0.5\"/>"
        case .audio:
            out += "<rect x=\"\(num(x))\" y=\"\(num(y))\" width=\"\(num(w))\" height=\"\(num(h))\" rx=\"\(num(h / 2))\" fill=\"#6c5ce7\"/><text x=\"\(num(x + w / 2))\" y=\"\(num(y + h / 2))\" font-size=\"\(num(min(14, h * 0.45)))\" text-anchor=\"middle\" dominant-baseline=\"central\" fill=\"#ffffff\">▶ Aufnahme</text>"
        }
        return out + "</g>"
    }

    /// A colour from the data goes into an attribute, so only a plain hex colour passes.
    static func safeColor(_ color: String?, _ fallback: String) -> String {
        guard let color, color.hasPrefix("#"), [4, 7, 9].contains(color.count), color.dropFirst().allSatisfy(\.isHexDigit) else { return fallback }
        return color
    }

    static func clamp(_ value: Double, _ low: Double, _ high: Double) -> Double { value.isFinite ? min(high, max(low, value)) : low }

    /// Text from the data goes into XML: control characters below U+0020 (but newline and tab) are not allowed there at all, so they are dropped; the rest is encoded.
    static func escape(_ text: String) -> String {
        String(String.UnicodeScalarView(text.unicodeScalars.filter { $0.value >= 0x20 || $0 == "\n" || $0 == "\t" })).replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;").replacingOccurrences(of: "\"", with: "&quot;")
    }

    static func num(_ value: Double) -> String {
        guard value.isFinite else { return "0" }
        // never convert a huge value to Int (that traps): anything beyond a trillion is drawn as the limit
        let rounded = (min(max(value, -1e12), 1e12) * 100).rounded() / 100
        return rounded == rounded.rounded() ? String(Int(rounded)) : String(rounded)
    }
}
