import JuNotesCore
import SwiftUI

/// The folder tree in the sidebar (PLAN-1.0 C6): every folder with the notebooks that lie in it, each branch opens and closes with its arrow, and what she opened stays
/// open the next time. A tap on a folder shows it, a tap on a notebook opens it.
struct SidebarTree: View {
    @Environment(AppModel.self) private var model
    @AppStorage("sidebarExpanded") private var stored = ""

    var body: some View {
        ForEach(model.tree.nodes()) { node in
            SidebarBranch(node: node, stored: $stored)
        }
    }
}

struct SidebarBranch: View {
    let node: FolderNode
    @Binding var stored: String
    @Environment(AppModel.self) private var model

    private var expanded: Set<UUID> { Set(stored.split(separator: ",").compactMap { UUID(uuidString: String($0)) }) }
    private var notebooks: [Notebook] { model.sidebarNotebooks[node.id] ?? [] }

    private var isOpen: Binding<Bool> {
        Binding(
            get: { expanded.contains(node.id) },
            set: { open in
                var set = expanded
                if open { set.insert(node.id) } else { set.remove(node.id) }
                stored = set.map(\.uuidString).sorted().joined(separator: ",")
            }
        )
    }

    private var label: some View {
        Label { Text(node.folder.name) } icon: {
            Image(systemName: node.folder.closed ? "archivebox" : node.folder.symbol).foregroundStyle(Color(hex: node.folder.color))
        }
        .opacity(node.folder.closed ? 0.55 : 1)
        .tag(SidebarItem.folder(node.id))
    }

    var body: some View {
        if node.children == nil && notebooks.isEmpty {
            label
        } else {
            DisclosureGroup(isExpanded: isOpen) {
                ForEach(node.children ?? []) { SidebarBranch(node: $0, stored: $stored) }
                ForEach(notebooks) { notebook in
                    Label(notebook.title, systemImage: notebook.locked ? "lock" : "book.closed")
                        .lineLimit(1)
                        .tag(SidebarItem.notebook(notebook.id))
                }
            } label: {
                label
            }
        }
    }
}
