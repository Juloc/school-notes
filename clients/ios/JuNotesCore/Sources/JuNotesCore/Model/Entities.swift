import Foundation

/// A thing that syncs: it knows its kind, its parent and how it becomes the payload of a `SyncChange`.
public protocol SyncEntity: Codable, Sendable, Equatable, Identifiable where ID == UUID {
    static var kind: EntityKind { get }
    /// The payload keys this version of the app reads and writes.
    static var knownKeys: Set<String> { get }
    var parentID: UUID? { get }
    /// Payload fields of a later version that this one does not know: kept as they came and written back unchanged,
    /// so that saving a page here does not erase what a newer app put into it (the server replaces the whole payload).
    var unknownFields: [String: JSONValue] { get set }
}

extension SyncEntity {
    /// The change that creates or updates this entity on the server.
    public func change() throws -> SyncChange {
        SyncChange(kind: Self.kind, id: id, parentID: parentID, payload: try EntityCoding.entityPayload(self))
    }

    /// The change that removes it for good. Moving it to the trash is an update with `trashedAt`, not this.
    public func deletion() -> SyncChange {
        SyncChange(kind: Self.kind, id: id, parentID: parentID, payload: nil, deleted: true)
    }
}

public enum EntityCoding {
    public enum Failure: Error, Equatable {
        case notDecodable(EntityKind)
    }

    static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        encoder.outputFormatting = [.sortedKeys]
        return encoder
    }()

    static let decoder: JSONDecoder = {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return decoder
    }()

    static func payload(_ value: some Encodable) throws -> JSONValue {
        try decoder.decode(JSONValue.self, from: encoder.encode(value))
    }

    static func decode<T: Decodable>(_ payload: JSONValue) throws -> T {
        try decoder.decode(T.self, from: encoder.encode(payload))
    }

    /// An entity's payload with the fields of a later version it carried along; a field this version knows is always its own.
    static func entityPayload<T: SyncEntity>(_ value: T) throws -> JSONValue {
        guard case .object(var fields) = try payload(value) else { return try payload(value) }
        for (key, field) in value.unknownFields where !T.knownKeys.contains(key) && fields[key] == nil { fields[key] = field }
        return .object(fields)
    }

    /// Decodes an entity and keeps the payload fields it does not know.
    static func entity<T: SyncEntity>(_ payload: JSONValue) throws -> T {
        var value: T = try decode(payload)
        if case .object(let fields) = payload { value.unknownFields = fields.filter { !T.knownKeys.contains($0.key) } }
        return value
    }
}

/// A folder. A folder that is also a subject ("Fach") carries marks and cards; one that is not just holds things.
/// On the wire and in the database this is still kind `subject`, so nothing already stored changes.
public struct Subject: SyncEntity {
    public static let kind = EntityKind.subject

    public var id: UUID
    public var name: String
    /// A hex colour such as "#0a84ff".
    public var color: String
    /// An SF Symbol name.
    public var symbol: String
    public var sort: Int
    /// The folder this one lies in; nil at the top level.
    public var folderID: UUID?
    /// Only subjects take part in marks, cards and "which lesson is on now".
    public var isSubject: Bool
    public var cover: Cover?
    /// How a subject is graded: scale, shares of oral and written, main subject. Folders that are no subject ignore it.
    public var grading: GradingSettings
    public var favorite: Bool
    public var tags: [String]
    /// Holds data about children: nothing in it goes to the AI or into the system search without her saying yes.
    public var sensitive: Bool
    /// Marks the folder as a school year: the year it begins in, so 2026 is 2026/27. Subjects inside belong to that year.
    public var schoolYear: Int?
    /// A finished school year: its subjects no longer count for the timetable, "Heute" and the cards, and the marks stay readable.
    public var closed: Bool

    public var unknownFields: [String: JSONValue] = [:]
    public var parentID: UUID? { folderID }

    public init(id: UUID = UUID(), name: String, color: String = "#0a84ff", symbol: String = "book", sort: Int = 0, folderID: UUID? = nil, isSubject: Bool = true, cover: Cover? = nil, grading: GradingSettings = GradingSettings(), favorite: Bool = false, tags: [String] = [], sensitive: Bool = false, schoolYear: Int? = nil, closed: Bool = false) {
        self.id = id
        self.name = name
        self.color = color
        self.symbol = symbol
        self.sort = sort
        self.folderID = folderID
        self.isSubject = isSubject
        self.cover = cover
        self.grading = grading
        self.favorite = favorite
        self.tags = tags
        self.sensitive = sensitive
        self.schoolYear = schoolYear
        self.closed = closed
    }

