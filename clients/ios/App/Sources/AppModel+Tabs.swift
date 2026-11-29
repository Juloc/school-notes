import Foundation
import JuNotesCore

/// Notebooks open as tabs (PLAN-1.0 B6), and the app comes back to the page she wrote on last (simplicity rule 1). Both are kept on this iPad.
extension AppModel {
    private static let tabsKey = "openTabs"
    private static let pagesKey = "lastPages"

    static func loadTabs() -> OpenTabs { OpenTabs.decode(UserDefaults.standard.data(forKey: tabsKey)) }

    /// A notebook was opened: it has a tab now, and it is the one in use.
    func noteOpened(_ notebook: Notebook) {
        tabs.open(notebook.id)
        tabTitles[notebook.id] = notebook.title
        UserDefaults.standard.set(tabs.encoded(), forKey: Self.tabsKey)
    }

    func openTab(_ id: UUID) async { await open(notebookID: id, pageID: nil) }

    /// Closes a tab. The notebook that is open passes to the neighbouring tab; with none left, or when the neighbour is locked and stays locked, the notebook closes
    /// and the library shows (she is never left in a notebook whose tab is gone).
    func closeTab(_ id: UUID) async {
        let wasOpen = tabs.active == id && writing
        tabs.close(id)
        UserDefaults.standard.set(tabs.encoded(), forKey: Self.tabsKey)
        guard wasOpen else { return }
        if let next = tabs.active, await open(notebookID: next, pageID: nil) { return }
        leaveRevision += 1
    }

    /// At the start: tabs of notebooks that are gone drop out, the titles are read, and the app goes back to the notebook she was in (not a locked one: that asks first).
    func restoreTabs() async {
        let notebooks = (try? await store.allNotebooks()) ?? []
        tabs = tabs.restoring(existing: Set(notebooks.map(\.id)))
        tabTitles = Dictionary(uniqueKeysWithValues: notebooks.filter { tabs.ids.contains($0.id) }.map { ($0.id, $0.title) })
        UserDefaults.standard.set(tabs.encoded(), forKey: Self.tabsKey)
        if let active = tabs.active, let notebook = notebooks.first(where: { $0.id == active }), !notebook.locked, sidebar == .today {
            await open(notebookID: active, pageID: nil)
        }
    }

    func rememberPage(_ pageID: UUID, in notebookID: UUID) {
        var pages = UserDefaults.standard.dictionary(forKey: Self.pagesKey) as? [String: String] ?? [:]
        pages[notebookID.uuidString] = pageID.uuidString
        // only the last 100 notebooks are remembered
        if pages.count > 100, let drop = pages.keys.first(where: { $0 != notebookID.uuidString }) { pages[drop] = nil }
        UserDefaults.standard.set(pages, forKey: Self.pagesKey)
    }

    func lastPage(of notebookID: UUID) -> UUID? {
        (UserDefaults.standard.dictionary(forKey: Self.pagesKey) as? [String: String])?[notebookID.uuidString].flatMap(UUID.init(uuidString:))
    }
}
