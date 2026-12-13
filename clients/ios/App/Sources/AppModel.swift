import Foundation
import JuNotesCore
import Observation

enum SidebarItem: Hashable {
    case today
    case cards
    case folder(UUID)
    case grades
    case trash
    /// The top level of the library: the folders and the notebooks that lie in no folder.
    case root
    /// A notebook in the tree of the sidebar: choosing it opens the notebook (PLAN-1.0 C6).
    case notebook(UUID)
}

/// What the whole app shares: the local database, the library the sidebar and lists show, and the sync with the server.
@MainActor
@Observable
final class AppModel {
    let store: SQLiteStore
    var snapshot: SyncSnapshot
    /// Every folder, at any depth. A folder that is a subject ("Fach") also shows up in `subjects`.
    var folders: [Subject] = []
    /// How many notebooks lie directly in each folder, for the subtitle of its card.
    var notebookCounts: [UUID: Int] = [:]
    /// The notebooks in each folder, for the tree of the sidebar.
    var sidebarNotebooks: [UUID: [Notebook]] = [:]
    var notebooks: [Notebook] = []
    var trashed: [Notebook] = []
    /// Pages in the trash, by notebook (PLAN-1.0 A2).
    var trashedPages: [TrashedPageGroup] = []
    var grades: [Grade] = []
    var cards: [Flashcard] = []
    /// Counts up when a page was changed by the app (an accepted suggestion, say), so open notebooks reload their pages.
    var pageRevision = 0
    var events: [CalendarEvent] = []
    var news: [SchoolNews] = []
    /// Set when "Neue Seite für jetzt" made a page: the notebook list opens that notebook.
    var pendingNotebookID: UUID?
    var pendingPageID: UUID?
    var scannerOrigin: ScanOrigin?
    var learnRequest: LearnRequest?
    /// A message for her, shown once: a failed export, a refused sign-in.
    var notice: String?
    /// Where an export (PDF or ZIP) is, while one runs; shown in the status line. `exportActive` lets only one run at a time.
    var exportProgress: String?
    var exportActive = false
    var shareItem: ShareItem?
    var pendingScan: PendingScan?
    /// Counts up when files arrived from the server, so pages that waited for their scan look again.
    var assetRevision = 0
    var sidebar: SidebarItem?
    /// True while a notebook is open: the sidebar steps aside so the page gets the whole width.
    var writing = false
    /// The notebook that is open. When one notebook replaces another, SwiftUI may show the new one before the old one is gone; only the one that is open here may
    /// end `writing` when it goes.
    var openNotebookID: UUID?
    /// Changes the server did not take (a change to a notebook somebody else shared, which the share does not allow; PLAN-1.0 H1). They are not sent again; the status line
    /// says how many and offers "Neu vom Server laden". Kept over a restart.
    var refusedChanges = UserDefaults.standard.integer(forKey: "refusedChanges") {
        didSet { UserDefaults.standard.set(refusedChanges, forKey: "refusedChanges") }
    }
    /// Locked notebooks she opened since the app was last in the background.
    var unlocked: Set<UUID> = []
    /// Notebooks with data about children that she allowed to go to the AI since the app was last in the background.
    var aiAllowed: Set<UUID> = []
    /// Objects on pages (photos, text boxes, stickers) can be moved, turned and resized while this is on.
    var editingObjects = false
    /// The selection tool (lasso) is on: pages are selected from instead of written on (PLAN-1.0 B4).
    var lassoActive = false
    /// The notebooks open as tabs (PLAN-1.0 B6), their titles, and a counter that asks the library to close the notebook that is open.
    var tabs = AppModel.loadTabs()
    /// A tap on a link asks the open notebook to go to a page (PLAN-1.0 C4).
    var linkRequest: LinkRequest?
    /// The front of a flashcard she is making from her handwriting, waiting for the back (PLAN-1.0 D1): the file of its picture.
    var cardFrontImageID: UUID?
    /// The strips that hide an answer and are open at the moment (PLAN-1.0 D2); not saved, so a notebook always opens with every strip shut.
    var revealedCovers: Set<UUID> = []
    var tabTitles: [UUID: String] = [:]
    var leaveRevision = 0
    /// The zoom window at the foot of the notebook is open (PLAN-1.0 B5), for which page, and which part of it the frame shows.
    var zoomOn = false
    var zoomPageID: UUID?
    var zoomFrame: ZoomWindow?
    /// The drawing of each page that is on the screen, so the lasso and the zoom window can reach it.
    @ObservationIgnored var canvasHandles: [UUID: CanvasHandle] = [:]
    var selectedObject: PageObject?
    /// Counts up when an object changed, so the pages read their objects again.
    var objectRevision = 0
    var settings: ServerSettings
    /// The pens in the bar under the title of a notebook (PLAN-1.0 B1).
    var favoritePens = AppModel.loadPens()
    /// The switch for all AI functions (PLAN-1.0 D3): off hides every button that would ask the AI. The server holds the truth; this is its last answer.
    /// Kept per person (review D5), so a cache of one account never stands for another.
    var aiEnabled = UserDefaults.standard.object(forKey: AppModel.aiEnabledKey()) as? Bool ?? true
    /// The templates of her own, a PDF or a picture as paper (PLAN-1.0 C3).
    var paperTemplates = AppModel.loadTemplates()

