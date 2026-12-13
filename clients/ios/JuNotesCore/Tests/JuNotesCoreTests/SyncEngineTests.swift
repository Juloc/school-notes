import Foundation
import Testing
@testable import JuNotesCore

struct SyncEngineTests {
    let server = InMemoryServer()

    func engine(_ device: InMemoryDevice, transport: (any SyncTransport)? = nil, batchSize: Int = 200) -> SyncEngine {
        SyncEngine(transport: transport ?? server, store: device, batchSize: batchSize, now: { Date(timeIntervalSince1970: 1_800_000_000) })
    }

    @Test func twoDevicesEndUpWithTheSameStrokes() async {
        let ipad = InMemoryDevice(), other = InMemoryDevice()
        await ipad.write(notebook("Mathe"))
        await ipad.write(stroke(1))
        await ipad.write(stroke(2))
        await other.write(stroke(3))

        _ = await engine(ipad).sync()
        _ = await engine(other).sync()
        _ = await engine(ipad).sync()

        #expect(await ipad.activeStrokeIDs() == [uuid(101), uuid(102), uuid(103)])
        #expect(await other.activeStrokeIDs() == [uuid(101), uuid(102), uuid(103)])
        #expect(await other.entity(.notebook, uuid(50))?.payload == .object(["title": .string("Mathe")]))
    }

    @Test func aDeletedStrokeDisappearsOnTheOtherDevice() async {
        let ipad = InMemoryDevice(), other = InMemoryDevice()
        await ipad.write(stroke(1))
        _ = await engine(ipad).sync()
        _ = await engine(other).sync()
        #expect(await other.activeStrokeIDs() == [uuid(101)])

        await ipad.write(stroke(1, deleted: true))
        _ = await engine(ipad).sync()
        _ = await engine(other).sync()

        #expect(await other.activeStrokeIDs().isEmpty)
    }

    @Test func theLastNotebookTitleWins() async {
        let ipad = InMemoryDevice(), other = InMemoryDevice()
        await ipad.write(notebook("Mathe"))
        _ = await engine(ipad).sync()
        await other.write(notebook("Mathematik"))
        _ = await engine(other).sync()
        _ = await engine(ipad).sync()

        #expect(await ipad.entity(.notebook, uuid(50))?.payload == .object(["title": .string("Mathematik")]))
    }

    @Test func aSyncReportsWhatItSentAndFetched() async throws {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        await ipad.write(stroke(2))

        let result = await engine(ipad).sync()

        // The two strokes come back in the pull, which is how the device learns the server has them.
        #expect(result == .synced(pushed: 2, pulled: 2, at: Date(timeIntervalSince1970: 1_800_000_000)))
        #expect(try await ipad.pendingCount() == 0)
    }

    @Test func aSecondSyncWithNothingNewDoesNothing() async {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        let sync = engine(ipad)
        _ = await sync.sync()

        let result = await sync.sync()

        #expect(result == .synced(pushed: 0, pulled: 0, at: Date(timeIntervalSince1970: 1_800_000_000)))
    }

    @Test func pushesGoOutInBatches() async {
        let ipad = InMemoryDevice()
        for n in 1...5 { await ipad.write(stroke(n)) }

        let result = await engine(ipad, batchSize: 2).sync()

        guard case .synced(let pushed, let pulled, _) = result else { Issue.record("not synced: \(result)"); return }
        #expect(pushed == 5)
        #expect(pulled == 5)
        #expect(await server.pushCalls == 3)
        #expect(await server.entities.count == 5)
    }

    @Test func nothingLeavesTheOutboxWhenThePushFails() async throws {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        let flaky = FlakyTransport(server)
        await flaky.fail(with: TransportError.noNetwork)

        let result = await engine(ipad, transport: flaky).sync()

        #expect(result == .offline)
        #expect(try await ipad.pendingCount() == 1)

        await flaky.fail(with: nil)
        _ = await engine(ipad, transport: flaky).sync()
        #expect(try await ipad.pendingCount() == 0)
        #expect(await server.entities.count == 1)
    }

    @Test(arguments: [
        (TransportError.serverUnreachable, SyncResult.serverUnreachable),
        (TransportError.unauthorized, SyncResult.unauthorized),
        (TransportError.rejected("zu groß"), SyncResult.rejected("zu groß")),
    ])
    func transportErrorsBecomeResults(error: TransportError, expected: SyncResult) async {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        let flaky = FlakyTransport(server)
        await flaky.fail(with: error)

        #expect(await engine(ipad, transport: flaky).sync() == expected)
    }