    enum CodingKeys: String, CodingKey, CaseIterable { case name, color, symbol, sort, isSubject, cover, grading, favorite, tags, sensitive, schoolYear, closed }
    public static let knownKeys = Set(CodingKeys.allCases.map(\.stringValue))

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        id = UUID()
        folderID = nil
        name = try values.decode(String.self, forKey: .name)
        color = try values.decodeIfPresent(String.self, forKey: .color) ?? "#0a84ff"
        symbol = try values.decodeIfPresent(String.self, forKey: .symbol) ?? "book"
        sort = try values.decodeIfPresent(Int.self, forKey: .sort) ?? 0
        isSubject = try values.decodeIfPresent(Bool.self, forKey: .isSubject) ?? true
        cover = try? values.decodeIfPresent(Cover.self, forKey: .cover)
        grading = (try? values.decodeIfPresent(GradingSettings.self, forKey: .grading)) ?? GradingSettings()
        favorite = try values.decodeIfPresent(Bool.self, forKey: .favorite) ?? false
        tags = try values.decodeIfPresent([String].self, forKey: .tags) ?? []
        sensitive = try values.decodeIfPresent(Bool.self, forKey: .sensitive) ?? false
        schoolYear = try values.decodeIfPresent(Int.self, forKey: .schoolYear)
        closed = try values.decodeIfPresent(Bool.self, forKey: .closed) ?? false
    }

    public static func decode(_ record: SyncRecord) throws -> Subject {
        guard record.kind == kind, !record.deleted, let payload = record.payload else { throw EntityCoding.Failure.notDecodable(record.kind) }
        var subject: Subject = try EntityCoding.entity(payload)
        subject.id = record.id
        subject.folderID = record.parentID
        return subject
    }
}

public typealias Folder = Subject

public enum NotebookKind: String, Sendable, Codable, Equatable {
    /// Pages one below the other, with pages added as she writes.
    case pages
    /// One endless surface.
    case whiteboard
}

public enum PageTemplate: String, Sendable, Codable, Equatable, CaseIterable {
    case blank, ruled, grid, dotted, cornell
    /// Lines 5 and 7 mm apart, squares 5 and 10 mm, a list of boxes to tick and a week planner.
    case ruledFine, ruledMedium, gridFine, gridLarge, checklist, planner

    public var title: String {
        switch self {
        case .blank: "Leer"
        case .ruled: "Liniert, 10 mm"
        case .ruledMedium: "Liniert, 7 mm"
        case .ruledFine: "Liniert, 5 mm"
        case .grid: "Kariert, 7 mm"
        case .gridFine: "Kariert, 5 mm"
        case .gridLarge: "Kariert, 10 mm"
        case .dotted: "Gepunktet"
        case .cornell: "Cornell"
        case .checklist: "Checkliste"
        case .planner: "Wochenplan"
        }
    }

    /// Distance of the printed lines in page points (the page is 595 by 842), nil when the paper has no ruling.
    public var lineSpacing: Double? {
        switch self {
        case .ruled, .cornell: 28
        case .ruledMedium: 20
        case .ruledFine: 14
        default: nil
        }
    }

    /// Where the first line may stand.
    public var lineTop: Double {
        switch self {
        case .ruled: 60
        case .cornell: 90
        case .ruledMedium, .ruledFine: 50
        default: 0
        }
    }

    public var hasMargin: Bool { self == .ruled || self == .ruledMedium || self == .ruledFine }

    public var gridSpacing: Double? {
        switch self {
        case .grid: 20
        case .gridFine: 14
        case .gridLarge: 28
        default: nil
        }
    }

    public var dotSpacing: Double? { self == .dotted ? 20 : nil }
}

public struct Notebook: SyncEntity {
    public static let kind = EntityKind.notebook

    public var id: UUID
    public var subjectID: UUID?
    public var title: String
    public var type: NotebookKind
    public var template: PageTemplate
    public var createdAt: Date
    /// Set when it went to the trash; it is deleted for good after `Trash.retention`.
    public var trashedAt: Date?
    public var cover: Cover?
    public var favorite: Bool
    /// Opening it asks for Face ID or the code of the iPad.
    public var locked: Bool
    public var tags: [String]
    /// Holds data about children, see `Subject.sensitive`.
    public var sensitive: Bool
    /// The sheet of its pages unless a page has its own (nil: A4), and whether they are turned (PLAN-1.0 C1).
    public var pageSize: PageSizeKind?
    public var landscape: Bool

