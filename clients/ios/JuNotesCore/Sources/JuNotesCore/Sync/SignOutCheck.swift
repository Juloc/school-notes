import Foundation

/// What signing out asks first (PLAN-1.0 A1). Signing out never deletes anything: the notebooks and the changes not yet sent stay on the iPad and go to the
/// server when the same account signs in again. The question only says how many changes exist only here, so she can sync first.
public enum SignOutCheck {
    /// The sentence of the question, or nil when everything is on the server and signing out can go ahead with the usual question.
    public static func warning(pending: Int) -> String? {
        guard pending > 0 else { return nil }
        let changes = pending == 1 ? "1 Änderung liegt" : "\(pending) Änderungen liegen"
        return "\(changes) nur auf diesem iPad. Sie bleiben hier und gehen mit, wenn du dich wieder mit demselben Konto anmeldest. Mit „Erst abgleichen“ kommen sie jetzt auf den Server."
    }
}