    @Test func anUnknownTransportFailureCountsAsAnUnreachableServer() async {
        struct Strange: Error {}
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        let flaky = FlakyTransport(server)
        await flaky.fail(with: Strange())

        #expect(await engine(ipad, transport: flaky).sync() == .serverUnreachable)
    }

    @Test func aFailingLocalDatabaseIsReportedAsThat() async {
        let ipad = InMemoryDevice()
        await ipad.setFailApply(true)
        await ipad.write(stroke(1))

        let result = await engine(ipad).sync()

        guard case .storeFailed = result else { Issue.record("expected storeFailed, got \(result)"); return }
    }

    @Test func twoSyncsAtOnceRunOnlyOnce() async {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        await server.setDelay(.milliseconds(150))
        let sync = engine(ipad)

        async let first = sync.sync()
        async let second = sync.sync()
        let results = await [first, second]

        #expect(results.contains(.alreadyRunning))
        #expect(results.contains { if case .synced = $0 { true } else { false } })
    }

    /// A server that takes all but the last change of every batch, as the real one does with a change to a row that is not hers (PLAN-1.0 H1).
    actor RefusingLast: SyncTransport {
        let base: InMemoryServer
        init(_ base: InMemoryServer) { self.base = base }
        func push(_ changes: [SyncChange]) async throws -> PushResponse {
            let taken = try await base.push(Array(changes.dropLast()))
            return PushResponse(accepted: taken.accepted, seq: taken.seq)
        }
        func pull(since: Int64, limit: Int) async throws -> PullResponse { try await base.pull(since: since, limit: limit) }
    }

    @Test func whatTheServerDidNotTakeIsCountedAndNotSentAgain() async {
        let ipad = InMemoryDevice()
        let sync = engine(ipad, transport: RefusingLast(server))
        await ipad.write(stroke(1))
        await ipad.write(stroke(2))

        _ = await sync.sync()
        #expect(await sync.refused == 1)
        #expect(await server.pushCalls == 1)

        _ = await sync.sync()
        #expect(await sync.refused == 1)
        #expect(await server.pushCalls == 1)

        await sync.clearRefused()
        #expect(await sync.refused == 0)
    }

    /// A server that refuses a whole request (a 400) when one change in it is bad, as a validating server does.
    actor RefusingBatchWithStroke: SyncTransport {
        let base: InMemoryServer
        let bad: UUID
        init(_ base: InMemoryServer, bad: UUID) { self.base = base; self.bad = bad }
        func push(_ changes: [SyncChange]) async throws -> PushResponse {
            if changes.contains(where: { $0.id == bad }) { throw TransportError.rejected("bad change") }
            return try await base.push(changes)
        }
        func pull(since: Int64, limit: Int) async throws -> PullResponse { try await base.pull(since: since, limit: limit) }
    }

    @Test func oneBadChangeDoesNotHoldBackTheOthersInItsBatch() async throws {
        let ipad = InMemoryDevice()
        for n in 1...3 { await ipad.write(stroke(n)) }
        let sync = engine(ipad, transport: RefusingBatchWithStroke(server, bad: uuid(102)), batchSize: 3)

        let result = await sync.sync()

        guard case .synced = result else { Issue.record("not synced: \(result)"); return }
        #expect(await sync.refused == 1)
        #expect(try await ipad.pendingCount() == 0)
        #expect(await server.entities.keys.map(\.id).sorted { $0.uuidString < $1.uuidString } == [uuid(101), uuid(103)])
    }

    @Test func unreadableOutboxRowsAreCountedAsRefused() async {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(1))
        await ipad.setDropped(3)
        let sync = engine(ipad)

        let result = await sync.sync()

        guard case .synced = result else { Issue.record("not synced: \(result)"); return }
        #expect(await sync.refused == 3)
    }

    @Test func aSingleBadChangeIsDroppedAndCounted() async throws {
        let ipad = InMemoryDevice()
        await ipad.write(stroke(2))
        let sync = engine(ipad, transport: RefusingBatchWithStroke(server, bad: uuid(102)))

        _ = await sync.sync()

        #expect(await sync.refused == 1)
        #expect(try await ipad.pendingCount() == 0)
    }
}
