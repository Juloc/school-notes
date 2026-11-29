import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

extension URLSessionTransport {
    /// Whether the AI functions are on for this person (PLAN-1.0 D3). On unless she switched them off, here or in the web.
    public func aiEnabled() async throws -> Bool {
        try await get(path: "api/v1/me/ai") { try Self.decodeEnabled($0) }
    }

    /// Switches all AI functions of this person on or off on the server; returns the value the server now holds.
    public func setAIEnabled(_ enabled: Bool) async throws -> Bool {
        var request = makeRequest(path: "api/v1/me/ai")
        request.httpMethod = "PUT"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: ["enabled": enabled])
        return try Self.decodeEnabled(try await body(of: request))
    }

    static func decodeEnabled(_ data: Data) throws -> Bool {
        guard let value = (try? JSONSerialization.jsonObject(with: data) as? [String: Any])?["enabled"] as? Bool else { throw TransportError.serverUnreachable }
        return value
    }
}
