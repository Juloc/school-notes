import Foundation

/// The notebooks open as tabs along the top (PLAN-1.0 B6): quick switching, kept over a restart, at most eight. Only the ids are kept; a notebook that is gone is dropped
/// when the tabs are restored.
public struct OpenTabs: Sendable, Codable, Equatable {
    public static let maximum = 8

    public private(set) var ids: [UUID]
    public private(set) var active: UUID?
    /// The tabs in the order they were last used, the one used longest ago first. Kept apart from `ids`, because the tabs themselves do not move.
    public private(set) var used: [UUID]

    public init(ids: [UUID] = [], active: UUID? = nil, used: [UUID]? = nil) {
        var seen = Set<UUID>()
        self.ids = ids.filter { seen.insert($0).inserted }.suffix(Self.maximum).map { $0 }
        self.active = self.ids.contains { $0 == active } ? active : self.ids.last
        let tabs = Set(self.ids)
        var order: [UUID] = []
        for id in used ?? self.ids where tabs.contains(id) && !order.contains(id) { order.append(id) }
        // tabs missing from the order count as used longest ago; the active one as just used
        order = self.ids.filter { !order.contains($0) } + order
        if let current = self.active { order.removeAll { $0 == current }; order.append(current) }
        self.used = order
    }

    private enum CodingKeys: String, CodingKey { case ids, active, used }

    /// Older saved tabs have no order of use; then the order of the tabs stands for it.
    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        self.init(ids: try container.decode([UUID].self, forKey: .ids),
                  active: try container.decodeIfPresent(UUID.self, forKey: .active),
                  used: try container.decodeIfPresent([UUID].self, forKey: .used))
    }

    /// Opens a notebook in a tab, or goes to its tab when it is open already (the tabs do not move). At nine the tab used longest ago goes, never the one in use.
    public mutating func open(_ id: UUID) {
        if !ids.contains(id) {
            if ids.count >= Self.maximum, let oldest = used.first(where: { $0 != active }) {
                ids.removeAll { $0 == oldest }
                used.removeAll { $0 == oldest }
            }
            ids.append(id)
        }
        active = id
        used.removeAll { $0 == id }
        used.append(id)
    }

    /// Closes a tab. The one that was active passes to its neighbour (the one after, else the one before); nil when none is left.
    public mutating func close(_ id: UUID) {
        guard let index = ids.firstIndex(of: id) else { return }
        ids.remove(at: index)
        used.removeAll { $0 == id }
        if active == id {
            active = ids.isEmpty ? nil : ids[min(index, ids.count - 1)]
            if let current = active { used.removeAll { $0 == current }; used.append(current) }
        }
    }

    /// Only the tabs of notebooks that still exist.
    public func restoring(existing: Set<UUID>) -> OpenTabs { OpenTabs(ids: ids.filter(existing.contains), active: active, used: used) }

    public func encoded() -> Data? { try? JSONEncoder().encode(self) }

    public static func decode(_ data: Data?) -> OpenTabs {
        guard let data, let value = try? JSONDecoder().decode(OpenTabs.self, from: data) else { return OpenTabs() }
        return value
    }
}
