import JuNotesCore
import SwiftUI

/// "Was ist neu" (PLAN-1.0 A4): once after an update, and later under Einstellungen.
enum WhatsNewState {
    static let key = "whatsNewSeen"

    static var currentVersion: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0" }

    /// What to show now; empty when nothing changed since the last start. The demo for screenshots shows the newest entry only on its own screen.
    static func pending() -> [WhatsNewEntry] {
        if Demo.isOn { return Demo.screen == "whatsNew" ? Array(WhatsNew.entries().prefix(1)) : [] }
        return WhatsNew.toShow(WhatsNew.entries(), current: currentVersion, lastSeen: UserDefaults.standard.string(forKey: key))
    }

    static func markSeen() {
        guard !Demo.isOn else { return }
        UserDefaults.standard.set(currentVersion, forKey: key)
    }
}

struct WhatsNewItem: Identifiable {
    let entries: [WhatsNewEntry]
    var id: String { entries.map(\.version).joined(separator: ",") }
}

struct WhatsNewList: View {
    let entries: [WhatsNewEntry]

    var body: some View {
        List(entries) { entry in
            VStack(alignment: .leading, spacing: 4) {
                Text("Version \(entry.version)").font(.headline)
                Text(entry.text)
            }
            .padding(.vertical, 4)
        }
    }
}

/// The sheet after an update.
struct WhatsNewSheet: View {
    let entries: [WhatsNewEntry]
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            WhatsNewList(entries: entries)
                .navigationTitle("Was ist neu")
                .navigationBarTitleDisplayMode(.inline)
                .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Weiter") { dismiss() } } }
        }
        .presentationDetents([.medium])
    }
}
