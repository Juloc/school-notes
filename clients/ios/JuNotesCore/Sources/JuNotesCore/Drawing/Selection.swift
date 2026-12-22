import Foundation

/// The lasso (PLAN-1.0 B4): which strokes and objects a closed path around them selects, and what can be done to the selection. Pure geometry; the app draws the path
/// and the handles. The system's own selection of PencilKit is not open to apps, so this is a tool of our own.
public enum Lasso {
    /// A path that encloses less than this (page points squared) is a tap, not a selection.
    public static let minimumArea = 400.0

    public static func area(of polygon: [Vec]) -> Double {
        guard polygon.count >= 3 else { return 0 }
        var sum = 0.0
        for index in polygon.indices {
            let a = polygon[index], b = polygon[(index + 1) % polygon.count]
            sum += a.x * b.y - b.x * a.y
        }
        return abs(sum) / 2
    }

    /// Ray casting: the point is inside when a ray to the right crosses the border an odd number of times.
    public static func contains(_ polygon: [Vec], _ point: Vec) -> Bool {
        guard polygon.count >= 3 else { return false }
        var inside = false
        var previous = polygon[polygon.count - 1]
        for current in polygon {
            if (current.y > point.y) != (previous.y > point.y), point.x < (previous.x - current.x) * (point.y - current.y) / (previous.y - current.y) + current.x {
                inside.toggle()
            }
            previous = current
        }
        return inside
    }

    /// Strokes with at least `share` of their points inside, in the order they were given.
    public static func strokes(in polygon: [Vec], from strokes: [Stroke], share: Double = 0.6) -> [UUID] {
        guard area(of: polygon) >= minimumArea else { return [] }
        return strokes.filter { stroke in
            guard !stroke.points.isEmpty else { return false }
            let inside = stroke.points.filter { contains(polygon, Vec($0.x, $0.y)) }.count
            return Double(inside) / Double(stroke.points.count) >= share
        }.map(\.id)
    }

    /// Objects whose middle lies inside.
    public static func objects(in polygon: [Vec], from objects: [PageObject]) -> [UUID] {
        guard area(of: polygon) >= minimumArea else { return [] }
        return objects.filter { contains(polygon, Vec($0.x + $0.width / 2, $0.y + $0.height / 2)) }.map(\.id)
    }
}

/// What is done to a selection.
public enum SelectionEdit: Sendable, Equatable {
    case move(dx: Double, dy: Double)
    /// Larger or smaller about a fixed point (the middle of the selection, or the corner opposite the handle that is pulled).
    case scale(factor: Double, aroundX: Double, aroundY: Double)
    case recolor(String)
}

public struct SelectionBox: Sendable, Equatable {
    public var minX: Double
    public var minY: Double
    public var maxX: Double
    public var maxY: Double

    public var width: Double { maxX - minX }
    public var height: Double { maxY - minY }
    public var center: Vec { Vec((minX + maxX) / 2, (minY + maxY) / 2) }

    /// The box around strokes and objects; nil when there is nothing.
    public static func around(strokes: [Stroke], objects: [PageObject]) -> SelectionBox? {
        var xs: [Double] = [], ys: [Double] = []
        for stroke in strokes {
            let pad = stroke.width / 2
            for point in stroke.points {
                xs += [point.x - pad, point.x + pad]
                ys += [point.y - pad, point.y + pad]
            }
        }
        for object in objects {
            xs += [object.x, object.x + object.width]
            ys += [object.y, object.y + object.height]
        }
        guard let minX = xs.min(), let maxX = xs.max(), let minY = ys.min(), let maxY = ys.max() else { return nil }
        return SelectionBox(minX: minX, minY: minY, maxX: maxX, maxY: maxY)
    }

    public func moved(by edit: SelectionEdit) -> SelectionBox {
        switch edit {
        case .move(let dx, let dy): SelectionBox(minX: minX + dx, minY: minY + dy, maxX: maxX + dx, maxY: maxY + dy)
        case .scale(let factor, let cx, let cy): SelectionBox(minX: cx + (minX - cx) * factor, minY: cy + (minY - cy) * factor, maxX: cx + (maxX - cx) * factor, maxY: cy + (maxY - cy) * factor)
        case .recolor: self
        }
    }
}

extension Stroke {
    /// The stroke after the edit; the id stays (the app gives an edited stroke a new one, because a stroke is only ever added or deleted).
    public func applying(_ edit: SelectionEdit) -> Stroke {
        var copy = self
        switch edit {
        case .move(let dx, let dy):
            copy.points = points.map { var point = $0; point.x += dx; point.y += dy; return point }
        case .scale(let factor, let cx, let cy):
            copy.points = points.map { var point = $0; point.x = cx + (point.x - cx) * factor; point.y = cy + (point.y - cy) * factor; return point }
            copy = copy.thickened(by: factor, atLeast: 0.5)
        case .recolor(let hex):
            copy.color = hex
        }
        return copy
    }
}

extension PageObject {
    public func applying(_ edit: SelectionEdit) -> PageObject {
        var copy = self
        switch edit {
        case .move(let dx, let dy):
            copy.x += dx
            copy.y += dy
        case .scale(let factor, let cx, let cy):
            copy.x = cx + (x - cx) * factor
            copy.y = cy + (y - cy) * factor
            copy.width = max(16, width * factor)
            copy.height = max(16, height * factor)
            copy.fontSize = max(6, fontSize * factor)
        case .recolor(let hex):
            if type == .text || type == .tape || type == .sticker { copy.color = hex }
        }
        return copy
    }
}