    private let schoolCache: URL
    let plans: StudyPlanBook
    private var syncTask: Task<Void, Never>?
    private var syncing = false

    init() {
        let base = Demo.isOn ? FileManager.default.temporaryDirectory.appendingPathComponent("JuNotesDemo-\(UUID().uuidString)", isDirectory: true) : FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        let directory = base.appendingPathComponent("JuNotes", isDirectory: true)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        var failed = false
        if let store = try? SQLiteStore(path: Demo.isOn ? ":memory:" : directory.appendingPathComponent("junotes.sqlite").path) {
            self.store = store
        } else {
            // Without a database the app still opens, and the status line says plainly that nothing is being saved.
            self.store = try! SQLiteStore(path: ":memory:")
            failed = true
        }
        let settings = ServerSettings.load()
        self.settings = settings
        snapshot = SyncSnapshot(isConfigured: settings.isComplete, localWriteFailed: failed)
        schoolCache = directory.appendingPathComponent("school.json")
        plans = StudyPlanBook(directory: directory)
        sidebar = .today
        loadSchoolCache()
    }

    var subjects: [Subject] { folders.filter(\.isSubject) }
    /// The subjects that count now: not of a finished school year, and of the current one when there is a folder for it.
    var activeSubjects: [Subject] { tree.activeSubjects(now: Date()) }
    var activeCards: [Flashcard] {
        let ids = Set(activeSubjects.map(\.id))
        return cards.filter { ids.contains($0.subjectID) }
    }
    var tree: FolderTree { FolderTree(folders) }

    var selectedFolder: Subject? {
        if case .folder(let id) = sidebar { folders.first { $0.id == id } } else { nil }
    }

    /// The folders directly inside the one that is open (the top level on the library's first page).
    var subfolders: [Subject] { tree.children(of: selectedFolder?.id) }

    /// The subject a notebook belongs to: its own folder if that is a subject, or the nearest one above.
    func subject(of notebook: Notebook) -> Subject? { tree.nearestSubject(from: notebook.subjectID) }

    // MARK: Library

    func reload() async {
        folders = (try? await store.subjects()) ?? []
        grades = (try? await store.grades()) ?? []
        cards = (try? await store.cards()) ?? []
        let everyNotebook = (try? await store.allNotebooks()) ?? []
        SpotlightIndex.update(tree: tree, notebooks: everyNotebook)
        await reloadNotebooks()
        trashed = ((try? await store.trashedNotebooks()) ?? []).sorted { ($0.trashedAt ?? .distantPast) > ($1.trashedAt ?? .distantPast) }
        await reloadTrashedPages()
    }

