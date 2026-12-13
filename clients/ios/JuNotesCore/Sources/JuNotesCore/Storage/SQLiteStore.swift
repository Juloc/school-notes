#if canImport(SQLite3)
import Foundation
import SQLite3

private let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

public struct SQLiteFailure: Error, Equatable, CustomStringConvertible {
    public var message: String
    public var description: String { message }
}

enum SQLiteValue {
    case null
    case int(Int64)
    case text(String)
}

/// One row, valid only while the query callback runs.
struct SQLiteRow {
    let statement: OpaquePointer

    func text(_ column: Int32) -> String? {
        sqlite3_column_type(statement, column) == SQLITE_NULL ? nil : String(cString: sqlite3_column_text(statement, column))
    }

    func int(_ column: Int32) -> Int64 { sqlite3_column_int64(statement, column) }
}

/// A thin wrapper around one SQLite connection. Not thread-safe by itself: `SQLiteStore` keeps it inside an actor.
final class SQLiteConnection {
    private var handle: OpaquePointer?

    init(path: String) throws {
        guard sqlite3_open_v2(path, &handle, SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX, nil) == SQLITE_OK else {
            throw SQLiteFailure(message: "open: " + lastError())
        }
        try execute("pragma journal_mode = wal")
        try execute("pragma synchronous = normal")
    }

    deinit { sqlite3_close(handle) }

    private func lastError() -> String { handle.map { String(cString: sqlite3_errmsg($0)) } ?? "no connection" }

    func execute(_ sql: String) throws {
        guard sqlite3_exec(handle, sql, nil, nil, nil) == SQLITE_OK else { throw SQLiteFailure(message: lastError()) }
    }

    func run(_ sql: String, _ parameters: [SQLiteValue] = []) throws {
        _ = try query(sql, parameters) { _ in () }
    }

    func query<T>(_ sql: String, _ parameters: [SQLiteValue] = [], _ map: (SQLiteRow) throws -> T) throws -> [T] {
        var statement: OpaquePointer?
        guard sqlite3_prepare_v2(handle, sql, -1, &statement, nil) == SQLITE_OK, let statement else { throw SQLiteFailure(message: "prepare: " + lastError()) }
        defer { sqlite3_finalize(statement) }

        for (offset, value) in parameters.enumerated() {
            let index = Int32(offset + 1)
            switch value {
            case .null: sqlite3_bind_null(statement, index)
            case .int(let number): sqlite3_bind_int64(statement, index, number)
            case .text(let text): sqlite3_bind_text(statement, index, text, -1, transient)
            }
        }

        var rows: [T] = []
        while true {
            switch sqlite3_step(statement) {
            case SQLITE_ROW: rows.append(try map(SQLiteRow(statement: statement)))
            case SQLITE_DONE: return rows
            default: throw SQLiteFailure(message: "step: " + lastError())
            }
        }
    }

    func transaction<T>(_ body: () throws -> T) throws -> T {
        try execute("begin immediate")
        do {
            let result = try body()
            try execute("commit")
            return result
        } catch {
            try? execute("rollback")
            throw error
        }
    }
}

public struct SearchHit: Sendable, Equatable {
    public var pageID: UUID
    public var notebookID: UUID
    /// A short piece of the page text with the match between « and ».
    public var snippet: String
}

