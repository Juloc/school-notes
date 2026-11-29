import Foundation

/// A pen she keeps within reach: the kind of ink, its colour and its thickness (PLAN-1.0 B1).
public struct FavoritePen: Sendable, Codable, Equatable, Identifiable {
    public var id: UUID
    public var tool: StrokeTool
    public var color: String
    public var width: Double

    public init(id: UUID = UUID(), tool: StrokeTool, color: String, width: Double) {
        self.id = id
        self.tool = tool
        self.color = color
        self.width = width
    }
}

/// Up to five pens in a narrow bar, one of them in the hand. Kept on each device; the app opens with the pen she used last (simplicity rule 1).
public struct FavoritePens: Sendable, Codable, Equatable {
    public static let maximum = 5

    public private(set) var pens: [FavoritePen]
    public private(set) var selected: UUID?

    public static let standard = FavoritePens(pens: [
        FavoritePen(id: UUID(uuidString: "00000000-0000-0000-0000-0000000000f1")!, tool: .pen, color: "#1d1d1f", width: 2.5),
        FavoritePen(id: UUID(uuidString: "00000000-0000-0000-0000-0000000000f2")!, tool: .pen, color: "#1d2a8f", width: 2.5),
        FavoritePen(id: UUID(uuidString: "00000000-0000-0000-0000-0000000000f3")!, tool: .pen, color: "#c0262d", width: 2.5),
        FavoritePen(id: UUID(uuidString: "00000000-0000-0000-0000-0000000000f4")!, tool: .marker, color: "#ffe14d", width: 14),
        FavoritePen(id: UUID(uuidString: "00000000-0000-0000-0000-0000000000f5")!, tool: .pencil, color: "#555555", width: 3),
    ], selected: UUID(uuidString: "00000000-0000-0000-0000-0000000000f1"))

    public init(pens: [FavoritePen], selected: UUID? = nil) {
        self.pens = Array(pens.prefix(Self.maximum))
        self.selected = pens.contains { $0.id == selected } ? selected : pens.first?.id
    }

    public var current: FavoritePen? { pens.first { $0.id == selected } }

    public mutating func select(_ id: UUID) {
        if pens.contains(where: { $0.id == id }) { selected = id }
    }

    /// Changes a pen she pressed long on; its place and its id stay.
    public mutating func update(_ pen: FavoritePen) {
        if let index = pens.firstIndex(where: { $0.id == pen.id }) { pens[index] = pen }
    }

    /// Adds a pen at the end (nothing wanders, rule 4); false when all five places are taken.
    @discardableResult
    public mutating func add(_ pen: FavoritePen) -> Bool {
        guard pens.count < Self.maximum else { return false }
        pens.append(pen)
        return true
    }

    /// Takes a pen away; the last one cannot go.
    public mutating func remove(_ id: UUID) {
        guard pens.count > 1, let index = pens.firstIndex(where: { $0.id == id }) else { return }
        pens.remove(at: index)
        if selected == id { selected = pens.first?.id }
    }

    public func encoded() -> Data? { try? JSONEncoder().encode(self) }

    /// A damaged or missing store gives the standard pens, never a crash.
    public static func decode(_ data: Data?) -> FavoritePens {
        guard let data, let value = try? JSONDecoder().decode(FavoritePens.self, from: data), !value.pens.isEmpty else { return .standard }
        return FavoritePens(pens: value.pens, selected: value.selected)
    }
}
