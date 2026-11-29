import Foundation
import JuNotesCore

/// The switch for all AI functions (PLAN-1.0 D3), kept on the server so the web and the iPad agree and a parent can see it.
extension AppModel {
    func refreshAISwitch(using transport: URLSessionTransport) async {
        guard let enabled = try? await transport.aiEnabled() else { return }
        aiEnabled = enabled
        UserDefaults.standard.set(enabled, forKey: "aiEnabled")
    }

    /// Sets the switch on the server first; only what the server confirms is shown, so the iPad never claims the AI is off while the server still answers it.
    func setAI(_ enabled: Bool) async {
        guard let transport = makeTransport() else {
            notice = "Zum Umschalten braucht das iPad die Verbindung zum Server."
            return
        }
        do {
            let now = try await transport.setAIEnabled(enabled)
            aiEnabled = now
            UserDefaults.standard.set(now, forKey: "aiEnabled")
        } catch {
            notice = "Das Umschalten hat nicht geklappt. Prüfe die Verbindung zum Server."
        }
    }
}
