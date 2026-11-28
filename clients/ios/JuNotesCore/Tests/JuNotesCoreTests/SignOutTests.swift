import Foundation
import Testing
@testable import JuNotesCore

struct SignOutTests {
    let server = InMemoryServer()

    @Test func nothingWaitingMeansNoWarning() {
        #expect(SignOutCheck.warning(pending: 0) == nil)
    }

    @Test func theWarningCountsTheChanges() {
        #expect(SignOutCheck.warning(pending: 1)?.hasPrefix("1 Änderung liegt nur auf diesem iPad.") == true)
        #expect(SignOutCheck.warning(pending: 7)?.hasPrefix("7 Änderungen liegen nur auf diesem iPad.") == true)
    }

    /// Signing out forgets the key; the server then answers 401. Nothing leaves the outbox, and the same account signing in again sends all of it.
    @Test func pendingChangesSurviveSigningOutAndInAgain() async throws {
        let ipad = InMemoryDevice()
        await ipad.write(notebook("Mathe"))
        await ipad.write(stroke(1))
        await ipad.write(stroke(2))

        let signedOut = FlakyTransport(server)
        await signedOut.fail(with: TransportError.unauthorized)
        let refused = await SyncEngine(transport: signedOut, store: ipad).sync()
        #expect(refused == .unauthorized)
        #expect(try await ipad.pendingCount() == 3)
        #expect(await server.entities.isEmpty)

        let signedIn = await SyncEngine(transport: server, store: ipad).sync()
        guard case .synced(let pushed, _, _) = signedIn else { Issue.record("not synced: \(signedIn)"); return }
        #expect(pushed == 3)
        #expect(try await ipad.pendingCount() == 0)
        #expect(await server.entities.count == 3)
    }
}