    /// The folder it lies in (the field is still called `subjectID`, as it was when folders were only subjects).
    public var unknownFields: [String: JSONValue] = [:]
    public var parentID: UUID? { subjectID }

    public init(id: UUID = UUID(), subjectID: UUID? = nil, title: String, type: NotebookKind = .pages, template: PageTemplate = .ruled, createdAt: Date = Date(), trashedAt: Date? = nil, cover: Cover? = nil, favorite: Bool = false, locked: Bool = false, tags: [String] = [], sensitive: Bool = false, pageSize: PageSizeKind? = nil, landscape: Bool = false) {
        self.id = id
        self.subjectID = subjectID
        self.title = title
        self.type = type
        self.template = template
        self.createdAt = createdAt
        self.trashedAt = trashedAt
        self.cover = cover
        self.favorite = favorite
        self.locked = locked
        self.tags = tags
        self.sensitive = sensitive
        self.pageSize = pageSize
        self.landscape = landscape
    }

    enum CodingKeys: String, CodingKey, CaseIterable { case title, type, template, createdAt, trashedAt, cover, favorite, locked, tags, sensitive, pageSize, landscape }
    public static let knownKeys = Set(CodingKeys.allCases.map(\.stringValue))

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        id = UUID()
        subjectID = nil
        title = try values.decode(String.self, forKey: .title)
        type = try values.decodeIfPresent(NotebookKind.self, forKey: .type) ?? .pages
        template = try values.decodeIfPresent(PageTemplate.self, forKey: .template) ?? .ruled
        createdAt = try values.decode(Date.self, forKey: .createdAt)
        trashedAt = try values.decodeIfPresent(Date.self, forKey: .trashedAt)
        cover = try? values.decodeIfPresent(Cover.self, forKey: .cover)
        favorite = try values.decodeIfPresent(Bool.self, forKey: .favorite) ?? false
        locked = try values.decodeIfPresent(Bool.self, forKey: .locked) ?? false
        tags = try values.decodeIfPresent([String].self, forKey: .tags) ?? []
        sensitive = try values.decodeIfPresent(Bool.self, forKey: .sensitive) ?? false
        pageSize = (try? values.decodeIfPresent(PageSizeKind.self, forKey: .pageSize)) ?? nil
        landscape = try values.decodeIfPresent(Bool.self, forKey: .landscape) ?? false
    }

    /// The record's parent is the folder, which the payload does not repeat.
    public static func decode(_ record: SyncRecord) throws -> Notebook {
        guard record.kind == kind, !record.deleted, let payload = record.payload else { throw EntityCoding.Failure.notDecodable(record.kind) }
        var notebook: Notebook = try EntityCoding.entity(payload)
        notebook.id = record.id
        notebook.subjectID = record.parentID
        return notebook
    }
}

public enum PageContent: Sendable, Codable, Equatable {
    case drawing
    /// A scanned sheet; the image is a file on the device and on the server.
    case scan(assetID: UUID)
    case pdf(assetID: UUID, pageIndex: Int)

    private enum CodingKeys: String, CodingKey { case type, assetID, pageIndex }

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        switch try values.decode(String.self, forKey: .type) {
        case "scan": self = .scan(assetID: try values.decode(UUID.self, forKey: .assetID))
        case "pdf": self = .pdf(assetID: try values.decode(UUID.self, forKey: .assetID), pageIndex: try values.decode(Int.self, forKey: .pageIndex))
        default: self = .drawing
        }
    }

    public func encode(to encoder: any Encoder) throws {
        var values = encoder.container(keyedBy: CodingKeys.self)
        switch self {
        case .drawing: try values.encode("drawing", forKey: .type)
        case .scan(let assetID):
            try values.encode("scan", forKey: .type)
            try values.encode(assetID, forKey: .assetID)
        case .pdf(let assetID, let pageIndex):
            try values.encode("pdf", forKey: .type)
            try values.encode(assetID, forKey: .assetID)
            try values.encode(pageIndex, forKey: .pageIndex)
        }
    }
}

/// A picture or a PDF page used as the paper of a page: a template of her own (PLAN-1.0 C3). The file travels like a scan does.
public struct CustomPaper: Sendable, Codable, Equatable {
    public var assetID: UUID
    public var isPDF: Bool
    public var pageIndex: Int

    public init(assetID: UUID, isPDF: Bool, pageIndex: Int = 0) {
        self.assetID = assetID
        self.isPDF = isPDF
        self.pageIndex = pageIndex
    }
}

