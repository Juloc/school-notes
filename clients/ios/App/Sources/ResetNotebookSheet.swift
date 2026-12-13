import JuNotesCore
import SwiftUI

/// "Früheren Stand wiederherstellen" (PLAN-1.0 A6): the moments of the last thirty days by day, and the reset after one question. The server keeps the earlier versions and
/// writes the reset as new changes; the sync then brings them here, like any other change. Needs the server; without it the sheet says so.
struct ResetNotebookSheet: View {
    let notebook: Notebook

    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var days: [HistoryDay] = []
    @State private var state = LoadState.loading
    @State private var chosen: HistoryMoment?
    @State private var working = false

    enum LoadState: Equatable { case loading, ready, failed(String) }

    var body: some View {
        NavigationStack {
            Group {
                switch state {
                case .loading:
                    ProgressView("Frühere Stände werden geladen")
                case .failed(let text):
                    ContentUnavailableView("Nicht erreichbar", systemImage: "wifi.slash", description: Text(text))
                case .ready where days.isEmpty:
                    ContentUnavailableView("Noch kein früherer Stand", systemImage: "clock.arrow.circlepath", description: Text("Sobald du in diesem Heft etwas änderst, kannst du hierher zurück."))
                case .ready:
                    List {
                        Section {
                            Text("Wähle einen Zeitpunkt der letzten 30 Tage. Das Heft sieht danach aus wie zu dieser Zeit.").font(.footnote).foregroundStyle(.secondary)
                        }
                        ForEach(days) { day in
                            Section(day.day.formatted(.dateTime.weekday(.wide).day().month(.wide))) {
                                ForEach(day.moments) { moment in
                                    Button { chosen = moment } label: {
                                        LabeledContent(moment.date.formatted(date: .omitted, time: .shortened), value: moment.changes == 0 ? "vor den Änderungen" : moment.changes == 1 ? "1 Änderung" : "\(moment.changes) Änderungen")
                                    }
                                    .disabled(working)
                                }
                            }
                        }
                    }
                }
            }
            .navigationTitle("Früherer Stand")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Abbrechen") { dismiss() } } }
            .task { await load() }
            .confirmationDialog(chosen.map { "Auf \($0.date.formatted(date: .abbreviated, time: .shortened)) zurücksetzen?" } ?? "", isPresented: Binding(get: { chosen != nil }, set: { if !$0 { chosen = nil } }), titleVisibility: .visible) {
                Button("Zurücksetzen", role: .destructive) { if let moment = chosen { Task { await reset(to: moment) } } }
                Button("Abbrechen", role: .cancel) { chosen = nil }
            } message: {
                Text("Was du danach in diesem Heft geschrieben hast, verschwindet aus dem Heft. Das Zurücksetzen lässt sich selbst wieder zurücksetzen.")
            }
        }
    }

    private func load() async {
        guard let transport = model.makeTransport() else {
            state = .failed("Zurücksetzen braucht den Server. Melde dich unter Einstellungen an.")
            return
        }
        // What is still waiting on the iPad goes first, so the list and the reset see it.
        await model.syncNow()
        do {
            days = NotebookHistory.byDay(try await transport.notebookMoments(id: notebook.id))
            state = .ready
        } catch TransportError.noNetwork {
            state = .failed("Kein Netz. Zurücksetzen geht nur mit Verbindung zum Server.")
        } catch {
            state = .failed("Der Server antwortet nicht.")
        }
    }

    private func reset(to moment: HistoryMoment) async {
        guard let transport = model.makeTransport() else { return }
        working = true
        defer { working = false }
        // The server sets the notebook back from what it has: everything of the iPad has to be there first (I3).
        let ran = await model.syncNow()
        if let refusal = NotebookHistory.resetRefusal(syncRan: ran, pendingChanges: model.snapshot.pendingChanges) {
            model.notice = refusal
            return
        }
        do {
            _ = try await transport.resetNotebook(id: notebook.id, to: moment)
            await model.syncNow()
            model.pageRevision += 1
            model.notice = "„\(notebook.title)“ steht wieder auf dem Stand von \(moment.date.formatted(date: .abbreviated, time: .shortened))."
            dismiss()
        } catch {
            model.notice = "Das Zurücksetzen hat nicht geklappt. Es hat sich nichts geändert."
        }
    }
}
