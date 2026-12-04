import JuNotesCore
import SwiftUI

/// Saved, synced, backed up, always in plain words. Tapping it opens the server settings.
struct StatusLineView: View {
    @Environment(AppModel.self) private var model
    @State private var showSettings = false
    @State private var confirmReload = false

    var body: some View {
        VStack(spacing: 0) {
            if model.refusedChanges > 0 { refusedBar }
            line
        }
    }

    /// Changes the server did not take (PLAN-1.0 H1): said plainly, with the way back to the state of the server. Cancel is the default; nothing happens without her yes.
    private var refusedBar: some View {
        HStack(spacing: 12) {
            Label(model.refusedChanges == 1 ? "1 Änderung vom Server nicht angenommen" : "\(model.refusedChanges) Änderungen vom Server nicht angenommen", systemImage: "exclamationmark.triangle.fill")
                .foregroundStyle(.red)
                .lineLimit(2)
            Spacer(minLength: 0)
            Button("Neu vom Server laden") { confirmReload = true }
                .buttonStyle(.bordered)
        }
        .font(.footnote)
        .padding(.horizontal, 16)
        .padding(.vertical, 8)
        .background(.bar)
        .confirmationDialog("Neu vom Server laden?", isPresented: $confirmReload, titleVisibility: .visible) {
            Button("Neu vom Server laden", role: .destructive) { Task { await model.reloadFromServer() } }
            Button("Abbrechen", role: .cancel) {}
        } message: {
            Text("Es gilt dann der Stand des Servers. Auf diesem iPad gehen \(model.refusedChanges) nicht angenommene Änderungen verloren und alles, was noch nicht gesendet ist. Die Hefte werden danach neu geladen.")
        }
    }

    private var line: some View {
        // Refreshes every half minute, so "vor 2 Minuten" never goes stale.
        TimelineView(.periodic(from: .now, by: 30)) { context in
            let line = StatusLine(model.snapshot, now: context.date)
            let text = StatusLineText(now: context.date)
            HStack(spacing: 16) {
                segment(text.saved(line.saved), level: line.savedLevel)
                segment(text.sync(line.sync), level: line.syncLevel)
                segment(text.backup(line.backup), level: line.backupLevel)
                if let progress = model.exportProgress {
                    HStack(spacing: 6) { ProgressView().controlSize(.small); Text(progress) }.lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .font(.footnote)
            .padding(.horizontal, 16)
            .padding(.vertical, 8)
            .frame(maxWidth: .infinity)
            .background(.bar)
            .contentShape(Rectangle())
            .onTapGesture { showSettings = true }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.isButton)
        }
        .sheet(isPresented: $showSettings) { SettingsView() }
    }

    private func segment(_ title: String, level: Level) -> some View {
        Label {
            Text(title)
        } icon: {
            Image(systemName: symbol(level)).foregroundStyle(color(level))
        }
        .labelStyle(.titleAndIcon)
        .lineLimit(1)
    }

    private func symbol(_ level: Level) -> String {
        switch level {
        case .ok: "checkmark.circle.fill"
        case .waiting: "clock.fill"
        case .problem: "exclamationmark.triangle.fill"
        }
    }

    private func color(_ level: Level) -> Color {
        switch level {
        case .ok: .green
        case .waiting: .orange
        case .problem: .red
        }
    }
}