/// A template in the small collection (PLAN-1.0 C3): kept on this iPad, the file goes to the server with the pages that use it.
public struct PaperTemplate: Sendable, Codable, Equatable, Identifiable {
    public var id: UUID
    public var name: String
    public var paper: CustomPaper

    public init(id: UUID = UUID(), name: String, paper: CustomPaper) {
        self.id = id
        self.name = name
        self.paper = paper
    }
}

/// The templates she keeps: a handful, the newest first, no two with the same file.
public struct PaperTemplates: Sendable, Codable, Equatable {
    public static let maximum = 30
    public private(set) var items: [PaperTemplate]

    public init(items: [PaperTemplate] = []) { self.items = Array(items.prefix(Self.maximum)) }

    @discardableResult
    public mutating func add(_ template: PaperTemplate) -> Bool {
        guard !items.contains(where: { $0.paper.assetID == template.paper.assetID }), items.count < Self.maximum else { return false }
        items.insert(template, at: 0)
        return true
    }

    public mutating func remove(_ id: UUID) { items.removeAll { $0.id == id } }

    public mutating func rename(_ id: UUID, to name: String) {
        let clean = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if !clean.isEmpty, let index = items.firstIndex(where: { $0.id == id }) { items[index].name = String(clean.prefix(60)) }
    }

    public func encoded() -> Data? { try? JSONEncoder().encode(self) }

    public static func decode(_ data: Data?) -> PaperTemplates {
        guard let data, let value = try? JSONDecoder().decode(PaperTemplates.self, from: data) else { return PaperTemplates() }
        return PaperTemplates(items: value.items)
    }
}

public struct Page: SyncEntity {
    public static let kind = EntityKind.page

    public var id: UUID
    public var notebookID: UUID
    /// Orders the pages of a notebook; see `PageOrder`.
    public var sort: String
    public var template: PageTemplate?
    public var content: PageContent
    public var autoCreated: Bool
    /// A line at the top of the page, such as "Do 19.11. · Mathe", which "Neue Seite für jetzt" writes.
    public var heading: String?
    /// Text printed on the page by the app, such as the tasks of a mock test; she writes around it.
    public var printedText: String?
    /// The solution to what is printed, which she can uncover after trying.
    public var solution: String?
    /// Suggestions from "Ergänzen und Prüfen" that she accepted; shown in a box on the page and never mixed into her handwriting.
    public var additions: [String]
    public var trashedAt: Date?
    /// A bookmark, listed in the outline of the notebook.
    public var bookmarked: Bool
    /// Its own sheet and turning, when it differs from the notebook's (PLAN-1.0 C1); nil follows the notebook.
    public var pageSize: PageSizeKind?
    public var landscape: Bool?
    /// A picture or a PDF page as the paper (PLAN-1.0 C3); it replaces the printed ruling.
    public var customPaper: CustomPaper?
    /// A name for the bookmark of this page, shown in the outline of the notebook (PLAN-1.0 C5).
    public var bookmarkTitle: String?
    /// The text the iPad read from her handwriting on this page, kept so the server can search it (PLAN-1.0 G1). Only the iPad writes it; at most `maximumRecognizedText` characters.
    public var recognizedText: String?

    public var unknownFields: [String: JSONValue] = [:]
    public var parentID: UUID? { notebookID }

    public init(id: UUID = UUID(), notebookID: UUID, sort: String, template: PageTemplate? = nil, content: PageContent = .drawing, autoCreated: Bool = false, heading: String? = nil, printedText: String? = nil, solution: String? = nil, additions: [String] = [], trashedAt: Date? = nil, bookmarked: Bool = false, pageSize: PageSizeKind? = nil, landscape: Bool? = nil, customPaper: CustomPaper? = nil, bookmarkTitle: String? = nil, recognizedText: String? = nil) {
        self.id = id
        self.notebookID = notebookID
        self.sort = sort
        self.template = template
        self.content = content
        self.autoCreated = autoCreated
        self.heading = heading
        self.printedText = printedText
        self.solution = solution
        self.additions = additions
        self.trashedAt = trashedAt
        self.bookmarked = bookmarked
        self.pageSize = pageSize
        self.landscape = landscape
        self.customPaper = customPaper
        self.bookmarkTitle = bookmarkTitle
        self.recognizedText = recognizedText
    }

