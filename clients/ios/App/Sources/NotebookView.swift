import JuNotesCore
import PhotosUI
import SwiftUI
import UIKit

/// A notebook. Pages run one below the other, and writing near the bottom of the last one adds the next.
struct NotebookView: View {
    let notebook: Notebook

    @Environment(AppModel.self) private var model
    @State private var pages: [Page] = []
    @State private var strokeCounts: [UUID: Int] = [:]
    /// The page she is on: where she wrote or tapped last, else the first page of the row the list stands on.
    @State private var currentPageID: UUID?
    /// The row the list is scrolled to, named by its first page (with two pages side by side the right one is never a row of its own).
    @State private var scrolledRowID: UUID?
    /// Whether two pages stand side by side now: the setting and enough width.
    @State private var showsDouble = false
    /// The page she just wrote on or tapped: it becomes the current one without the list moving under the Pencil.
    @State private var touchedPageID: UUID?
    @State private var showText = false
    @State private var showGrid = false
    @State private var showPhotos = false
    @State private var photoItem: PhotosPickerItem?
    @State private var showStickers = false
    @State private var showRecorder = false
    @State private var laser = false
    @State private var setup: Page?
    @State private var showLinkPicker = false
    /// Two pages side by side on a wide iPad, as in a book (PLAN-1.0 C7); kept for next time.
    @AppStorage("doublePages") private var doublePages = false

