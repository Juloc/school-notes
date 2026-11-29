import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// A moment a notebook can be set back to (PLAN-1.0 A6). `at` is kept as the server wrote it and sent back unchanged: the server counts in microseconds, and a moment
/// rounded on the way would miss the last changes of that moment.
public struct HistoryMoment: Sendable, Equatable, Identifiable {
    public let at: String
    public let date: Date
    public let changes: Int
    public var id: String { at }

    public init(at: String, date: Date, changes: Int) {
        self.at = at
        self.date = date
        self.changes = changes
    }
}

/// The moments of one day, newest first.
public struct HistoryDay: Sendable, Equatable, Identifiable {
    public let day: Date
    public let moments: [HistoryMoment]
    public var id: Date { day }
}

public struct ResetResult: Sendable, Equatable, Decodable {
    public let restored: Int
    public let removed: Int
}

public enum NotebookHistory {
    /// Reads the answer of `GET /api/v1/notebooks/{id}/history`; a moment whose time cannot be read is left out.
    public static func decodeMoments(_ data: Data) throws -> [HistoryMoment] {
        guard let object = try JSONSerialization.jsonObject(with: data) as? [String: Any], let list = object["moments"] as? [[String: Any]] else { throw TransportError.serverUnreachable }
        return list.compactMap { item in
            guard let at = item["at"] as? String, let date = parse(at) else { return nil }
            return HistoryMoment(at: at, date: date, changes: item["changes"] as? Int ?? 0)
        }
    }

    /// The moments by day, newest day first, in the calendar of the iPad.
    public static func byDay(_ moments: [HistoryMoment], calendar: Calendar = .current) -> [HistoryDay] {
        let groups = Dictionary(grouping: moments) { calendar.startOfDay(for: $0.date) }
        return groups.keys.sorted(by: >).map { day in HistoryDay(day: day, moments: groups[day]!.sorted { $0.date > $1.date }) }
    }

    static func parse(_ text: String) -> Date? {
        let withFraction = ISO8601DateFormatter()
        withFraction.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = withFraction.date(from: text) { return date }
        return ISO8601DateFormatter().date(from: text)
    }
}

extension URLSessionTransport {
    /// The moments of the last thirty days the notebook can be set back to, newest first.
    public func notebookMoments(id: UUID) async throws -> [HistoryMoment] {
        try await get(path: "api/v1/notebooks/\(id.uuidString.lowercased())/history") { try NotebookHistory.decodeMoments($0) }
    }

    /// Sets the notebook back to the moment. The server writes it as new changes; the next sync brings them to the iPad.
    public func resetNotebook(id: UUID, to moment: HistoryMoment) async throws -> ResetResult {
        var request = makeRequest(path: "api/v1/notebooks/\(id.uuidString.lowercased())/reset")
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: ["at": moment.at])
        let data = try await body(of: request)
        guard let result = try? JSONDecoder().decode(ResetResult.self, from: data) else { throw TransportError.serverUnreachable }
        return result
    }
}
