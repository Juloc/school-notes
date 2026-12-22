import JuNotesCore
import PencilKit
import UIKit

/// PencilKit's strokes and JuNotes' own stroke format, both ways. The stored format is what the server and the web app understand.
enum StrokeConversion {
    /// PencilKit strokes carry no identity here, so one is recognised by when it was made, how many points it has and where it starts and ends.
    static func fingerprint(_ stroke: PKStroke) -> String {
        let path = stroke.path
        guard path.count > 0 else { return "empty-\(path.creationDate.timeIntervalSince1970)" }
        let first = path[0].location
        let last = path[path.count - 1].location
        return "\(path.creationDate.timeIntervalSince1970)|\(path.count)|\(Int(first.x * 10)),\(Int(first.y * 10))|\(Int(last.x * 10)),\(Int(last.y * 10))"
    }

    private static func inkType(_ ink: StrokeInk) -> PKInk.InkType {
        switch ink {
        case .pen: .pen
        case .monoline: .monoline
        case .fountainPen: .fountainPen
        case .marker: .marker
        case .watercolor: .watercolor
        case .crayon: .crayon
        case .pencil: .pencil
        }
    }

    static func stroke(from pk: PKStroke) -> Stroke {
        // an ink the app does not offer (a later iPadOS) is kept as a pen
        let ink = StrokeInk.allCases.first { inkType($0) == pk.ink.inkType } ?? .pen
        let tool: StrokeTool
        switch ink {
        case .marker: tool = .marker
        case .pencil: tool = .pencil
        default: tool = .pen
        }

        // A stroke can carry a transform (moved or scaled by PencilKit); the stored stroke is where it is seen, not where its path was first drawn.
        let path = pk.path
        let transform = pk.transform
        let scale = Double(sqrt(abs(transform.a * transform.d - transform.b * transform.c)))
        let turn = Double(atan2(transform.b, transform.a))
        var points: [StrokePoint] = []
        var totalWidth = 0.0
        for index in 0..<path.count {
            let point = path[index]
            let location = point.location.applying(transform)
            let width = Double(point.size.width) * scale
            totalWidth += width
            points.append(StrokePoint(x: Double(location.x), y: Double(location.y), pressure: Double(point.force), altitude: Double(point.altitude), azimuth: Double(point.azimuth) + turn, roll: 0, time: point.timeOffset,
                                      width: width, height: Double(point.size.height) * scale, opacity: Double(point.opacity), secondaryScale: Double(point.secondaryScale)))
        }
        var alpha: CGFloat = 1
        pk.ink.color.resolvedColor(with: UITraitCollection(userInterfaceStyle: .light)).getRed(nil, green: nil, blue: nil, alpha: &alpha)
        return Stroke(tool: tool, color: hex(pk.ink.color), width: path.count == 0 ? 2 : totalWidth / Double(path.count), points: points, ink: ink.rawValue, alpha: alpha < 0.999 ? Double(alpha) : nil)
    }

    static func pkStroke(from stroke: Stroke, creationDate: Date) -> PKStroke {
        let fallback: StrokeInk
        switch stroke.tool {
        case .marker: fallback = .marker
        case .pencil: fallback = .pencil
        default: fallback = .pen
        }
        let ink = stroke.ink.flatMap(StrokeInk.init(rawValue:)) ?? fallback

        let controlPoints = zip(stroke.points, stroke.nibs).map { point, nib in
            PKStrokePoint(location: CGPoint(x: point.x, y: point.y), timeOffset: point.time, size: CGSize(width: nib.width, height: nib.height), opacity: CGFloat(point.opacity),
                          force: CGFloat(point.pressure), azimuth: CGFloat(point.azimuth), altitude: CGFloat(point.altitude), secondaryScale: CGFloat(point.secondaryScale))
        }
        let path = PKStrokePath(controlPoints: controlPoints, creationDate: creationDate)
        var color = color(hex: stroke.color)
        if let alpha = stroke.alpha { color = color.withAlphaComponent(CGFloat(min(max(alpha, 0), 1))) }
        return PKStroke(ink: PKInk(inkType(ink), color: color), path: path)
    }

    static func hex(_ color: UIColor) -> String {
        let resolved = color.resolvedColor(with: UITraitCollection(userInterfaceStyle: .light))
        var red: CGFloat = 0, green: CGFloat = 0, blue: CGFloat = 0, alpha: CGFloat = 0
        resolved.getRed(&red, green: &green, blue: &blue, alpha: &alpha)
        return String(format: "#%02x%02x%02x", Int((red * 255).rounded()), Int((green * 255).rounded()), Int((blue * 255).rounded()))
    }

    static func color(hex: String) -> UIColor {
        let digits = hex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard digits.count == 6, let value = UInt32(digits, radix: 16) else { return .black }
        return UIColor(red: CGFloat((value >> 16) & 0xff) / 255, green: CGFloat((value >> 8) & 0xff) / 255, blue: CGFloat(value & 0xff) / 255, alpha: 1)
    }
}
