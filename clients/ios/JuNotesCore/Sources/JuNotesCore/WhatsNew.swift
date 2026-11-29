import Foundation

/// One sentence per app version about what changed in using it (PLAN-1.0 A4, rule 7). The texts stand in `Resources/whats-new.json`.
public struct WhatsNewEntry: Codable, Equatable, Sendable, Identifiable {
    public let version: String
    public let text: String
    public var id: String { version }

    public init(version: String, text: String) {
        self.version = version
        self.text = text
    }
}

public enum WhatsNew {
    /// Every entry of the file, newest version first. A broken file gives an empty list, never a crash.
    public static func entries() -> [WhatsNewEntry] {
        guard let url = Bundle.module.url(forResource: "whats-new", withExtension: "json"), let data = try? Data(contentsOf: url) else { return [] }
        return decode(data)
    }

    static func decode(_ data: Data) -> [WhatsNewEntry] {
        let list = (try? JSONDecoder().decode([WhatsNewEntry].self, from: data)) ?? []
        return list.sorted { isNewer($0.version, than: $1.version) }
    }

    /// What to show once after an update: the entries newer than the last version she saw, up to the one running. The first start ever (nothing seen yet)
    /// shows only the entry of the running version, if it has one. Nothing at all when the version did not change.
    public static func toShow(_ entries: [WhatsNewEntry], current: String, lastSeen: String?) -> [WhatsNewEntry] {
        guard lastSeen != current else { return [] }
        let upToNow = entries.filter { !isNewer($0.version, than: current) }
        guard let lastSeen else { return upToNow.filter { $0.version == current } }
        return upToNow.filter { isNewer($0.version, than: lastSeen) }
    }

    /// Compares "0.10.1" and "0.9" by their numbers, part by part; a missing part counts as 0.
    public static func isNewer(_ a: String, than b: String) -> Bool {
        let left = numbers(a), right = numbers(b)
        for index in 0..<max(left.count, right.count) {
            let x = index < left.count ? left[index] : 0, y = index < right.count ? right[index] : 0
            if x != y { return x > y }
        }
        return false
    }

    private static func numbers(_ version: String) -> [Int] { version.split(separator: ".").map { Int($0.prefix { $0.isNumber }) ?? 0 } }
}
