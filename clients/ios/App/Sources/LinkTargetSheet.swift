import JuNotesCore
import SwiftUI

/// Picks the page a link leads to (PLAN-1.0 C4): the pages of the notebook with their numbers and headings.
struct LinkTargetSheet: View {
    let pages: [Page]
    let onPick: (UUID, String) -> Void

    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List(Array(pages.enumerated()), id: \.element.id) { index, page in
                Button {
                    onPick(page.id, label(index: index, page: page))
                    dismiss()
                } label: {
                    HStack {
                        Text(label(index: index, page: page)).foregroundStyle(.primary)
                        Spacer()
                        if page.bookmarked { Image(systemName: "bookmark.fill").foregroundStyle(Brand.accent) }
                    }
                }
            }
            .navigationTitle("Verweis auf welche Seite?")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Abbrechen") { dismiss() } } }
        }
        .presentationDetents([.medium, .large])
    }

    private func label(index: Int, page: Page) -> String {
        let named = page.bookmarkTitle?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let detail = !named.isEmpty ? named : (page.heading ?? "")
        return detail.isEmpty ? "Seite \(index + 1)" : "Seite \(index + 1): \(detail)"
    }
}
