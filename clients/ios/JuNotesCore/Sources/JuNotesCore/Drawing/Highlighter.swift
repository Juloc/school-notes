import Foundation

/// The straight highlighter (PLAN-1.0 B2): a marker stroke becomes a straight line from where it began to where it ended, and highlighter strokes lie behind the writing.
public enum StraightHighlighter {
    /// A stroke that is nearly horizontal or vertical snaps to it (within this many degrees).
    public static let snapDegrees = 6.0

    public static func straightened(_ stroke: Stroke) -> Stroke {
        guard stroke.tool == .marker, let first = stroke.points.first, let last = stroke.points.last, stroke.points.count >= 2 else { return stroke }
        var end = last
        let dx = last.x - first.x, dy = last.y - first.y
        let angle = atan2(abs(dy), abs(dx)) * 180 / .pi
        if angle <= snapDegrees { end.y = first.y } else if angle >= 90 - snapDegrees { end.x = first.x }
        var copy = stroke
        // two samples keep the pressure and angles of the ends; the time of the first is 0
        var start = first
        start.time = 0
        end.time = max(last.time, 0.001)
        copy.points = stroke.evened([start, end])
        return copy
    }

    /// Highlighter strokes first, so everything else is drawn over them; the order inside each group stays.
    public static func behindTheWriting<T>(_ items: [T], isMarker: (T) -> Bool) -> [T] {
        items.filter(isMarker) + items.filter { !isMarker($0) }
    }
}
