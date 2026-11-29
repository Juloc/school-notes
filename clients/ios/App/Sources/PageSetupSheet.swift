import JuNotesCore
import SwiftUI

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

    init(page: Page, notebook: Notebook, onChanged: @escaping (Page) -> Void) {
        self.page = page
        self.notebook = notebook
        self.onChanged = onChanged
        _template = State(initialValue: page.template ?? notebook.template)
        _size = State(initialValue: page.pageSize ?? notebook.pageSize ?? .a4)
        _landscape = State(initialValue: page.landscape ?? notebook.landscape)
    }

    var body: some View {
        NavigationStack {
            Form {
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
    }

    private func apply() async {
        var draft = page
        draft.template = template
        draft.pageSize = size
        draft.landscape = landscape
        let changed = draft
        await model.write { try await model.store.put(changed) }
        onChanged(changed)
        dismiss()
    }
}
