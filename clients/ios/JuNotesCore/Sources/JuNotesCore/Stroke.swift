import Foundation

public enum StrokeTool: String, Sendable, Codable, Equatable {
    case pen
    case marker
    case pencil
    case eraser
}

/// One sample of the Pencil. Pressure and angles are what the web view needs to draw the stroke as the iPad did.
///
/// `width`, `height`, `opacity` and `secondaryScale` are the nib PencilKit had at this point. They were added later: a stroke without them is read as before,
/// and older versions of the app ignore them.
public struct StrokePoint: Sendable, Codable, Equatable {
    public var x: Double
    public var y: Double
    public var pressure: Double
    public var altitude: Double
    public var azimuth: Double
    public var roll: Double
    /// Seconds since the stroke began.
    public var time: Double
    /// The nib at this point in page points; nil in a stroke saved without sizes.
    public var width: Double?
    public var height: Double?
    public var opacity: Double
    public var secondaryScale: Double

    /// The Pencil held upright, as it is written (three decimals), so a stroke that was saved and read again is equal to the one it was.
    public static let upright = 1.571

    public init(x: Double, y: Double, pressure: Double = 1, altitude: Double = StrokePoint.upright, azimuth: Double = 0, roll: Double = 0, time: Double = 0, width: Double? = nil, height: Double? = nil, opacity: Double = 1, secondaryScale: Double = 1) {
        self.x = x
        self.y = y
        self.pressure = pressure
        self.altitude = altitude
        self.azimuth = azimuth
        self.roll = roll
        self.time = time
        self.width = width
        self.height = height ?? width
        self.opacity = opacity
        self.secondaryScale = secondaryScale
    }

    enum CodingKeys: String, CodingKey { case x, y, pressure, altitude, azimuth, roll, time, width, height, opacity, secondaryScale }

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        x = try values.decode(Double.self, forKey: .x)
        y = try values.decode(Double.self, forKey: .y)
        pressure = try values.decode(Double.self, forKey: .pressure)
        altitude = try values.decode(Double.self, forKey: .altitude)
        azimuth = try values.decode(Double.self, forKey: .azimuth)
        roll = try values.decode(Double.self, forKey: .roll)
        time = try values.decode(Double.self, forKey: .time)
        width = try values.decodeIfPresent(Double.self, forKey: .width)
        height = try values.decodeIfPresent(Double.self, forKey: .height) ?? width
        opacity = try values.decodeIfPresent(Double.self, forKey: .opacity) ?? 1
        secondaryScale = try values.decodeIfPresent(Double.self, forKey: .secondaryScale) ?? 1
    }

    /// The seven first keys are always written (older versions need them), the others only when they say something. Numbers are rounded, so a stroke stays small.
    public func encode(to encoder: any Encoder) throws {
        var values = encoder.container(keyedBy: CodingKeys.self)
        try values.encode(x.rounded(places: 2), forKey: .x)
        try values.encode(y.rounded(places: 2), forKey: .y)
        try values.encode(pressure.rounded(places: 3), forKey: .pressure)
        try values.encode(altitude.rounded(places: 3), forKey: .altitude)
        try values.encode(azimuth.rounded(places: 3), forKey: .azimuth)
        try values.encode(roll.rounded(places: 3), forKey: .roll)
        try values.encode(time.rounded(places: 3), forKey: .time)
        if let width {
            try values.encode(width.rounded(places: 2), forKey: .width)
            if let height, height.rounded(places: 2) != width.rounded(places: 2) { try values.encode(height.rounded(places: 2), forKey: .height) }
        }
        if opacity.rounded(places: 3) != 1 { try values.encode(opacity.rounded(places: 3), forKey: .opacity) }
        if secondaryScale.rounded(places: 3) != 1 { try values.encode(secondaryScale.rounded(places: 3), forKey: .secondaryScale) }
    }
}

extension Double {
    fileprivate func rounded(places: Int) -> Double {
        let factor = places == 2 ? 100.0 : 1000.0
        return (self * factor).rounded() / factor
    }
}

/// The inks of PencilKit a stroke can be written with. `tool` says less and stays for older readers.
public enum StrokeInk: String, Sendable, CaseIterable {
    case pen, monoline, fountainPen, marker, watercolor, crayon, pencil
}

public struct Stroke: Sendable, Codable, Equatable, Identifiable {
    /// Stable across devices, so the sync can merge strokes instead of replacing the page.
    public var id: UUID
    public var tool: StrokeTool
    public var color: String
    /// The average width, for readers that know only one width per stroke.
    public var width: Double
    public var points: [StrokePoint]
    /// The name of the ink (`StrokeInk`); nil in a stroke saved without it. A name a later version writes is kept as it is.
    public var ink: String?
    /// How solid the colour is, when less than fully.
    public var alpha: Double?

