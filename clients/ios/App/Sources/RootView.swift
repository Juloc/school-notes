import JuNotesCore
import CoreSpotlight
import SwiftUI

struct RootView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.scenePhase) private var scenePhase
    @State private var folderEditor: FolderEditorTarget?
    @State private var showSettings = false
    @State private var showSearch = false
    @State private var columns = NavigationSplitViewVisibility.doubleColumn
    @State private var whatsNew: WhatsNewItem?

    var body: some View {
        @Bindable var model = model
        NavigationSplitView(columnVisibility: $columns) {
            List(selection: Binding(get: { model.sidebar }, set: { item in Task { await model.select(item) } })) {
                Section {
                    Label("Heute", systemImage: "sun.max").tag(SidebarItem.today)
                }
                Section {
                    Label("Karteikarten", systemImage: "rectangle.on.rectangle.angled").tag(SidebarItem.cards)
                        .badge(StudyQueue.counts(model.activeCards, now: Date()).due)
                }
                Section("Bibliothek") {
                    Label("Alle Hefte", systemImage: "books.vertical").tag(SidebarItem.root)
                    OutlineGroup(model.tree.nodes(), children: \.children) { node in
                        Label { Text(node.folder.name) } icon: {
                            Image(systemName: node.folder.closed ? "archivebox" : node.folder.symbol).foregroundStyle(Color(hex: node.folder.color))
                        }
                        .opacity(node.folder.closed ? 0.55 : 1)
                        .tag(SidebarItem.folder(node.id))
                    }
                }
                Section {
                    Label("Noten", systemImage: "list.number").tag(SidebarItem.grades)
                    Label("Papierkorb", systemImage: "trash").tag(SidebarItem.trash)
                }
            }
            .navigationTitle("School Notes")
            .toolbar {
                ToolbarItem(placement: .primaryAction) {
                    Menu {
                        Button("Neues Fach", systemImage: "graduationcap") { folderEditor = FolderEditorTarget(folder: nil, parent: model.selectedFolder?.id, isSubject: true) }
                        Button("Neuer Ordner", systemImage: "folder.badge.plus") { folderEditor = FolderEditorTarget(folder: nil, parent: model.selectedFolder?.id, isSubject: false) }
                        Button("Neues Schuljahr", systemImage: "calendar.badge.plus") { folderEditor = FolderEditorTarget(folder: nil, parent: model.selectedFolder?.id, isSubject: false, isSchoolYear: true) }
                    } label: {
                        Label("Neu", systemImage: "plus")
                    }
                }
                ToolbarItem(placement: .secondaryAction) { Button("Suchen", systemImage: "magnifyingglass") { showSearch = true } }
                ToolbarItem(placement: .bottomBar) { Button("Einstellungen", systemImage: "gearshape") { showSettings = true } }
            }
        } detail: {
            VStack(spacing: 0) {
                if !model.tabs.ids.isEmpty { NotebookTabBar() }
                switch model.sidebar {
                case .today: NavigationStack { TodayView() }
                case .cards: NavigationStack { StudyHubView() }
                case .grades: NavigationStack { GradesView() }
                case .trash: NavigationStack { TrashView() }
                default: FolderView()
                }
            }
        }
        // The status line is always visible: what is saved, synced and backed up.
        .safeAreaInset(edge: .bottom, spacing: 0) { StatusLineView() }
        .task {
            if Demo.isOn { await model.seedDemo() }
            // the screenshot of the sign-in (settings of a device that is not signed in)
            if Demo.isOn && Demo.screen == "settings" { showSettings = true }
            let news = WhatsNewState.pending()
            if !news.isEmpty { whatsNew = WhatsNewItem(entries: news) } else { WhatsNewState.markSeen() }
            await model.purgeTrash()
            await model.reload()
            await model.consumePendingAction()
            if !Demo.isOn { await model.restoreTabs() }
            await model.syncNow()
        }
        .onChange(of: model.writing) { _, writing in
            withAnimation { columns = writing ? .detailOnly : .doubleColumn }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { Task { await model.consumePendingAction(); await model.syncNow() } }
            if phase == .background {
                model.unlocked.removeAll()
                model.aiAllowed.removeAll()
            }
        }
        .sheet(item: $folderEditor) { FolderEditorSheet(target: $0) }
        .sheet(isPresented: $showSettings) { SettingsView() }
        .sheet(item: $whatsNew, onDismiss: { WhatsNewState.markSeen() }) { WhatsNewSheet(entries: $0.entries) }
        .sheet(isPresented: $showSearch) { SearchView() }
        .sheet(item: $model.shareItem) { ShareSheet(url: $0.url) }
        .alert("Hinweis", isPresented: Binding(get: { model.notice != nil }, set: { if !$0 { model.notice = nil } })) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(model.notice ?? "")
        }
        .onContinueUserActivity(CSSearchableItemActionType) { activity in
            if let id = SpotlightIndex.notebookID(from: activity) { Task { await model.open(notebookID: id, pageID: nil) } }
        }
        .sheet(item: $model.learnRequest) { LearnSheet(request: $0) }
        .sheet(item: $model.pendingScan) { ScanDestinationSheet(scan: $0) }
        .fullScreenCover(item: $model.scannerOrigin) { origin in
            DocumentScanner(
                onFinish: { images in
                    model.scannerOrigin = nil
                    // The camera has to be gone before the next sheet can come up.
                    Task { try? await Task.sleep(for: .milliseconds(450)); model.pendingScan = PendingScan(images: images, origin: origin) }
                },
                onCancel: { model.scannerOrigin = nil }
            )
            .ignoresSafeArea()
        }
    }
}
