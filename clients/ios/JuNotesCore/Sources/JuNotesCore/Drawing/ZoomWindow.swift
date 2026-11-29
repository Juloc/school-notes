import Foundation

/// The frame of the zoom window on the page (PLAN-1.0 B5): a strip at the foot shows this part of the page enlarged, and the frame moves on while she writes.
/// It follows the pen when the pen leaves the middle part of the frame, and at the end of a line (the pen goes far back to the left and down) it jumps to the start of the next.
public struct ZoomWindow: Sendable, Equatable, Codable {
    public var x: Double
    public var y: Double
    public var width: Double
    public var height: Double

    /// The size of the frame in page points: how much of the page the strip shows.
    public static func frame(forStripWidth stripWidth: Double, stripHeight: Double, magnification: Double) -> (width: Double, height: Double) {
        (stripWidth / magnification, stripHeight / magnification)
    }

    public init(x: Double = 0, y: Double = 0, width: Double, height: Double) {
        self.x = x
        self.y = y
        self.width = width
        self.height = height
    }

    /// Where the frame stands after the pen touched (penX, penY) on a page of the given size. While the pen is in the middle 60 percent across and 70 percent down the
    /// frame stays; beyond that it moves just far enough to keep the pen at the edge of that part, so it does not jitter. A pen that has gone back to the left by more
    /// than half the frame while it is lower than the frame's middle starts the next line: the frame goes to the left margin and down with the pen.
    public func following(penX: Double, penY: Double, pageWidth: Double, pageHeight: Double) -> ZoomWindow {
        var next = self
        // the pen went back past the left edge of the frame and lower than the top of it: the next line
        if penX < x - width * 0.25 && penY > y + height * 0.4 {
            next.x = 0
            next.y = penY - height * 0.5
        } else {
            let left = x + width * 0.2, right = x + width * 0.8
            let top = y + height * 0.15, bottom = y + height * 0.85
            if penX > right { next.x = penX - width * 0.8 } else if penX < left { next.x = penX - width * 0.2 }
            if penY > bottom { next.y = penY - height * 0.85 } else if penY < top { next.y = penY - height * 0.15 }
        }
        next.x = min(max(0, next.x), max(0, pageWidth - width))
        next.y = min(max(0, next.y), max(0, pageHeight - height))
        return next
    }
}

/// How the page and the strip of the zoom window map onto each other: a point of the page inside the frame is `magnification` times as far from the frame's corner in the
/// strip. A stroke written in the strip goes back to the page smaller, and keeps its ink: the thickness is divided by the magnification as the strip multiplies it.
public struct ZoomMapping: Sendable, Equatable {
    public var frame: ZoomWindow
    public var magnification: Double

    public init(frame: ZoomWindow, magnification: Double) {
        self.frame = frame
        self.magnification = magnification
    }

    public func toStrip(_ stroke: Stroke) -> Stroke {
        var copy = stroke
        copy.points = stroke.points.map { var p = $0; p.x = (p.x - frame.x) * magnification; p.y = (p.y - frame.y) * magnification; return p }
        copy.width = stroke.width * magnification
        return copy
    }

    public func toPage(_ stroke: Stroke) -> Stroke {
        var copy = stroke
        copy.points = stroke.points.map { var p = $0; p.x = p.x / magnification + frame.x; p.y = p.y / magnification + frame.y; return p }
        copy.width = max(0.5, stroke.width / magnification)
        return copy
    }

    /// Whether a stroke touches the frame at all, so the strip only shows what is in it.
    public func shows(_ stroke: Stroke) -> Bool {
        stroke.points.contains { $0.x >= frame.x - 20 && $0.x <= frame.x + frame.width + 20 && $0.y >= frame.y - 20 && $0.y <= frame.y + frame.height + 20 }
    }
}