    public init(id: UUID = UUID(), tool: StrokeTool = .pen, color: String = "#000000", width: Double = 2, points: [StrokePoint], ink: String? = nil, alpha: Double? = nil) {
        self.id = id
        self.tool = tool
        self.color = color
        self.width = width
        self.points = points
        self.ink = ink
        self.alpha = alpha
    }

    enum CodingKeys: String, CodingKey { case id, tool, color, width, points, ink, alpha }

    public func encode(to encoder: any Encoder) throws {
        var values = encoder.container(keyedBy: CodingKeys.self)
        try values.encode(id, forKey: .id)
        try values.encode(tool, forKey: .tool)
        try values.encode(color, forKey: .color)
        try values.encode(width.rounded(places: 3), forKey: .width)
        try values.encode(points, forKey: .points)
        try values.encodeIfPresent(ink, forKey: .ink)
        try values.encodeIfPresent(alpha?.rounded(places: 3), forKey: .alpha)
    }

    /// The nib at every point. A stroke saved without sizes gets them from its width and, for pen and pencil, gently from the pressure, so it is not flat.
    /// The server draws by the same rule (PageRenderer).
    public var nibs: [(width: Double, height: Double)] {
        let mean = points.isEmpty ? 0 : points.reduce(0) { $0 + $1.pressure } / Double(points.count)
        let pressed = (tool == .pen || tool == .pencil) && ink == nil && mean > 0
        return points.map { point in
            if let own = point.width { return (own, point.height ?? own) }
            guard pressed else { return (width, width) }
            let factor = min(max(1 + 0.35 * (point.pressure / mean - 1), 0.65), 1.35)
            // PencilKit's pen shows 2 x size - 4, so the change is made on what is seen
            let size = tool == .pencil ? width * factor : width > 2 ? (width * 2 - 4) * factor / 2 + 2 : width
            return (size, size)
        }
    }

    /// The stroke `factor` times as thick, every point of it.
    public func thickened(by factor: Double, atLeast minimum: Double = 0) -> Stroke {
        var copy = self
        copy.width = max(minimum, width * factor)
        copy.points = points.map { var point = $0; point.width = point.width.map { $0 * factor }; point.height = point.height.map { $0 * factor }; return point }
        return copy
    }

    /// The same ink drawn along other points (a recognised shape): a new stroke whose every point has the average nib of this one.
    public func redrawn(_ path: [StrokePoint]) -> Stroke {
        Stroke(tool: tool, color: color, width: width, points: evened(path), ink: ink, alpha: alpha)
    }

    /// `path` with the average nib and opacity of this stroke's points; without sizes when this stroke has none.
    func evened(_ path: [StrokePoint]) -> [StrokePoint] {
        let sized = points.compactMap { point in point.width.map { (width: $0, height: point.height ?? $0, opacity: point.opacity, secondary: point.secondaryScale) } }
        guard !sized.isEmpty else { return path }
        let count = Double(sized.count)
        let width = sized.reduce(0) { $0 + $1.width } / count
        let height = sized.reduce(0) { $0 + $1.height } / count
        let opacity = sized.reduce(0) { $0 + $1.opacity } / count
        let secondary = sized.reduce(0) { $0 + $1.secondary } / count
        return path.map { var point = $0; point.width = width; point.height = height; point.opacity = opacity; point.secondaryScale = secondary; return point }
    }

    /// A plain SVG path for the web app; the full point data stays in the document.
    public var svgPath: String {
        guard let first = points.first else { return "" }
        var path = "M\(Self.format(first.x)) \(Self.format(first.y))"
        for point in points.dropFirst() {
            path += " L\(Self.format(point.x)) \(Self.format(point.y))"
        }
        return path
    }

    private static func format(_ value: Double) -> String {
        let rounded = (value * 100).rounded() / 100
        return rounded == rounded.rounded() ? String(Int(rounded)) : String(rounded)
    }
}

/// The page's strokes as JSON, independent of PencilKit's own format.
public struct StrokeDocument: Sendable, Codable, Equatable {
    public static let currentVersion = 1

    public var version: Int
    public var pageID: UUID
    public var strokes: [Stroke]

    public init(pageID: UUID, strokes: [Stroke] = []) {
        self.version = Self.currentVersion
        self.pageID = pageID
        self.strokes = strokes
    }

    public enum DecodingFailure: Error, Equatable {
        case newerVersion(Int)
    }

    public func encoded() throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        return try encoder.encode(self)
    }

    public static func decode(_ data: Data) throws -> StrokeDocument {
        let document = try JSONDecoder().decode(StrokeDocument.self, from: data)
        guard document.version <= currentVersion else { throw DecodingFailure.newerVersion(document.version) }
        return document
    }

    /// Strokes by id: those only one side has are kept, a stroke both have is the same stroke. Order follows `self`, then the new ones.
    public func merged(with other: StrokeDocument) -> StrokeDocument {
        let known = Set(strokes.map(\.id))
        var result = self
        result.strokes += other.strokes.filter { !known.contains($0.id) }
        return result
    }
}
