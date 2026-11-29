import Foundation

/// The notebooks open as tabs along the top (PLAN-1.0 B6): quick switching, kept over a restart, at most eight. Only the ids are kept; a notebook that is gone is dropped
/// when the tabs are restored.
public struct OpenTabs: Sendable, Codable, Equatable {
    public static let maximum = 8

    public private(set) var ids: [UUID]
    public private(set) var active: UUID?

    public init(ids: [UUID] = [], active: UUID? = nil) {
        var seen = Set<UUID>()
        self.ids = ids.filter { seen.insert($0).inserted }.suffix(Self.maximum).map { $0 }
        self.active = self.ids.contains { $0 == active } ? active : self.ids.last
    }

    /// Opens a notebook in a tab, or goes to its tab when it is open already (the tabs do not move). At nine the tab used longest ago goes, never the one just opened.
    public mutating func open(_ id: UUID) {
        if !ids.contains(id) {
            if ids.count >= Self.maximum, let oldest = ids.first(where: { $0 != active }) { ids.removeAll { $0 == oldest } }
            ids.append(id)
        }
        active = id
    }

    /// Closes a tab. The one that was active passes to its neighbour (the one after, else the one before); nil when none is left.
    public mutating func close(_ id: UUID) {
        guard let index = ids.firstIndex(of: id) else { return }
        ids.remove(at: index)
        if active == id { active = ids.isEmpty ? nil : ids[min(index, ids.count - 1)] }
    }

    /// Only the tabs of notebooks that still exist.
    public func restoring(existing: Set<UUID>) -> OpenTabs { OpenTabs(ids: ids.filter(existing.contains), active: active) }

    public func encoded() -> Data? { try? JSONEncoder().encode(self) }

    public static func decode(_ data: Data?) -> OpenTabs {
        guard let data, let value = try? JSONDecoder().decode(OpenTabs.self, from: data) else { return OpenTabs() }
        return OpenTabs(ids: value.ids, active: value.active)
    }
}
