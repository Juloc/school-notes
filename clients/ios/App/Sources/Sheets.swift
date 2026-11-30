import JuNotesCore
import SwiftUI

struct NewNotebookSheet: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var title = ""
    @State private var type = NotebookKind.pages
    @State private var template = PageTemplate.ruled
    @State private var pageSize = PageSizeKind.a4
    @State private var landscape = false

    var body: some View {
        NavigationStack {
            Form {
                Section("Name") { TextField("Zum Beispiel Bruchrechnung", text: $title) }
                Section {
                    Picker("Art", selection: $type) {
                        Text("Heft mit Seiten").tag(NotebookKind.pages)
                        Text("Whiteboard, endlos").tag(NotebookKind.whiteboard)
                    }
                    .pickerStyle(.segmented)
                } footer: {
                    Text(type == .pages ? "Die Seiten laufen untereinander. Schreibst du unten weiter, kommt von selbst eine neue." : "Eine große Fläche ohne Seitenränder, zum Beispiel für Mindmaps.")
                }
                if type == .pages {
                    Section("Seitengröße") {
                        Picker("Größe", selection: $pageSize) {
                            ForEach(PageSizeKind.allCases) { Text($0.title).tag($0) }
                        }
                        .pickerStyle(.segmented)
                        Picker("Ausrichtung", selection: $landscape) {
                            Text("Hochformat").tag(false)
                            Text("Querformat").tag(true)
                        }
                        .pickerStyle(.segmented)
                    }
                }
                Section("Papier") {
                    Picker("Papier", selection: $template) {
                        ForEach(PageTemplate.allCases, id: \.self) { Text($0.title).tag($0) }
                    }
                    .pickerStyle(.inline)
                    .labelsHidden()
                }
            }
            .navigationTitle("Neues Heft")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Abbrechen") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Anlegen") {
                        Task { await model.addNotebook(title: title.trimmingCharacters(in: .whitespaces), type: type, template: template, pageSize: pageSize == .a4 ? nil : pageSize, landscape: landscape); dismiss() }
                    }
                    .disabled(title.trimmingCharacters(in: .whitespaces).isEmpty)
                }
            }
        }
        .presentationDetents([.medium, .large])
    }
}
