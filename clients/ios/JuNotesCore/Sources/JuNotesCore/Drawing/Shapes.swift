import Foundation

/// A point of a path in page coordinates.
public struct Vec: Sendable, Equatable {
    public var x: Double
    public var y: Double
    public init(_ x: Double, _ y: Double) {
        self.x = x
        self.y = y
    }

    func distance(to other: Vec) -> Double { ((x - other.x) * (x - other.x) + (y - other.y) * (y - other.y)).squareRoot() }
}

/// A shape made clean from a hand-drawn stroke (PLAN-1.0 B3): the stroke is replaced by these points.
public enum RecognizedShape: Sendable, Equatable {
    case line(Vec, Vec)
    case arrow(from: Vec, to: Vec)
    case rectangle(minX: Double, minY: Double, maxX: Double, maxY: Double)
    case ellipse(centerX: Double, centerY: Double, radiusX: Double, radiusY: Double)
    case triangle(Vec, Vec, Vec)

    /// The path that replaces the stroke. Closed shapes end where they began; an ellipse is sampled.
    public var path: [Vec] {
        switch self {
        case .line(let a, let b):
            return [a, b]
        case .arrow(let from, let to):
            // the shaft and the two barbs of the head, drawn as one path: from, tip, left barb, tip, right barb
            let length = max(from.distance(to: to), 1)
            let head = min(length * 0.25, 28)
            let angle = atan2(to.y - from.y, to.x - from.x)
            let spread = Double.pi / 7
            let left = Vec(to.x - head * cos(angle - spread), to.y - head * sin(angle - spread))
            let right = Vec(to.x - head * cos(angle + spread), to.y - head * sin(angle + spread))
            return [from, to, left, to, right]
        case .rectangle(let minX, let minY, let maxX, let maxY):
            return [Vec(minX, minY), Vec(maxX, minY), Vec(maxX, maxY), Vec(minX, maxY), Vec(minX, minY)]
        case .ellipse(let cx, let cy, let rx, let ry):
            return (0...48).map { index in
                let t = Double(index) / 48 * 2 * Double.pi
                return Vec(cx + rx * cos(t), cy + ry * sin(t))
            }
        case .triangle(let a, let b, let c):
            return [a, b, c, a]
        }
    }
}

extension RecognizedShape {
    /// The path with a point at least every `spacing` points along it. PencilKit draws a smooth curve through the points of a stroke, so a path with only four corners
    /// would come out round; many points on each side keep the corners sharp.
    public func densePath(spacing: Double = 3) -> [Vec] {
        let corners = path
        guard var previous = corners.first else { return [] }
        var result = [previous]
        for next in corners.dropFirst() {
            let distance = previous.distance(to: next)
            let steps = max(1, Int((distance / spacing).rounded(.up)))
            for step in 1...steps {
                let t = Double(step) / Double(steps)
                result.append(Vec(previous.x + (next.x - previous.x) * t, previous.y + (next.y - previous.y) * t))
            }
            previous = next
        }
        return result
    }
}

/// Tells what a hand-drawn stroke was meant to be: a line, an arrow, a rectangle, an ellipse or a triangle (PLAN-1.0 B3). Pure geometry, so it is tested without an iPad.
public enum ShapeRecognizer {
    /// Strokes shorter than this (in page points) are never made into shapes: a dot, a tick or a letter.
    public static let minimumLength = 40.0

    public static func recognize(_ points: [Vec]) -> RecognizedShape? {
        guard points.count >= 8 else { return nil }
        let length = pathLength(points)
        guard length >= minimumLength, let first = points.first, let last = points.last else { return nil }
        let gap = first.distance(to: last)
        let box = bounds(of: points)
        let width = box.maxX - box.minX, height = box.maxY - box.minY
        let diagonal = (width * width + height * height).squareRoot()
        guard diagonal > 0 else { return nil }

        if gap > 0.22 * length {
            // open: a line, or a line with a head
            if let arrow = arrow(points, length: length) { return arrow }
            if gap / length > 0.88, maxDeviation(of: points, from: first, to: last) < 0.045 * gap { return .line(first, last) }
            return nil
        }

        // closed: the end is near the start
        guard width >= 20, height >= 20 else { return nil }
        let corners = corners(of: points + [first], tolerance: 0.07 * diagonal)
        if corners.count == 3 { return .triangle(corners[0], corners[1], corners[2]) }
        if isRectangle(points, box: box) { return .rectangle(minX: box.minX, minY: box.minY, maxX: box.maxX, maxY: box.maxY) }
        if isEllipse(points, box: box) {
            return .ellipse(centerX: (box.minX + box.maxX) / 2, centerY: (box.minY + box.maxY) / 2, radiusX: width / 2, radiusY: height / 2)
        }
        return nil
    }

    // MARK: Open shapes

