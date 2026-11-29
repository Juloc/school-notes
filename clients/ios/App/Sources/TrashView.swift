import JuNotesCore
import SwiftUI

/// Notebooks and pages that were deleted stay here thirty days and can be put back (PLAN-1.0 A2: pages too, by notebook).
struct TrashView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        Group {
            if model.trashed.isEmpty && model.trashedPages.isEmpty {
                ContentUnavailableView("Der Papierkorb ist leer", systemImage: "trash", description: Text("Gelöschte Hefte und Seiten bleiben hier 30 Tage und lassen sich zurückholen."))
            } else {
                List {
                    if !model.trashed.isEmpty {
                        Section("Hefte") {
                            ForEach(model.trashed) { notebook in
                                row(title: notebook.title, trashedAt: notebook.trashedAt) { await model.restore(notebook) }
                            }
                        }
                    }
                    ForEach(model.trashedPages) { group in
                        Section {
                            ForEach(group.pages) { item in
                                row(title: item.page.heading.map { "Seite \(item.number) · \($0)" } ?? "Seite \(item.number)", trashedAt: item.page.trashedAt) { await model.restore(item.page) }
                            }
                        } header: {
                            Text(group.notebook.trashedAt == nil ? "Seiten aus „\(group.notebook.title)“" : "Seiten aus „\(group.notebook.title)“ (Heft im Papierkorb)")
                        }
                    }
                }
            }
        }
        .navigationTitle("Papierkorb")
        .task { await model.reloadTrashedPages() }
    }

    private func row(title: String, trashedAt: Date?, restore: @escaping () async -> Void) -> some View {
        HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.headline)
                if let trashedAt {
                    let days = Trash.daysLeft(trashedAt: trashedAt, now: Date())
                    Text(days == 1 ? "Wird morgen endgültig gelöscht" : "Wird in \(days) Tagen endgültig gelöscht").font(.footnote).foregroundStyle(.secondary)
                }
            }
            Spacer()
            Button("Zurückholen") { Task { await restore() } }.buttonStyle(.bordered)
        }
    }
}
