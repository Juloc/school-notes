import AuthenticationServices
import JuNotesCore
import SwiftUI

struct SettingsView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @Environment(\.webAuthenticationSession) private var webAuthenticationSession
    @State private var address = ""
    @State private var message: String?
    @State private var working = false
    @State private var showCode = false
    @State private var confirmSignOut = false
    /// What signing out found still waiting, for the question; nil when everything is on the server.
    @State private var signOutWarning: String?
    @State private var testResult: String?
    @AppStorage("hideSidebarWhileWriting") private var hideSidebarWhileWriting = true
    @AppStorage(ToolPicker.snapShapesKey) private var snapShapes = true

    private var server: URL? { ServerSettings(urlString: address, token: "", personName: "").url }

    var body: some View {
        NavigationStack {
            Form {
                if model.settings.isComplete { signedIn } else { signIn }

                Section {
                    Toggle("Unterricht entfällt", isOn: Binding(get: { model.reminderSettings.cancellations }, set: { model.reminderSettings.cancellations = $0; Task { await model.refreshReminders() } }))
                    Toggle("Neuigkeiten der Schule", isOn: Binding(get: { model.reminderSettings.news }, set: { model.reminderSettings.news = $0 }))
                    Toggle("Arbeit morgen", isOn: Binding(get: { model.reminderSettings.exams }, set: { model.reminderSettings.exams = $0; Task { await model.refreshReminders() } }))
                    Toggle("Lernplan heute", isOn: Binding(get: { model.reminderSettings.studyPlan }, set: { model.reminderSettings.studyPlan = $0; Task { await model.refreshReminders() } }))
                    Toggle("Karteikarten fällig", isOn: Binding(get: { model.reminderSettings.cards }, set: { model.reminderSettings.cards = $0; Task { await model.refreshReminders() } }))
                } header: {
                    Text("Benachrichtigungen")
                } footer: {
                    Text("Das iPad meldet sich selbst. Es schaut alle paar Stunden im Hintergrund nach, die Meldungen kommen also nicht auf die Sekunde genau. Erlaubnis dafür steht unter Einstellungen des iPads, School Notes, Mitteilungen.")
                }

                if model.settings.isComplete {
                    Section {
                        Toggle("KI-Funktionen", isOn: Binding(get: { model.aiEnabled }, set: { value in Task { await model.setAI(value) } }))
                    } footer: {
                        Text("Aus: Nichts geht an die KI, auf dem iPad und im Web. Wer das Konto verwaltet, sieht, dass sie aus ist. Die KI läuft sonst nur, wenn du sie selbst aufrufst.")
                    }
                }

                Section {
                    Button("Alle Hefte als ZIP", systemImage: "doc.zipper") { Task { working = true; if let url = await model.exportOpenFormat() { model.shareItem = ShareItem(url: url) }; working = false } }
                        .disabled(working)
                } header: {
                    Text("Mitnehmen")
                } footer: {
                    Text("Eine Datei mit allen Heften: je Heft eine Beschreibung, jede Seite als Bild (SVG) und die Dateien dazu. Du brauchst kein Programm von uns, um sie zu lesen. Gesperrte Hefte fehlen.")
                }

                Section {
                    Toggle("Formen begradigen", isOn: $snapShapes)
                    Toggle("Seitenleiste beim Schreiben ausblenden", isOn: $hideSidebarWhileWriting)
                } header: {
                    Text("Schreiben")
                } footer: {
                    Text("Hältst du den Stift am Ende eines Strichs kurz still, wird daraus eine saubere Linie, ein Pfeil, ein Rechteck, ein Kreis oder ein Dreieck. Ist das Ausblenden aus, bleibt der Baum der Ordner und Hefte neben dem Heft stehen.")
                }

                Section {
                    NavigationLink("Was ist neu") { WhatsNewList(entries: WhatsNew.entries()).navigationTitle("Was ist neu") }
                    LabeledContent("Version", value: WhatsNewState.currentVersion)
                }
            }
            .navigationTitle("Einstellungen")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) { Button("Fertig") { dismiss() } }
            }
            .onAppear { address = model.settings.urlString }
            .sheet(isPresented: $showCode) {
                PairingCodeView(server: server) { code, server in
                    try await model.signIn(code: code, server: server)
                    address = server.absoluteString
                }
            }
            .confirmationDialog("Abmelden?", isPresented: $confirmSignOut, titleVisibility: .visible) {
                if signOutWarning != nil {
                    Button("Erst abgleichen") { Task { await askToSignOut() } }
                }
                Button(signOutWarning == nil ? "Abmelden" : "Trotzdem abmelden", role: .destructive) { Task { working = true; await model.signOut(); working = false } }
                Button("Abbrechen", role: .cancel) {}
            } message: {
                Text(signOutWarning ?? "Das iPad wird auch auf dem Server entfernt. Deine Hefte bleiben auf dem iPad.")
            }
        }
        .presentationDetents([.large])
    }

    // MARK: Signed in

    @ViewBuilder private var signedIn: some View {
        Section {
            LabeledContent("Angemeldet als", value: model.settings.personName.isEmpty ? "–" : model.settings.personName)
            LabeledContent("Server", value: model.settings.url?.host() ?? model.settings.urlString)
            Button { Task { await test() } } label: {
                HStack { Text("Verbindung testen"); if working { Spacer(); ProgressView() } }
            }
            .disabled(working)
            if let testResult { Text(testResult).font(.footnote).foregroundStyle(.secondary) }
            Button("Abmelden", role: .destructive) { Task { await askToSignOut() } }
                .disabled(working)
        } header: {
            Text("Server")
        } footer: {
            Text("Dieses iPad hat einen eigenen Schlüssel. Auf dem Server siehst du es unter Einstellungen, Geräte, und kannst es dort auch entfernen.")
        }
    }

    // MARK: Not signed in

    @ViewBuilder private var signIn: some View {
        Section {
            TextField("https://notizen.example.de", text: $address)
                .keyboardType(.URL).textInputAutocapitalization(.never).autocorrectionDisabled()
            Button { Task { await signInWithWindow() } } label: {
                HStack { Text("Anmelden"); if working { Spacer(); ProgressView() } }
            }
            .disabled(working || !canSignIn)
            Button("Mit Code verbinden") { showCode = true }
                .disabled(working)
            if let message { Text(message).font(.footnote).foregroundStyle(.red) }
        } header: {
            Text("Server")
        } footer: {
            Text(addressHint)
        }
    }

    private var canSignIn: Bool {
        guard let server else { return false }
        return Pairing.allows(server)
    }

    private var addressHint: String {
        if let server, !Pairing.allows(server) { return "Anmelden geht nur über https. Prüfe die Adresse." }
        return "Trag einmal die Adresse deines Servers ein und melde dich an, wie im Browser. Ohne Server funktioniert alles weiter, nur das Sichern auf dem Server fehlt."
    }

    /// The sign-in window: the normal sign-in of the server in a private window of the system (nothing from Safari is taken over), which hands a pairing code back.
    private func signInWithWindow() async {
        guard let server, Pairing.allows(server) else { return }
        let state = Pairing.newState()
        let secret = Pairing.newVerifier()
        guard let start = Pairing.signInURL(server: server, state: state, challenge: Pairing.challenge(for: secret)) else { return }
        message = nil
        working = true
        defer { working = false }
        do {
            let answer = try await webAuthenticationSession.authenticate(using: start, callback: .customScheme(Pairing.callbackScheme), preferredBrowserSession: .ephemeral, additionalHeaderFields: [:])
            switch Pairing.readAnswer(answer, state: state) {
            case .code(let code):
                try await model.signIn(code: code, server: server, verifier: secret)
            case .failed, nil:
                message = "Die Anmeldung hat nicht geklappt. Versuch es noch einmal."
            }
        } catch let error as ASWebAuthenticationSessionError where error.code == .canceledLogin {
            // she closed the window: nothing to say
        } catch let error as PairingError {
            message = PairingCodeView.text(for: error)
        } catch let error as SignInError {
            message = error.text
        } catch {
            message = "Das Anmeldefenster ließ sich nicht öffnen. Prüfe die Adresse."
        }
    }

    /// Syncs first, then asks; the question names what is still only on this iPad (PLAN-1.0 A1).
    private func askToSignOut() async {
        working = true
        let pending = await model.syncBeforeSignOut()
        working = false
        signOutWarning = SignOutCheck.warning(pending: pending)
        confirmSignOut = true
    }

    private func test() async {
        guard let url = model.settings.url else { return }
        working = true
        defer { working = false }
        do {
            let info = try await URLSessionTransport(baseURL: url, token: model.settings.token).info()
            testResult = info.lastBackupAt == nil ? "Verbunden. Es gibt noch kein Backup auf dem Server." : "Verbunden. Der Server sichert regelmäßig."
        } catch TransportError.unauthorized {
            testResult = "Der Server kennt dieses iPad nicht mehr. Bitte abmelden und neu anmelden."
        } catch TransportError.noNetwork {
            testResult = "Kein Netz. Prüfe das WLAN."
        } catch {
            testResult = "Der Server antwortet nicht. Prüfe die Adresse."
        }
    }
}