    /// A straight shaft whose end turns back in a short hook (the head): the point farthest from the start is the tip, and what comes after it is short and returns toward it.
    private static func arrow(_ points: [Vec], length: Double) -> RecognizedShape? {
        let first = points[0]
        guard let tipIndex = points.indices.max(by: { points[$0].distance(to: first) < points[$1].distance(to: first) }) else { return nil }
        let tip = points[tipIndex]
        let shaft = Array(points[0...tipIndex])
        let afterwards = Array(points[tipIndex...])
        let shaftLength = pathLength(shaft)
        let headLength = pathLength(afterwards)
        guard shaftLength > 40, headLength > 0.12 * shaftLength, headLength < 0.9 * shaftLength, tipIndex < points.count - 3 else { return nil }
        guard maxDeviation(of: shaft, from: first, to: tip) < 0.07 * first.distance(to: tip) else { return nil }
        // the hook must stay near the tip: no point after it is farther from the tip than the shaft is long
        let reach = afterwards.map { $0.distance(to: tip) }.max() ?? 0
        guard reach < 0.45 * first.distance(to: tip), reach > 0.08 * first.distance(to: tip) else { return nil }
        // and it goes out and comes back at least once (a barb, back to the tip, a barb)
        let returns = zip(afterwards, afterwards.dropFirst()).filter { $0.distance(to: tip) > $1.distance(to: tip) }.count
        guard returns >= 2 else { return nil }
        return .arrow(from: first, to: tip)
    }

    // MARK: Closed shapes

    private static func isRectangle(_ points: [Vec], box: (minX: Double, minY: Double, maxX: Double, maxY: Double)) -> Bool {
        let width = box.maxX - box.minX, height = box.maxY - box.minY
        let scale = min(width, height)
        var total = 0.0
        var touched = [false, false, false, false]
        for point in points {
            let distances = [point.y - box.minY, box.maxX - point.x, box.maxY - point.y, point.x - box.minX].map(abs)
            let nearest = distances.min() ?? 0
            total += nearest
            if nearest < 0.12 * scale, let side = distances.firstIndex(of: nearest) { touched[side] = true }
        }
        return total / Double(points.count) < 0.055 * scale && !touched.contains(false)
    }

    private static func isEllipse(_ points: [Vec], box: (minX: Double, minY: Double, maxX: Double, maxY: Double)) -> Bool {
        let a = (box.maxX - box.minX) / 2, b = (box.maxY - box.minY) / 2
        guard a > 0, b > 0 else { return false }
        let cx = (box.minX + box.maxX) / 2, cy = (box.minY + box.maxY) / 2
        let deviation = points.map { abs(pow(($0.x - cx) / a, 2) + pow(($0.y - cy) / b, 2) - 1) }.reduce(0, +) / Double(points.count)
        return deviation < 0.14
    }

    /// The corners of a closed path, by Douglas-Peucker: the path is cut at the point farthest from the chord until every piece is straight within the tolerance.
    private static func corners(of closed: [Vec], tolerance: Double) -> [Vec] {
        guard let first = closed.first else { return [] }
        // start from the point farthest from the start, so the closing point is not itself a corner
        guard let far = closed.indices.max(by: { closed[$0].distance(to: first) < closed[$1].distance(to: first) }), far > 0, far < closed.count - 1 else { return [] }
        var keep = Set([0, far, closed.count - 1])
        simplify(closed, from: 0, to: far, tolerance: tolerance, keep: &keep)
        simplify(closed, from: far, to: closed.count - 1, tolerance: tolerance, keep: &keep)
        // the start and the end are one point; the corners are the others
        return keep.sorted().dropLast().map { closed[$0] }
    }

    private static func simplify(_ points: [Vec], from: Int, to: Int, tolerance: Double, keep: inout Set<Int>) {
        guard to - from > 1 else { return }
        var worst = 0.0
        var index = from
        for candidate in (from + 1)..<to {
            let distance = distanceToSegment(points[candidate], points[from], points[to])
            if distance > worst {
                worst = distance
                index = candidate
            }
        }
        if worst > tolerance {
            keep.insert(index)
            simplify(points, from: from, to: index, tolerance: tolerance, keep: &keep)
            simplify(points, from: index, to: to, tolerance: tolerance, keep: &keep)
        }
    }

    // MARK: Helpers

    static func pathLength(_ points: [Vec]) -> Double {
        zip(points, points.dropFirst()).reduce(0) { $0 + $1.0.distance(to: $1.1) }
    }

    static func bounds(of points: [Vec]) -> (minX: Double, minY: Double, maxX: Double, maxY: Double) {
        (points.map(\.x).min() ?? 0, points.map(\.y).min() ?? 0, points.map(\.x).max() ?? 0, points.map(\.y).max() ?? 0)
    }

    static func maxDeviation(of points: [Vec], from a: Vec, to b: Vec) -> Double {
        points.map { distanceToSegment($0, a, b) }.max() ?? 0
    }

    static func distanceToSegment(_ p: Vec, _ a: Vec, _ b: Vec) -> Double {
        let dx = b.x - a.x, dy = b.y - a.y
        let squared = dx * dx + dy * dy
        guard squared > 0 else { return p.distance(to: a) }
        let t = max(0, min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / squared))
        return p.distance(to: Vec(a.x + t * dx, a.y + t * dy))
    }
}

/// Whether a stroke ended with the pen held still (PLAN-1.0 B3: hold at the end, and the shape becomes clean). The time of the points is what PencilKit records.
public enum HoldAtEnd {
    public static let seconds = 0.5
    public static let radius = 5.0

    /// The points without the standing still at the end, or nil when the pen did not rest there long enough.
    public static func trimmed(_ points: [StrokePoint]) -> [StrokePoint]? {
        guard let last = points.last else { return nil }
        var index = points.count - 1
        while index > 0, Vec(points[index - 1].x, points[index - 1].y).distance(to: Vec(last.x, last.y)) <= radius { index -= 1 }
        guard last.time - points[index].time >= seconds, index >= 7 else { return nil }
        return Array(points[...index])
    }
}
