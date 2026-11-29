import JuNotesCore
import SwiftUI

/// The open notebooks as tabs along the top (PLAN-1.0 B6): a tap switches, the cross closes; at most eight, and they stay after a restart.
struct NotebookTabBar: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(model.tabs.ids, id: \.self) { id in
                    let isCurrent = id == model.tabs.active && model.writing
                    HStack(spacing: 8) {
                        Text(title(id)).font(.subheadline.weight(isCurrent ? .semibold : .regular)).lineLimit(1).frame(maxWidth: 160)
                        Button { Task { await model.closeTab(id) } } label: { Image(systemName: "xmark").font(.caption.weight(.bold)) }
                            .buttonStyle(.plain)
                            .accessibilityLabel("Tab schließen")
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 7)
                    .background(isCurrent ? Brand.accent.opacity(0.18) : Color.secondary.opacity(0.12), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                    .contentShape(Rectangle())
                    .onTapGesture { Task { await model.openTab(id) } }
                    .accessibilityElement(children: .combine)
                    .accessibilityAddTraits(isCurrent ? [.isButton, .isSelected] : .isButton)
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
        }
        .background(.bar)
    }

    private func title(_ id: UUID) -> String { model.tabTitles[id] ?? "Heft" }
}