    enum CodingKeys: String, CodingKey, CaseIterable { case sort, template, content, autoCreated, heading, printedText, solution, additions, trashedAt, bookmarked, pageSize, landscape, customPaper = "paper", bookmarkTitle, recognizedText }
    public static let knownKeys = Set(CodingKeys.allCases.map(\.stringValue))

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        id = UUID()
        notebookID = UUID()
        sort = try values.decode(String.self, forKey: .sort)
        template = try values.decodeIfPresent(PageTemplate.self, forKey: .template)
        content = try values.decodeIfPresent(PageContent.self, forKey: .content) ?? .drawing
        autoCreated = try values.decodeIfPresent(Bool.self, forKey: .autoCreated) ?? false
        heading = try values.decodeIfPresent(String.self, forKey: .heading)
        printedText = try values.decodeIfPresent(String.self, forKey: .printedText)
        solution = try values.decodeIfPresent(String.self, forKey: .solution)
        additions = try values.decodeIfPresent([String].self, forKey: .additions) ?? []
        trashedAt = try values.decodeIfPresent(Date.self, forKey: .trashedAt)
        bookmarked = try values.decodeIfPresent(Bool.self, forKey: .bookmarked) ?? false
        pageSize = (try? values.decodeIfPresent(PageSizeKind.self, forKey: .pageSize)) ?? nil
        landscape = try values.decodeIfPresent(Bool.self, forKey: .landscape)
        customPaper = (try? values.decodeIfPresent(CustomPaper.self, forKey: .customPaper)) ?? nil
        bookmarkTitle = try values.decodeIfPresent(String.self, forKey: .bookmarkTitle)
        recognizedText = try values.decodeIfPresent(String.self, forKey: .recognizedText)
    }

    public static func decode(_ record: SyncRecord) throws -> Page {
        guard record.kind == kind, !record.deleted, let payload = record.payload, let parent = record.parentID else { throw EntityCoding.Failure.notDecodable(record.kind) }
        var page: Page = try EntityCoding.entity(payload)
        page.id = record.id
        page.notebookID = parent
        return page
    }
}

extension Stroke {
    /// Strokes belong to a page, which the stroke itself does not know.
    public func change(pageID: UUID) throws -> SyncChange {
        SyncChange(kind: .stroke, id: id, parentID: pageID, payload: try EntityCoding.payload(self))
    }

    public func deletion(pageID: UUID) -> SyncChange {
        SyncChange(kind: .stroke, id: id, parentID: pageID, payload: nil, deleted: true)
    }

    /// A stroke straight from its payload bytes, without the generic JSON tree in between (same decoder as `EntityCoding.decode`).
    public static func decodePayload(_ data: Data, id: UUID) throws -> Stroke {
        var stroke = try EntityCoding.decoder.decode(Stroke.self, from: data)
        stroke.id = id
        return stroke
    }

    public static func decode(_ record: SyncRecord) throws -> (stroke: Stroke, pageID: UUID) {
        guard record.kind == .stroke, !record.deleted, let payload = record.payload, let page = record.parentID else { throw EntityCoding.Failure.notDecodable(record.kind) }
        var stroke: Stroke = try EntityCoding.decode(payload)
        stroke.id = record.id
        return (stroke, page)
    }
}

extension Page {
    public static let maximumRecognizedText = 30_000

    /// The page with this recognised text, or nil when that changes nothing (the text is the same, or empty and there was none). Empty text clears it; a long text is cut.
    public func settingRecognizedText(_ text: String) -> Page? {
        let clean = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let value: String? = clean.isEmpty ? nil : String(clean.prefix(Self.maximumRecognizedText))
        guard value != recognizedText else { return nil }
        var copy = self
        copy.recognizedText = value
        return copy
    }

    /// The files this page needs on a device: its scan or PDF and the file of a template of her own used as the paper (PLAN-1.0 C3).
    public var assetIDs: [UUID] {
        var ids: [UUID] = []
        switch content {
        case .scan(let id), .pdf(let id, _): ids.append(id)
        case .drawing: break
        }
        if let paper = customPaper?.assetID { ids.append(paper) }
        return ids
    }

    /// A new page after another: it takes over the paper and the sheet of the one before (PLAN-1.0 C2), so a notebook that changes paper half way goes on with it.
    /// A scanned or imported page leaves its content behind; only the printed paper and the size follow.
    public static func following(_ previous: Page?, in notebookID: UUID, sort: String, autoCreated: Bool) -> Page {
        Page(notebookID: notebookID, sort: sort, template: previous?.template, autoCreated: autoCreated, pageSize: previous?.pageSize, landscape: previous?.landscape, customPaper: previous?.customPaper)
    }
}