    func reloadTrashedPages() async {
        let pages = (try? await store.trashedPages()) ?? []
        var books: [UUID: Notebook] = [:]
        var orders: [UUID: [Page]] = [:]
        for id in Set(pages.map(\.notebookID)) {
            books[id] = try? await store.notebook(id: id)
            orders[id] = (try? await store.pages(notebookID: id, includeTrashed: true)) ?? []
        }
        trashedPages = Trash.pageGroups(trashed: pages, notebook: { books[$0] }, pagesOf: { orders[$0] ?? [] })
    }

    func reloadNotebooks() async {
        let everyNotebook = ((try? await store.allNotebooks()) ?? []).sorted { $0.createdAt < $1.createdAt }
        // the counts and the notebooks of the tree in the sidebar follow every change of a notebook, not only a full reload (review C8)
        notebookCounts = Dictionary(grouping: everyNotebook.compactMap(\.subjectID), by: { $0 }).mapValues(\.count)
        var inFolders: [UUID: [Notebook]] = [:]
        for notebook in everyNotebook { if let folder = notebook.subjectID { inFolders[folder, default: []].append(notebook) } }
        sidebarNotebooks = inFolders.mapValues { $0.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending } }
        if let id = selectedFolder?.id {
            notebooks = (try? await store.notebooks(subjectID: id)) ?? []
        } else {
            // The top level also shows notebooks whose folder is gone, so none is ever lost from view.
            notebooks = everyNotebook.filter { notebook in notebook.subjectID.map { tree.folder($0) == nil } ?? true }
        }
    }

    func select(_ item: SidebarItem?) async {
        // a notebook in the tree opens at once, and the sidebar then shows the folder it lies in
        if case .notebook(let id) = item {
            await open(notebookID: id, pageID: nil)
            return
        }
        sidebar = item
        await reloadNotebooks()
    }

    @discardableResult
    func addFolder(name: String, color: String, symbol: String, isSubject: Bool, cover: Cover?, in parent: UUID?, schoolYear: Int? = nil, closed: Bool = false) async -> Subject {
        let next = (tree.children(of: parent).map(\.sort).max() ?? -1) + 1
        let folder = Subject(name: name, color: color, symbol: symbol, sort: next, folderID: parent, isSubject: isSubject && schoolYear == nil, cover: cover, schoolYear: schoolYear, closed: closed && schoolYear != nil)
        await write { try await self.store.put(folder) }
        await reload()
        return folder
    }

    func update(_ folder: Subject) async {
        await write { try await self.store.put(folder) }
        await reload()
    }

    func update(_ notebook: Notebook) async {
        await write { try await self.store.put(notebook) }
        await reload()
    }

    func move(_ folder: Subject, to parent: UUID?) async {
        guard folder.folderID != parent, tree.canMove(folder.id, into: parent) else { return }
        var moved = folder
        moved.folderID = parent
        moved.sort = (tree.children(of: parent).map(\.sort).max() ?? -1) + 1
        await update(moved)
    }

    func move(_ notebook: Notebook, to parent: UUID?) async {
        guard notebook.subjectID != parent else { return }
        var moved = notebook
        moved.subjectID = parent
        await update(moved)
    }

    /// Only an empty folder can be deleted; marks and cards of a subject go with it. A message says what is in the way.
    func deleteFolder(_ folder: Subject) async {
        let inside = (try? await store.notebooks(subjectID: folder.id, includeTrashed: true)) ?? []
        guard tree.children(of: folder.id).isEmpty, inside.isEmpty else {
            notice = "„\(folder.name)“ ist nicht leer. Verschiebe oder lösche zuerst, was darin liegt."
            return
        }
        for grade in grades where grade.subjectID == folder.id { await write { try await self.store.write(grade.deletion()) } }
        for card in cards where card.subjectID == folder.id {
            await write { try await self.store.write(card.deletion()) }
            for id in card.assetIDs { await forgetPicture(id) }
        }
        await write { try await self.store.write(folder.deletion()) }
        if selectedFolder?.id == folder.id { sidebar = folder.folderID.map { .folder($0) } ?? .root }
        await reload()
    }

    /// Something dragged onto a folder (or the top level): `n:<id>` is a notebook, `f:<id>` a folder.
    func drop(_ items: [String], onto parent: UUID?) async -> Bool {
        var moved = false
        for item in items {
            guard item.count > 2, let id = UUID(uuidString: String(item.dropFirst(2))) else { continue }
            if item.hasPrefix("n:"), let notebook = try? await store.notebook(id: id) {
                await move(notebook, to: parent)
                moved = true
            } else if item.hasPrefix("f:"), let folder = tree.folder(id) {
                await move(folder, to: parent)
                moved = true
            }
        }
        return moved
    }

    @discardableResult
    func addNotebook(title: String, type: NotebookKind, template: PageTemplate, cover: Cover? = nil, pageSize: PageSizeKind? = nil, landscape: Bool = false) async -> Notebook {
        let notebook = Notebook(subjectID: selectedFolder?.id, title: title, type: type, template: template, cover: cover, pageSize: pageSize, landscape: landscape)
        await write { try await self.store.put(notebook) }
        await reloadNotebooks()
        return notebook
    }

    func moveToTrash(_ notebook: Notebook) async {
        await write { try await self.store.put(notebook.movedToTrash(at: Date())) }
        await reload()
    }

    func restore(_ notebook: Notebook) async {
        await write { try await self.store.put(notebook.restored()) }
        await reload()
    }

    /// Puts a page back where it was in its notebook (its place in the order never changed).
    func restore(_ page: Page) async {
        await write { try await self.store.put(page.restored()) }
        pageRevision += 1
        await reload()
    }

    /// Anything past its thirty days goes for good, notebooks and pages; called when the app opens.
    func purgeTrash() async {
        let now = Date()
        for notebook in (try? await store.trashedNotebooks()) ?? [] where Trash.isPurgeable(trashedAt: notebook.trashedAt, now: now) {
            await write { try await self.store.purge(notebook: notebook.id) }
        }
        for page in (try? await store.trashedPages()) ?? [] where Trash.isPurgeable(trashedAt: page.trashedAt, now: now) {
            await write { try await self.store.write(page.deletion()) }
        }
    }

    /// Runs a local write; if the database refuses, the status line says so instead of the app pretending all is well.
    func write(_ operation: () async throws -> Void) async {
        do {
            try await operation()
            scheduleSync()
        } catch {
            storeFailed()
        }
    }

    func storeFailed() { snapshot.localWriteFailed = true }

    // MARK: Sync

    /// A few seconds after the last change, so writing a line of text is one sync and not forty.
    func scheduleSync(after delay: Duration = .seconds(3)) {
        syncTask?.cancel()
        syncTask = Task { [weak self] in
            try? await Task.sleep(for: delay)
            guard !Task.isCancelled else { return }
            await self?.syncNow()
        }
    }

    /// Runs one sync. True only when it ran to the end and the server answered (a sync that was already running, or no server, is false).
    @discardableResult
    func syncNow() async -> Bool {
        guard !syncing else { return false }
        syncing = true
        defer { syncing = false }

        snapshot.isConfigured = settings.isComplete
        let pending = (try? await store.pendingCount()) ?? 0
        guard settings.isComplete, let url = settings.url else {
            snapshot.pendingChanges = pending
            return false
        }

        let transport = URLSessionTransport(baseURL: url, token: settings.token.trimmingCharacters(in: .whitespacesAndNewlines))
        let engine = SyncEngine(transport: transport, store: store)
        let result = await engine.sync()
        let refused = await engine.refused
        if refused > 0 { refusedChanges += refused }
        snapshot.record(result, pending: (try? await store.pendingCount()) ?? pending)
        let ran: Bool
        if case .synced = result { ran = true } else { ran = false }
        if ran {
            if let info = try? await transport.info() { snapshot.lastBackupAt = info.lastBackupAt }
            await refreshSchool(using: transport)
            await refreshAISwitch(using: transport)
            await syncAssets(using: transport)
            await reload()
        }
        await refreshReminders()
        return ran
    }

    /// "Neu vom Server laden" (PLAN-1.0 H1): only after her yes. Everything on the iPad goes, also what has not been sent, and the state of the server comes back.
    func reloadFromServer() async {
        // A sync that is running would write into the database that is being emptied (I2): wait until it ends, and keep any other from starting while the database is wiped.
        syncTask?.cancel()
        while syncing { try? await Task.sleep(for: .milliseconds(100)) }
        syncing = true
        do {
            try await store.reloadFromServer()
        } catch {
            syncing = false
            storeFailed()
            return
        }
        syncing = false
        refusedChanges = 0
        await reload()
        await syncNow()
    }

    func apply(_ new: ServerSettings) async {
        if !new.save() { notice = "Der Schlüssel dieses iPads konnte nicht im Schlüsselbund gespeichert werden. Bis zum Neustart geht es noch; danach melde dich bitte neu an." }
        settings = new
        await syncNow()
    }

    // MARK: School

    private struct SchoolCache: Codable {
        var events: [CalendarEvent]
        var news: [SchoolNews]
    }

    private func loadSchoolCache() {
        guard let data = try? Data(contentsOf: schoolCache), let cache = try? JSONDecoder().decode(SchoolCache.self, from: data) else { return }
        events = cache.events
        news = cache.news
    }

    /// The timetable and news from the server; the last good copy stays on the device, so "Heute" works offline.
    private func refreshSchool(using transport: URLSessionTransport) async {
        let now = Date()
        guard let fetched = try? await transport.calendar(from: now.addingTimeInterval(-86400), to: now.addingTimeInterval(60 * 86400)) else { return }
        events = fetched
        if let items = try? await transport.news(limit: 20) { news = items }
        if let data = try? JSONEncoder().encode(SchoolCache(events: events, news: news)) { try? data.write(to: schoolCache, options: .atomic) }
    }

    func cockpit(now: Date = Date()) -> Cockpit {
        Cockpit(now: now, timetable: Timetable(events: events), subjects: activeSubjects)
    }

    /// "Neue Seite für jetzt": the notebook of the lesson that runs, with a fresh page headed by the day and the subject.
    func startPageForNow() async {
        let now = Date()
        guard let subject = cockpit(now: now).suggestedSubject else { return }

        let existing = ((try? await store.notebooks(subjectID: subject.id)) ?? []).filter { $0.type == .pages }
        let notebook: Notebook
        if let latest = existing.last {
            notebook = latest
        } else {
            notebook = Notebook(subjectID: subject.id, title: subject.name)
            await write { try await self.store.put(notebook) }
        }

        let pages = (try? await store.pages(notebookID: notebook.id)) ?? []
        let heading = PageHeading.make(date: now, subject: subject.name)
        var draft = Page.following(pages.last, in: notebook.id, sort: PageOrder.key(after: pages.last?.sort, before: nil), autoCreated: false)
        draft.heading = heading
        let page = draft
        await write { try await self.store.put(page) }

        sidebar = .folder(subject.id)
        await reloadNotebooks()
        pendingNotebookID = notebook.id
    }

    // MARK: Grades

    func grades(of subject: Subject) -> [Grade] { grades.filter { $0.subjectID == subject.id } }

    func addGrade(_ grade: Grade) async {
        await write { try await self.store.put(grade) }
        grades = (try? await store.grades()) ?? grades
    }

    func deleteGrade(_ grade: Grade) async {
        await write { try await self.store.write(grade.deletion()) }
        grades = (try? await store.grades()) ?? grades
    }

    /// Does what a shortcut asked for, once the app is up.
    func consumePendingAction() async {
        guard let action = PendingActions.next else { return }
        PendingActions.next = nil
        switch action {
        case .startPageForNow:
            if cockpit().suggestedSubject == nil { notice = "Zu dieser Zeit läuft keine Stunde, die zu einem deiner Fächer passt." } else { await startPageForNow() }
        case .scan:
            scannerOrigin = ScanOrigin()
        }
    }
}
