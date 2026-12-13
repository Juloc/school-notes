import Foundation

public enum SyncResult: Sendable, Equatable {
    case synced(pushed: Int, pulled: Int, at: Date)
    case offline
    case serverUnreachable
    case unauthorized
    case rejected(String)
    /// The local database failed; the work on the device is the problem here, not the network.
    case storeFailed(String)
    case alreadyRunning
}

/// Sends what is waiting, then fetches what is new, in batches, and never runs twice at once.
public actor SyncEngine {
    public static let defaultBatchSize = 200

    private let transport: any SyncTransport
    private let store: any SyncStore
    private let batchSize: Int
    private let now: @Sendable () -> Date
    private var running = false
    /// How many changes the server did not take since the app started or she reloaded from the server (PLAN-1.0 H1): a change to a row that is not hers, or that the
    /// share does not allow. They are not sent again; the app says so and offers "Neu vom Server laden".
    public private(set) var refused = 0

    public init(transport: any SyncTransport, store: any SyncStore, batchSize: Int = SyncEngine.defaultBatchSize, now: @escaping @Sendable () -> Date = { Date() }) {
        self.transport = transport
        self.store = store
        self.batchSize = batchSize
        self.now = now
    }

    public func sync() async -> SyncResult {
        guard !running else { return .alreadyRunning }
        running = true
        defer { running = false }

        var pushed = 0
        var pulled = 0
        do {
            while true {
                let pending = try await store.pendingChanges(limit: batchSize)
                refused += try await store.takeDroppedCount()
                if pending.isEmpty { break }
                try await send(pending)
                pushed += pending.count
            }

            while true {
                let cursor = try await store.cursor()
                let page = try await pull(since: cursor)
                if !page.changes.isEmpty || page.cursor != cursor {
                    try await store.apply(page.changes, cursor: page.cursor)
                }
                pulled += page.changes.count
                if !page.more { break }
            }
            return .synced(pushed: pushed, pulled: pulled, at: now())
        } catch let error as TransportError {
            switch error {
            case .noNetwork: return .offline
            case .serverUnreachable: return .serverUnreachable
            case .unauthorized: return .unauthorized
            case .rejected(let message): return .rejected(message)
            }
        } catch {
            return .storeFailed(String(describing: error))
        }
    }

    /// After "Neu vom Server laden" nothing refused is left on the device.
    public func clearRefused() { refused = 0 }

    /// Sends one batch. When the server refuses the whole request (a 4xx), the batch is sent one change at a time, so one bad change does not hold the others back for ever;
    /// the change the server still refuses is dropped from the outbox and counted as refused (I1).
    private func send(_ batch: [PendingChange]) async throws {
        do {
            let response = try await push(batch)
            refused += max(0, batch.count - response.accepted)
        } catch let error as TransportError {
            guard case .rejected = error else { throw error }
            if batch.count > 1 {
                for one in batch { try await send([one]) }
                return
            }
            refused += 1
        }
        try await store.markPushed(batch.map(\.outboxID))
    }

    // Transport failures stay transport errors; anything else from the transport means the server answered badly.
    private func push(_ pending: [PendingChange]) async throws -> PushResponse {
        try await wrap { try await self.transport.push(pending.map(\.change)) }
    }

    private func pull(since cursor: Int64) async throws -> PullResponse {
        try await wrap { try await self.transport.pull(since: cursor, limit: self.batchSize) }
    }

    private func wrap<T: Sendable>(_ call: () async throws -> T) async throws -> T {
        do {
            return try await call()
        } catch let error as TransportError {
            throw error
        } catch {
            throw TransportError.serverUnreachable
        }
    }
}

extension SyncSnapshot {
    /// Folds the outcome of a sync run into what the status line shows. `pending` is what still waits in the outbox.
    public mutating func record(_ result: SyncResult, pending: Int) {
        pendingChanges = pending
        switch result {
        case .synced(_, _, let at):
            lastSyncedAt = at
            connection = .online
            localWriteFailed = false
        case .offline:
            connection = .noNetwork
        case .unauthorized:
            connection = .signedOut
        case .serverUnreachable:
            connection = .serverUnreachable
        case .rejected:
            connection = .serverRefused
        case .storeFailed:
            localWriteFailed = true
        case .alreadyRunning:
            break
        }
    }
}