/// The device's database: every entity, the outbox of changes still to send, the sync cursor and a full-text index of what the pages say.
public actor SQLiteStore: SyncStore {
    private let database: SQLiteConnection
    private let encoder = EntityCoding.encoder
    private var droppedUnreadable = 0

    /// Pass ":memory:" for a throwaway database, as the tests do.
    public init(path: String) throws {
        database = try SQLiteConnection(path: path)
        try database.execute("""
        create table if not exists entities (
            kind text not null, id text not null, parent_id text, payload text, deleted integer not null default 0,
            primary key (kind, id));
        create index if not exists entities_parent on entities (kind, parent_id);
        create table if not exists outbox (
            seq integer primary key autoincrement, kind text not null, id text not null, parent_id text, payload text, deleted integer not null);
        create table if not exists meta (key text primary key, value text not null);
        create table if not exists assets (id text primary key, uploaded integer not null default 0);
        create virtual table if not exists page_text using fts5(page_id unindexed, notebook_id unindexed, body, tokenize = 'unicode61 remove_diacritics 2');
        """)
    }

    // MARK: Local writes

    /// What she does: it shows at once and waits in the outbox until the next sync.
    /// A change to a notebook somebody else shared with her is kept only where the share allows it (PLAN-1.0 H2): never the notebook itself, and in one shared for reading
    /// nothing. Such a change is dropped here, before it shows or waits, so the outbox never holds what the server would refuse.
    public func write(_ change: SyncChange) throws {
        guard try mayWrite(change) else { return }
        try database.transaction {
            try upsert(change, fromServer: false)
            try database.run("insert into outbox (kind, id, parent_id, payload, deleted) values (?, ?, ?, ?, ?)", values(of: change))
        }
    }

    /// Shows the change and puts it in the outbox; the caller has the transaction and has checked that the change is allowed.
    private func enqueue(_ change: SyncChange) throws {
        try upsert(change, fromServer: false)
        try database.run("insert into outbox (kind, id, parent_id, payload, deleted) values (?, ?, ?, ?, ?)", values(of: change))
    }

    public func write(_ changes: [SyncChange]) throws {
        for change in changes { try write(change) }
    }

    /// Deletes a notebook of hers for good (its thirty days in the trash are over): the notebook, all its pages (also those in the trash), their strokes and objects go to the
    /// server as deletions, and the search text of the pages goes. Deleting only the notebook would leave its pages, strokes and objects on the server for good (I4).
    /// A notebook that is not hers (shared) is left alone.
    public func purge(notebook id: UUID) throws {
        guard let book = try notebook(id: id), !book.isShared else { return }
        try database.transaction {
            let pages = try database.query("select id from entities where kind = 'page' and parent_id = ? and deleted = 0", [.text(id.uuidString)]) { $0.text(0).flatMap(UUID.init(uuidString:)) }.compactMap { $0 }
            for page in pages {
                for kind in [EntityKind.stroke, .object] {
                    let children = try database.query("select id from entities where kind = ? and parent_id = ? and deleted = 0", [.text(kind.rawValue), .text(page.uuidString)]) { $0.text(0).flatMap(UUID.init(uuidString:)) }.compactMap { $0 }
                    for child in children { try enqueue(SyncChange(kind: kind, id: child, parentID: page, payload: nil, deleted: true)) }
                }
                try enqueue(SyncChange(kind: .page, id: page, parentID: id, payload: nil, deleted: true))
            }
            try database.run("delete from page_text where notebook_id = ?", [.text(id.uuidString)])
            try enqueue(book.deletion())
        }
    }

    public func put(_ entity: some SyncEntity) throws { try write(entity.change()) }

    public func put(_ stroke: Stroke, on pageID: UUID) throws { try write(stroke.change(pageID: pageID)) }

    public func remove(_ stroke: Stroke, on pageID: UUID) throws { try write(stroke.deletion(pageID: pageID)) }

    // MARK: Reading

    public func subjects() throws -> [Subject] {
        try decoded(kind: .subject, parent: nil, filterParent: false).compactMap { try? Subject.decode($0) }.sorted { ($0.sort, $0.name) < ($1.sort, $1.name) }
    }

    public func notebooks(subjectID: UUID?, includeTrashed: Bool = false) throws -> [Notebook] {
        try decoded(kind: .notebook, parent: subjectID, filterParent: true)
            .compactMap { try? Notebook.decode($0) }
            .filter { includeTrashed || $0.trashedAt == nil }
            .sorted { $0.createdAt < $1.createdAt }
    }

    /// Every notebook of every subject, for the system search.
    public func allNotebooks() throws -> [Notebook] {
        try decoded(kind: .notebook, parent: nil, filterParent: false).compactMap { try? Notebook.decode($0) }.filter { $0.trashedAt == nil }
    }

    /// Her own notebooks in the trash; a shared one that its owner put in the trash is not hers to restore or delete, it is just not shown.
    public func trashedNotebooks() throws -> [Notebook] {
        try decoded(kind: .notebook, parent: nil, filterParent: false).compactMap { try? Notebook.decode($0) }.filter { $0.trashedAt != nil && !$0.isShared }
    }

    /// Every page in the trash, of any notebook (PLAN-1.0 A2).
    /// Pages of a notebook somebody shared with her are left out: she cannot restore or delete them, and the owner's trash is not hers (I5).
    public func trashedPages() throws -> [Page] {
        let shared = Set(try decoded(kind: .notebook, parent: nil, filterParent: false).compactMap { try? Notebook.decode($0) }.filter(\.isShared).map(\.id))
        return try decoded(kind: .page, parent: nil, filterParent: false).compactMap { try? Page.decode($0) }.filter { $0.trashedAt != nil && !shared.contains($0.notebookID) }
    }

    public func pages(notebookID: UUID, includeTrashed: Bool = false) throws -> [Page] {
        try decoded(kind: .page, parent: notebookID, filterParent: true)
            .compactMap { try? Page.decode($0) }
            .filter { includeTrashed || $0.trashedAt == nil }
            .sorted { ($0.sort, $0.id.uuidString) < ($1.sort, $1.id.uuidString) }
    }

    public func grades(subjectID: UUID? = nil) throws -> [Grade] {
        try decoded(kind: .grade, parent: subjectID, filterParent: subjectID != nil).compactMap { try? Grade.decode($0) }.sorted { $0.date > $1.date }
    }

    public func cards(subjectID: UUID? = nil) throws -> [Flashcard] {
        try decoded(kind: .card, parent: subjectID, filterParent: subjectID != nil).compactMap { try? Flashcard.decode($0) }
    }

    /// What she put on a page besides handwriting, back to front.
    public func objects(pageID: UUID) throws -> [PageObject] {
        try decoded(kind: .object, parent: pageID, filterParent: true).compactMap { try? PageObject.decode($0) }.sorted { ($0.z, $0.id.uuidString) < ($1.z, $1.id.uuidString) }
    }

    public func strokes(pageID: UUID) throws -> [Stroke] {
        // Direct path: the payload text goes straight into a Stroke, not through a JSONValue tree (a page has many strokes of many points).
        try database.query("select id, payload from entities where kind = ? and parent_id = ? and deleted = 0", [.text(EntityKind.stroke.rawValue), .text(pageID.uuidString)]) { row -> Stroke? in
            guard let id = row.text(0).flatMap(UUID.init(uuidString:)), let text = row.text(1) else { return nil }
            return try? Stroke.decodePayload(Data(text.utf8), id: id)
        }.compactMap { $0 }
    }

    // MARK: Single entities

    public func subject(id: UUID) throws -> Subject? {
        try record(kind: .subject, id: id).flatMap { try? Subject.decode($0) }
    }

    public func notebook(id: UUID) throws -> Notebook? {
        try record(kind: .notebook, id: id).flatMap { try? Notebook.decode($0) }
    }

    public func page(id: UUID) throws -> Page? {
        try record(kind: .page, id: id).flatMap { try? Page.decode($0) }
    }

    // MARK: Assets (scans and PDFs)

    /// Remember a file the app made itself, so it is sent to the server.
    public func registerAsset(_ id: UUID) throws {
        try database.run("insert or ignore into assets (id, uploaded) values (?, 0)", [.text(id.uuidString)])
    }

    public func pendingAssetUploads() throws -> [UUID] {
        try database.query("select id from assets where uploaded = 0") { $0.text(0).flatMap(UUID.init(uuidString:)) }.compactMap { $0 }
    }

    /// Forgets a file the app made and then dropped (the unfinished front of a card, the pictures of a deleted card): it is not sent any more.
    public func forgetAsset(_ id: UUID) throws {
        try database.run("delete from assets where id = ?", [.text(id.uuidString)])
    }

    public func markAssetUploaded(_ id: UUID) throws {
        try database.run("insert into assets (id, uploaded) values (?, 1) on conflict (id) do update set uploaded = 1", [.text(id.uuidString)])
    }

    /// Every file the pages refer to, including those another device made: the app fetches the ones it does not have yet.
    public func referencedAssetIDs() throws -> [UUID] {
        let pageAssets: [UUID] = try decoded(kind: .page, parent: nil, filterParent: false).compactMap { try? Page.decode($0) }.flatMap(\.assetIDs)
        // Pictures on the covers of folders and notebooks.
        let folderCovers: [UUID] = try decoded(kind: .subject, parent: nil, filterParent: false).compactMap { try? Subject.decode($0) }.compactMap { $0.cover?.assetID }
        let notebookCovers: [UUID] = try decoded(kind: .notebook, parent: nil, filterParent: false).compactMap { try? Notebook.decode($0) }.compactMap { $0.cover?.assetID }
        let objectAssets: [UUID] = try decoded(kind: .object, parent: nil, filterParent: false).compactMap { try? PageObject.decode($0) }.compactMap(\.assetID)
        // Cards made of her handwriting (PLAN-1.0 D1): the pictures of their sides.
        let cardAssets: [UUID] = try decoded(kind: .card, parent: nil, filterParent: false).compactMap { try? Flashcard.decode($0) }.flatMap(\.assetIDs)
        return pageAssets + folderCovers + notebookCovers + objectAssets + cardAssets
    }

    // MARK: Search

    /// Replaces what the index knows about a page; call it after the text recognition of that page ran.
    public func index(pageID: UUID, notebookID: UUID, text: String) throws {
        try database.transaction {
            try database.run("delete from page_text where page_id = ?", [.text(pageID.uuidString)])
            if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                try database.run("insert into page_text (page_id, notebook_id, body) values (?, ?, ?)", [.text(pageID.uuidString), .text(notebookID.uuidString), .text(text)])
            }
        }
    }

    /// What text recognition found on a page, nil if it has not run yet.
    /// Puts the recognised text into the page itself (PLAN-1.0 G1), so it goes to the server with the page and the web can search it. Nothing is written when it is as it was.
    /// True when the page changed (and so goes to the server), false when the text was as it was.
    @discardableResult
    public func syncRecognizedText(pageID: UUID, text: String) throws -> Bool {
        guard let page = try page(id: pageID), let changed = page.settingRecognizedText(text) else { return false }
        try put(changed)
        return true
    }

    public func indexedText(pageID: UUID) throws -> String? {
        try database.query("select body from page_text where page_id = ?", [.text(pageID.uuidString)]) { $0.text(0) }.first.flatMap { $0 }
    }

    /// The recognised text of a notebook's pages in their order, for the material of a quiz or a test.
    public func indexedTexts(notebookID: UUID) throws -> [(pageID: UUID, text: String)] {
        let order = try pages(notebookID: notebookID).map(\.id)
        let found = try database.query("select page_id, body from page_text where notebook_id = ?", [.text(notebookID.uuidString)]) { row in
            row.text(0).flatMap(UUID.init(uuidString:)).flatMap { id in row.text(1).map { (id, $0) } }
        }.compactMap { $0 }
        let byID = Dictionary(found, uniquingKeysWith: { first, _ in first })
        return order.compactMap { id in byID[id].map { (id, $0) } }
    }

    public func search(_ query: String, limit: Int = 30) throws -> [SearchHit] {
        let terms = query.split(whereSeparator: { !$0.isLetter && !$0.isNumber }).map { "\"\($0)\"*" }
        guard !terms.isEmpty else { return [] }
        return try database.query(
            "select page_id, notebook_id, snippet(page_text, 2, '«', '»', ' … ', 12) from page_text where page_text match ? order by bm25(page_text) limit ?",
            [.text(terms.joined(separator: " ")), .int(Int64(limit))]
        ) { row in
            guard let page = row.text(0).flatMap(UUID.init(uuidString:)), let notebook = row.text(1).flatMap(UUID.init(uuidString:)) else { return nil }
            return SearchHit(pageID: page, notebookID: notebook, snippet: row.text(2) ?? "")
        }.compactMap { $0 }
    }

    // MARK: SyncStore

    /// An outbox row that cannot be read (a kind this version does not know, a damaged payload) is dropped and counted (`takeDroppedCount`), not fatal: it would
    /// otherwise stop every sync for ever (I8).
    public func pendingChanges(limit: Int) async throws -> [PendingChange] {
        while true {
            let rows = try database.query("select seq, kind, id, parent_id, payload, deleted from outbox order by seq limit ?", [.int(Int64(limit))]) { row -> (Int64, PendingChange?) in
                guard let kind = row.text(1).flatMap(EntityKind.init(rawValue:)), let id = row.text(2).flatMap(UUID.init(uuidString:)) else { return (row.int(0), nil) }
                let decoded: JSONValue?
                do { decoded = try payload(row.text(4)) } catch { return (row.int(0), nil) }
                return (row.int(0), PendingChange(outboxID: row.int(0), change: SyncChange(kind: kind, id: id, parentID: row.text(3).flatMap(UUID.init(uuidString:)), payload: decoded, deleted: row.int(5) != 0)))
            }
            let bad = rows.filter { $0.1 == nil }.map(\.0)
            if !bad.isEmpty {
                try database.transaction { for seq in bad { try database.run("delete from outbox where seq = ?", [.int(seq)]) } }
                droppedUnreadable += bad.count
            }
            let good = rows.compactMap(\.1)
            // A whole page of unreadable rows says nothing about the rows behind it: look again.
            if !good.isEmpty || rows.count < limit { return good }
        }
    }

    public func takeDroppedCount() async throws -> Int {
        defer { droppedUnreadable = 0 }
        return droppedUnreadable
    }

    public func markPushed(_ outboxIDs: [Int64]) async throws {
        try database.transaction {
            for id in outboxIDs { try database.run("delete from outbox where seq = ?", [.int(id)]) }
        }
    }

    public func cursor() async throws -> Int64 {
        try database.query("select value from meta where key = 'cursor'") { Int64($0.text(0) ?? "0") ?? 0 }.first ?? 0
    }

    public func pendingCount() async throws -> Int {
        Int(try database.query("select count(*) from outbox") { $0.int(0) }.first ?? 0)
    }

    public func apply(_ records: [SyncRecord], cursor: Int64) async throws {
        try database.transaction {
            for record in records {
                // A share taken back: everything of that notebook leaves the device (PLAN-1.0 H1). Only a notebook that came as shared; her own is never removed so.
                if SharedNotebooks.isRevocation(record) {
                    if try notebook(id: record.id)?.isShared ?? true { try removeShared(record.id) }
                    continue
                }
                try upsert(SyncChange(kind: record.kind, id: record.id, parentID: record.parentID, payload: record.payload, deleted: record.deleted), fromServer: true)
            }
            try database.run("insert into meta (key, value) values ('cursor', ?) on conflict (key) do update set value = excluded.value", [.text(String(cursor))])
        }
    }

    /// "Neu vom Server laden": everything on the device goes, also what still waits to be sent, and the next sync fetches the state of the server from the start.
    /// Only on her explicit yes (the app asks first and says how many changes are lost); the files stay.
    public func reloadFromServer() throws {
        try database.transaction {
            try database.execute("delete from entities; delete from outbox; delete from page_text; delete from meta where key = 'cursor';")
        }
    }

    // MARK: Internals

    /// The notebook a change belongs to, as the device knows it: the notebook itself, the notebook of a page, the notebook of the page under a stroke or object.
    private func root(of kind: EntityKind, id: UUID?, parent: UUID?) throws -> Notebook? {
        switch kind {
        case .notebook: return try id.flatMap { try notebook(id: $0) }
        case .page: return try parent.flatMap { try notebook(id: $0) }
        case .stroke, .object:
            guard let parent else { return nil }
            let notebookID = try database.query("select parent_id from entities where kind = 'page' and id = ?", [.text(parent.uuidString)]) { $0.text(0).flatMap(UUID.init(uuidString:)) }.first.flatMap { $0 }
            return try notebookID.flatMap { try notebook(id: $0) }
        case .subject, .grade, .card: return nil
        }
    }

    /// Both where the row is now and where the change puts it have to allow it (a page is not taken out of a shared notebook, nor put into one shared for reading).
    private func mayWrite(_ change: SyncChange) throws -> Bool {
        guard SharedNotebooks.mayWrite(change, root: try root(of: change.kind, id: change.id, parent: change.parentID)) else { return false }
        let current = try database.query("select parent_id from entities where kind = ? and id = ?", [.text(change.kind.rawValue), .text(change.id.uuidString)]) { $0.text(0).flatMap(UUID.init(uuidString:)) }.first.flatMap { $0 }
        guard let current, current != change.parentID else { return true }
        return SharedNotebooks.mayWrite(change, root: try root(of: change.kind, id: change.id, parent: current))
    }

    /// Removes a shared notebook with its pages, what lies on them, their search text and any change of hers to them that still waits.
    private func removeShared(_ notebookID: UUID) throws {
        let id = SQLiteValue.text(notebookID.uuidString)
        let pages = "select id from entities where kind = 'page' and parent_id = ?"
        try database.run("delete from outbox where kind in ('stroke', 'object') and parent_id in (\(pages))", [id])
        try database.run("delete from outbox where kind = 'page' and parent_id = ?", [id])
        try database.run("delete from outbox where kind = 'notebook' and id = ?", [id])
        try database.run("delete from page_text where notebook_id = ?", [id])
        try database.run("delete from entities where kind in ('stroke', 'object') and parent_id in (\(pages))", [id])
        try database.run("delete from entities where kind = 'page' and parent_id = ?", [id])
        try database.run("delete from entities where kind = 'notebook' and id = ?", [id])
    }

    /// Strokes are only added or deleted. Anything else the server sends gives way to a change of hers that is still waiting to go out,
    /// which will win on the server anyway; this keeps the screen from jumping back and forth.
    private func upsert(_ change: SyncChange, fromServer: Bool) throws {
        let isStroke = change.kind == .stroke
        if isStroke {
            if change.deleted {
                try database.run("update entities set deleted = 1 where kind = 'stroke' and id = ?", [.text(change.id.uuidString)])
                try database.run("insert or ignore into entities (kind, id, parent_id, payload, deleted) values ('stroke', ?, ?, null, 1)", [.text(change.id.uuidString), change.parentID.map { .text($0.uuidString) } ?? .null])
            } else {
                try database.run("insert or ignore into entities (kind, id, parent_id, payload, deleted) values (?, ?, ?, ?, 0)", values(of: change).dropLast().map { $0 })
            }
            return
        }

        if fromServer {
            let waiting = try database.query("select 1 from outbox where kind = ? and id = ? limit 1", [.text(change.kind.rawValue), .text(change.id.uuidString)]) { _ in true }
            if !waiting.isEmpty { return }
        }
        try database.run(
            "insert into entities (kind, id, parent_id, payload, deleted) values (?, ?, ?, ?, ?) on conflict (kind, id) do update set parent_id = excluded.parent_id, payload = excluded.payload, deleted = excluded.deleted",
            values(of: change)
        )
    }

    private func values(of change: SyncChange) throws -> [SQLiteValue] {
        [
            .text(change.kind.rawValue),
            .text(change.id.uuidString),
            change.parentID.map { .text($0.uuidString) } ?? .null,
            try change.payload.map { .text(String(decoding: try encoder.encode($0), as: UTF8.self)) } ?? .null,
            .int(change.deleted ? 1 : 0),
        ]
    }

    private func payload(_ text: String?) throws -> JSONValue? {
        try text.map { try JSONDecoder().decode(JSONValue.self, from: Data($0.utf8)) }
    }

    private func record(kind: EntityKind, id: UUID) throws -> SyncRecord? {
        try database.query("select parent_id, payload from entities where kind = ? and id = ? and deleted = 0", [.text(kind.rawValue), .text(id.uuidString)]) { row in
            SyncRecord(kind: kind, id: id, parentID: row.text(0).flatMap(UUID.init(uuidString:)), payload: try payload(row.text(1)), seq: 0)
        }.first
    }

    private func decoded(kind: EntityKind, parent: UUID?, filterParent: Bool) throws -> [SyncRecord] {
        let sql = "select id, parent_id, payload from entities where kind = ? and deleted = 0" + (filterParent ? (parent == nil ? " and parent_id is null" : " and parent_id = ?") : "")
        var parameters: [SQLiteValue] = [.text(kind.rawValue)]
        if filterParent, let parent { parameters.append(.text(parent.uuidString)) }
        return try database.query(sql, parameters) { row in
            guard let id = row.text(0).flatMap(UUID.init(uuidString:)) else { return nil }
            return SyncRecord(kind: kind, id: id, parentID: row.text(1).flatMap(UUID.init(uuidString:)), payload: try payload(row.text(2)), seq: 0)
        }.compactMap { $0 }
    }
}
#endif
