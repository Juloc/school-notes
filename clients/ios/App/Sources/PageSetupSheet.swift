import JuNotesCore
import SwiftUI
import UniformTypeIdentifiers

/// Paper, size and turning of one page (PLAN-1.0 C1, C2): a notebook may have different paper on different pages, and a new page takes what the page before it has.
struct PageSetupSheet: View {
    let page: Page
    let notebook: Notebook
    let onChanged: (Page) -> Void

    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var template: PageTemplate
    @State private var size: PageSizeKind
    @State private var landscape: Bool
    @State private var paper: CustomPaper?
    @State private var importing = false
    /// The new size would leave some of her writing outside the sheet: asked once, nothing is deleted.
    @State private var askHidden = false

    init(page: Page, notebook: Notebook, onChanged: @escaping (Page) -> Void) {
        self.page = page
        self.notebook = notebook
        self.onChanged = onChanged
        _template = State(initialValue: page.template ?? notebook.template)
        _size = State(initialValue: page.pageSize ?? notebook.pageSize ?? .a4)
        _landscape = State(initialValue: page.landscape ?? notebook.landscape)
        _paper = State(initialValue: page.customPaper)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Button { paper = nil } label: { row("Gedrucktes Papier", selected: paper == nil) }
                    ForEach(model.paperTemplates.items) { item in
                        Button { paper = item.paper } label: { row(item.name, selected: paper == item.paper) }
                            .swipeActions { Button("Entfernen", role: .destructive) { model.removeTemplate(item.id) } }
                    }
                    Button("Neue Vorlage aus Datei", systemImage: "plus") { importing = true }
                } header: {
                    Text("Vorlage")
                } footer: {
                    Text("Ein PDF oder ein Bild als Papier, zum Beispiel ein Arbeitsblatt oder ein Notenpapier. Eine Vorlage ersetzt das gedruckte Papier.")
                }
                Section("Papier") {
                    Picker("Papier", selection: $template) {
                        ForEach(PageTemplate.allCases, id: \.self) { Text($0.title).tag($0) }
                    }
                    .pickerStyle(.inline)
                    .labelsHidden()
                }
                Section("Seitengröße") {
                    Picker("Größe", selection: $size) {
                        ForEach(PageSizeKind.allCases) { Text($0.title).tag($0) }
                    }
                    .pickerStyle(.segmented)
                    Picker("Ausrichtung", selection: $landscape) {
                        Text("Hochformat").tag(false)
                        Text("Querformat").tag(true)
                    }
                    .pickerStyle(.segmented)
                }
                Section {} footer: { Text("Nur diese Seite ändert sich. Neue Seiten übernehmen, was die Seite davor hat.") }
            }
            .navigationTitle("Papier und Größe")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Abbrechen") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) { Button("Fertig") { Task { await apply() } } }
            }
        }
        .presentationDetents([.large])
        .alert("Ein Teil der Schrift liegt dann außerhalb der Seite. Trotzdem ändern?", isPresented: $askHidden) {
            Button("Ändern") { Task { await save(draft()) } }
            Button("Abbrechen", role: .cancel) {}
        }
        .fileImporter(isPresented: $importing, allowedContentTypes: [.pdf, .image]) { result in
            guard case .success(let url) = result else { return }
            Task { if let made = await model.importTemplate(from: url) { paper = made.paper } }
        }
    }

    private func row(_ title: String, selected: Bool) -> some View {
        HStack {
            Text(title).foregroundStyle(.primary)
            Spacer()
            if selected { Image(systemName: "checkmark").foregroundStyle(Brand.accent) }
        }
    }

    private func draft() -> Page {
        var draft = page
        draft.template = template
        draft.pageSize = size
        draft.landscape = landscape
        draft.customPaper = paper
        return draft
    }

    /// A smaller or turned sheet asks first when writing or objects would lie outside it (review C2); it never cuts anything off.
    private func apply() async {
        let changed = draft()
        let old = PageGeometry.size(for: notebook, page: page), new = PageGeometry.size(for: notebook, page: changed)
        if new != old {
            let strokes = (try? await model.store.strokes(pageID: page.id)) ?? []
            let objects = (try? await model.store.objects(pageID: page.id)) ?? []
            if PageGeometry.hidesContent(SelectionBox.around(strokes: strokes, objects: objects), from: old, to: new) {
                askHidden = true
                return
            }
        }
        await save(changed)
    }

    private func save(_ changed: Page) async {
        await model.write { try await model.store.put(changed) }
        onChanged(changed)
        dismiss()
    }
}