    var body: some View {
        Group {
            if notebook.type == .whiteboard { whiteboard } else { pageList }
        }
        .background(Color(.systemGroupedBackground))
        .safeAreaInset(edge: .top, spacing: 0) {
            VStack(spacing: 0) {
                if let owner = notebook.sharedBy { sharedBanner(owner) }
                if notebook.canWrite { FavoritePensBar() }
            }
        }
        .navigationTitle(notebook.title)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .principal) { positionLabel }
            ToolbarItem(placement: .primaryAction) {
                Menu {
                    Button("Als PDF teilen", systemImage: "square.and.arrow.up") { Task { if let url = await model.exportPDF(notebook) { model.shareItem = ShareItem(url: url) } } }
                    Button("Als ZIP, offenes Format", systemImage: "doc.zipper") { Task { if let url = await model.exportOpenFormat(only: notebook) { model.shareItem = ShareItem(url: url) } } }
                } label: {
                    Label("Teilen", systemImage: "square.and.arrow.up")
                }
            }
            if notebook.canWrite {
                ToolbarItem(placement: .primaryAction) { insertMenu }
                ToolbarItem(placement: .primaryAction) {
                    Button(model.editingObjects ? "Bearbeiten beenden" : "Objekte bearbeiten", systemImage: model.editingObjects ? "checkmark.circle.fill" : "hand.point.up.left") {
                        model.editingObjects.toggle()
                        if !model.editingObjects { model.selectedObject = nil }
                    }
                    .tint(model.editingObjects ? Brand.accent : nil)
                }
            }
            ToolbarItem(placement: .primaryAction) {
                Button(laser ? "Laserpointer aus" : "Laserpointer", systemImage: "dot.radiowaves.left.and.right") { laser.toggle() }.tint(laser ? .red : nil)
            }
            ToolbarItem(placement: .primaryAction) { Button("Seiten", systemImage: "square.grid.2x2") { showGrid = true } }
            ToolbarItem(placement: .primaryAction) { Button("Erkannter Text", systemImage: "text.viewfinder") { showText = true } }
            ToolbarItem(placement: .primaryAction) { LearnMenu(notebook: notebook, pageID: currentPageID) }
            // a scan is a file of hers, which the owner of a shared notebook could not read (PLAN-1.0 H2)
            if !notebook.isShared {
                ToolbarItem(placement: .primaryAction) {
                    Button("Scannen", systemImage: "doc.viewfinder") { model.scannerOrigin = ScanOrigin(notebook: notebook, afterPageID: currentPageID) }
                }
            }
            // new tools go to the end of the bar and nothing wanders (rule 4 of PLAN-1.0)
            ToolbarItem(placement: .primaryAction) {
                Button(doublePages ? "Einzelseite" : "Doppelseite", systemImage: doublePages ? "rectangle.portrait" : "book") { doublePages.toggle() }
                    .tint(doublePages ? Brand.accent : nil)
            }
            if notebook.canWrite {
                ToolbarItem(placement: .primaryAction) {
                    Button(model.zoomOn ? "Zoom-Fenster schließen" : "Zoom-Fenster", systemImage: "plus.magnifyingglass") { model.zoomOn.toggle() }
                        .tint(model.zoomOn ? Brand.accent : nil)
                }
                ToolbarItem(placement: .primaryAction) {
                    Button(model.lassoActive ? "Auswahl beenden" : "Auswahl", systemImage: "lasso") { model.lassoActive.toggle() }
                        .tint(model.lassoActive ? Brand.accent : nil)
                }
            }
        }
        .task { await load() }
        .sheet(isPresented: $showText) { PageTextSheet(notebook: notebook, pageID: currentPageID) }
        .sheet(isPresented: $showLinkPicker) {
            LinkTargetSheet(pages: pages) { target, label in
                guard let pageID = currentPageID else { return }
                Task {
                    var link = await model.addObject(.link, on: pageID, text: label)
                    link.targetPageID = target
                    await model.save(link)
                }
            }
        }
        .onChange(of: model.linkRequest) { _, request in
            guard let request else { return }
            model.linkRequest = nil
            open(request)
        }
        .sheet(item: $setup) { page in
            PageSetupSheet(page: page, notebook: notebook) { changed in
                if let index = pages.firstIndex(where: { $0.id == changed.id }) { pages[index] = changed }
            }
        }
        .sheet(isPresented: $showGrid) { PageGridSheet(notebook: notebook) { id in currentPageID = id } }
        .sheet(isPresented: $showStickers) {
            StickerSheet { kind, text, color in
                guard let pageID = currentPageID else { return }
                Task { await model.addObject(kind, on: pageID, text: text, color: color) }
            }
        }
        .sheet(isPresented: $showRecorder) { if let pageID = currentPageID { AudioRecorderSheet(pageID: pageID) } }
        .photosPicker(isPresented: $showPhotos, selection: $photoItem, matching: .images)
        .onChange(of: photoItem) { _, item in
            guard let item, let pageID = currentPageID else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self) { await model.addPhoto(data, on: pageID) }
                photoItem = nil
            }
        }
        .overlay { if laser { LaserOverlay() } }
        .safeAreaInset(edge: .bottom, spacing: 0) {
            VStack(spacing: 0) {
                if model.editingObjects { ObjectInspector() }
                if model.zoomOn, let pageID = currentPageID {
                    let size = PageGeometry.size(for: notebook, page: pages.first { $0.id == pageID })
                    ZoomStrip(pageID: pageID, pageSize: CGSize(width: size.width, height: size.height))
                }
            }
        }
        .onDisappear {
            model.editingObjects = false
            model.selectedObject = nil
            model.lassoActive = false
            model.zoomOn = false
            model.zoomFrame = nil
        }
        .onAppear {
            model.openNotebookID = notebook.id
            model.writing = true
            model.applyCurrentPen()
            model.noteOpened(notebook)
            model.revealedCovers.removeAll()
            // a front of a card waits for its back on one page only (review D5)
            Task { await model.cancelCardFront(announce: true) }
        }
        .onChange(of: currentPageID) { old, id in
            if let id { model.rememberPage(id, in: notebook.id) }
            if old != nil { Task { await model.cancelCardFront(announce: true) } }
        }
        .onChange(of: model.pageRevision) { Task { await reloadPages() } }
        .onDisappear {
            // a tab switch may have opened the next notebook already; then it is still writing
            if model.openNotebookID == notebook.id {
                model.openNotebookID = nil
                model.writing = false
            }
            Task { await trimAutoPages() }
        }
    }

    /// Says whose notebook this is and what she may do in it (PLAN-1.0 H1, H2).
    private func sharedBanner(_ owner: String) -> some View {
        Label(notebook.canWrite ? "Geteilt von \(owner). Du schreibst mit; was du schreibst, sieht \(owner) auch." : "Geteilt von \(owner). Du kannst es nur lesen.", systemImage: notebook.canWrite ? "person.2.fill" : "eye.fill")
            .font(.footnote)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 16)
            .padding(.vertical, 6)
            .background(.bar)
    }

    private var insertMenu: some View {
        Menu {
            // a photo and a recording are files of hers, which the owner of a shared notebook could not read (PLAN-1.0 H2)
            if !notebook.isShared { Button("Foto", systemImage: "photo") { showPhotos = true } }
            Button("Textfeld", systemImage: "textformat") {
                guard let pageID = currentPageID else { return }
                Task { await model.addObject(.text, on: pageID, text: "Text", color: "#1d1d1f") }
            }
            Button("Sticker und Washi-Tape", systemImage: "face.smiling") { showStickers = true }
            if !notebook.isShared { Button("Sprachaufnahme", systemImage: "mic") { showRecorder = true } }
            Button("Verweis auf eine Seite", systemImage: "arrow.turn.up.right") { showLinkPicker = true }
            Button("Abdeckstreifen", systemImage: "eye.slash") {
                guard let pageID = currentPageID else { return }
                Task { await model.addObject(.cover, on: pageID, color: "#6c5ce7") }
            }
            Button("Alle Streifen zudecken", systemImage: "eye.slash.circle") { model.revealedCovers.removeAll() }
            Divider()
            Button("Erkannte Schrift als Text", systemImage: "text.viewfinder") {
                guard let pageID = currentPageID else { return }
                Task { await model.addRecognisedText(on: pageID) }
            }
        } label: {
            Label("Einfügen", systemImage: "plus.square.on.square")
        }
        .disabled(currentPageID == nil)
    }

    private var pageList: some View {
        GeometryReader { geometry in
            // On a wide iPad a rail of small pages stands left of the sheet, the way pages of a book are leafed through.
            let showsRail = geometry.size.width > 760 && pages.count > 1
            let railWidth: CGFloat = showsRail ? 112 : 0
            let side = geometry.size.width - 48 - railWidth
            let double = doublePages && side > 900
            let width = double ? (min(side, 1700) - 16) / 2 : min(side, 820)
            HStack(spacing: 0) {
                if showsRail { pageRail }
                ScrollView {
                    LazyVStack(spacing: 24) {
                        // a row is one page, or two side by side (the pages 1 and 2, 3 and 4 ...)
                        ForEach(rows(double: double), id: \.first.id) { row in
                            HStack(alignment: .top, spacing: 16) {
                                ForEach(row.pages) { page in pageCell(page, width: width) }
                            }
                            .id(row.first.id)
                        }
                        if notebook.canWrite {
                            Button("Neue Seite", systemImage: "plus") { Task { await addPage(auto: false) } }
                                .buttonStyle(.bordered)
                                .padding(.bottom, 120)
                        }
                    }
                    .scrollTargetLayout()
                    .padding(.top, 24)
                    .frame(maxWidth: .infinity)
                }
                .scrollPosition(id: $scrolledRowID)
            }
            .onChange(of: double, initial: true) { _, value in
                showsDouble = value
                if let currentPageID { scrolledRowID = rowAnchor(currentPageID) }
            }
        }
        // Scrolling makes the row's first page the current one, unless she is on the other page of that row (review C5).
        .onChange(of: scrolledRowID) { _, row in
            guard let row, let currentPageID, rowAnchor(currentPageID) != row else { return }
            self.currentPageID = row
        }
        // A page chosen elsewhere (the rail, the grid, a link, a new page) is scrolled to by its row.
        .onChange(of: currentPageID) { _, id in
            guard let id else { return }
            if id == touchedPageID {
                touchedPageID = nil
                return
            }
            let row = rowAnchor(id)
            if scrolledRowID != row { scrolledRowID = row }
        }
    }

    /// Goes to a page: it becomes the current one and the list scrolls to its row.
    private func go(to id: UUID) {
        withAnimation {
            currentPageID = id
            scrolledRowID = rowAnchor(id)
        }
    }

    /// With two pages side by side the list scrolls to rows: the page to go to is found by the first page of its row.
    private func rowAnchor(_ id: UUID) -> UUID {
        guard showsDouble, let index = pages.firstIndex(where: { $0.id == id }) else { return id }
        return pages[index - index % 2].id
    }

    private struct PageRow {
        let pages: [Page]
        var first: Page { pages[0] }
    }

    private func rows(double: Bool) -> [PageRow] {
        guard double else { return pages.map { PageRow(pages: [$0]) } }
        return stride(from: 0, to: pages.count, by: 2).map { PageRow(pages: Array(pages[$0..<min($0 + 2, pages.count)])) }
    }

    private func pageCell(_ page: Page, width: CGFloat) -> some View {
        PageView(page: page, notebook: notebook, displayWidth: width,
                 onStrokeCount: { strokeCounts[page.id] = $0 },
                 onNearBottom: { Task { await nearBottom(of: page) } },
                 onActive: {
                     guard currentPageID != page.id else { return }
                     touchedPageID = page.id
                     currentPageID = page.id
                 })
            .contextMenu {
                if notebook.canWrite { Button("Papier und Größe", systemImage: "doc.badge.gearshape") { setup = page } }
                Button("Seite als PDF teilen", systemImage: "square.and.arrow.up") { Task { if let url = await model.exportPDF(notebook, only: [page.id]) { model.shareItem = ShareItem(url: url) } } }
                if notebook.canWrite { Button("Seite löschen", systemImage: "trash", role: .destructive) { Task { await trash(page) } } }
            }
    }

    /// Small pages with their numbers; the one she is on is framed. A tap goes there.
    private var pageRail: some View {
        ScrollView {
            LazyVStack(spacing: 14) {
                ForEach(Array(pages.enumerated()), id: \.element.id) { index, page in
                    let current = page.id == currentPageID
                    VStack(spacing: 4) {
                        PageThumbnail(page: page, template: page.template ?? notebook.template, size: PageGeometry.size(for: notebook, page: page))
                            .overlay(RoundedRectangle(cornerRadius: 4, style: .continuous).stroke(Brand.accent, lineWidth: current ? 2.5 : 0))
                        Text("\(index + 1)").font(.caption2.weight(current ? .bold : .regular)).foregroundStyle(current ? Brand.accent : Color.secondary)
                    }
                    .contentShape(Rectangle())
                    .onTapGesture { go(to: page.id) }
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel("Seite \(index + 1)")
                    .accessibilityAddTraits(.isButton)
                }
            }
            .padding(.vertical, 24)
            .padding(.horizontal, 12)
        }
        .frame(width: 112)
        .background(.bar)
    }

    private var whiteboard: some View {
        ScrollView([.horizontal, .vertical]) {
            if let page = pages.first {
                PageView(page: page, notebook: notebook, displayWidth: PageGeometry.whiteboardWidth,
                         onStrokeCount: { strokeCounts[page.id] = $0 }, onNearBottom: {})
                    .padding(24)
            }
        }
    }

    @ViewBuilder private var positionLabel: some View {
        if notebook.type == .pages, let position = AutoPages.position(of: pages.firstIndex { $0.id == currentPageID } ?? 0, in: pages.count) {
            Text("Seite \(position.current) von \(position.total)")
                .font(.footnote)
                .foregroundStyle(.secondary)
        }
    }

    // MARK: Pages

    private func load() async {
        var loaded = (try? await model.store.pages(notebookID: notebook.id)) ?? []
        if loaded.isEmpty {
            let first = Page(notebookID: notebook.id, sort: PageOrder.key(after: nil, before: nil))
            await model.write { try await model.store.put(first) }
            loaded = [first]
            strokeCounts[first.id] = 0
        }
        pages = loaded
        // A search result or a fresh scan asks for one page.
        if let wanted = model.pendingPageID, loaded.contains(where: { $0.id == wanted }) {
            currentPageID = wanted
        } else if let last = model.lastPage(of: notebook.id), loaded.contains(where: { $0.id == last }) {
            // the app opens on the page she wrote on last
            currentPageID = last
        } else {
            currentPageID = loaded.first?.id
        }
        model.pendingPageID = nil
    }

    /// The app changed a page (an accepted suggestion): read the pages again without losing the place.
    private func reloadPages() async {
        let loaded = (try? await model.store.pages(notebookID: notebook.id)) ?? pages
        if !loaded.isEmpty { pages = loaded }
    }

    private func addPage(auto: Bool) async {
        let page = Page.following(pages.last, in: notebook.id, sort: PageOrder.key(after: pages.last?.sort, before: nil), autoCreated: auto)
        await model.write { try await model.store.put(page) }
        strokeCounts[page.id] = 0
        pages.append(page)
        if !auto { currentPageID = page.id }
    }

    /// A tap on a link: go to the page it names, in this notebook, or open the address.
    private func open(_ request: LinkRequest) {
        if let id = request.pageID, pages.contains(where: { $0.id == id }) {
            go(to: id)
        } else if let asset = request.pdfAsset {
            let target = pages.first { page in
                if case .pdf(let file, let index) = page.content { return file == asset && index == request.pdfIndex }
                return false
            }
            if let target { go(to: target.id) }
        } else if let url = request.url {
            UIApplication.shared.open(url)
        }
    }

    private func nearBottom(of page: Page) async {
        guard page.id == pages.last?.id else { return }
        await addPage(auto: true)
    }

    private func trash(_ page: Page) async {
        await model.write { try await model.store.put(page.movedToTrash(at: Date())) }
        pages.removeAll { $0.id == page.id }
        if pages.isEmpty { await load() }
    }

    /// Empty pages the app added itself are removed again when she leaves; pages she added or wrote on stay.
    private func trimAutoPages() async {
        let states = pages.map { PageState(id: $0.id, isEmpty: strokeCounts[$0.id] == 0 && $0.content == .drawing, wasAutoCreated: $0.autoCreated) }
        let kept = Set(AutoPages.trimmed(states).map(\.id))
        for page in pages where !kept.contains(page.id) {
            await model.write { try await model.store.write(page.deletion()) }
        }
    }
}
