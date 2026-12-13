import Foundation

/// Gives a cover template the colour she chose: only the hue turns, by the distance between her colour and the template's main colour. Every template colour keeps its own
/// saturation and lightness; near-grey colours (little difference between the channels) stay as they are. With `a` equal to the main colour the result is the mockup's own. The server does the same (`CoverArt`).
public struct CoverTint: Sendable {
    private let shift: Double

    public init(a: String, main: String) {
        shift = CoverTint.hsl(a).h - CoverTint.hsl(main).h
    }

    /// The tinted version of one of the template's colours, as "#rrggbb".
    public func of(_ color: String) -> String {
        let c = CoverTint.hsl(color)
        let rgb = CoverTint.rgb(color)
        if max(rgb.0, rgb.1, rgb.2) - min(rgb.0, rgb.1, rgb.2) < 0.12 { return color } // near grey: white, paper, dots (HSL saturation misleads near white)
        let h = (c.h + shift + 720).truncatingRemainder(dividingBy: 360)
        return CoverTint.hex(h: h, s: c.s, l: c.l)
    }

    /// How light a colour looks, 0 (black) to 1 (white); decides whether a title on it is white or dark.
    public static func luminance(_ hex: String) -> Double {
        let (r, g, b) = rgb(hex)
        return (0.2126 * r + 0.7152 * g + 0.0722 * b)
    }

    /// The red, green and blue of "#rrggbb" in 0...1; a bad colour reads as the cover's grey.
    public static func rgb(_ hex: String) -> (Double, Double, Double) {
        var text = hex.hasPrefix("#") ? String(hex.dropFirst()) : hex
        if text.count != 6 || text.contains(where: { !$0.isHexDigit }) { text = String(Cover.fallbackColor.dropFirst()) }
        let value = UInt32(text, radix: 16) ?? 0x8e8e93
        return (Double((value >> 16) & 0xff) / 255, Double((value >> 8) & 0xff) / 255, Double(value & 0xff) / 255)
    }

    static func hsl(_ hex: String) -> (h: Double, s: Double, l: Double) {
        let (r, g, b) = rgb(hex)
        let maxC = max(r, g, b), minC = min(r, g, b)
        let l = (maxC + minC) / 2
        if maxC == minC { return (0, 0, l) }
        let d = maxC - minC
        let s = l > 0.5 ? d / (2 - maxC - minC) : d / (maxC + minC)
        let h: Double
        if maxC == r { h = (g - b) / d + (g < b ? 6 : 0) } else if maxC == g { h = (b - r) / d + 2 } else { h = (r - g) / d + 4 }
        return (h * 60, s, l)
    }

    static func hex(h: Double, s: Double, l: Double) -> String {
        let q = l < 0.5 ? l * (1 + s) : l + s - l * s
        let p = 2 * l - q
        func channel(_ t: Double) -> String {
            let t = (t + 1).truncatingRemainder(dividingBy: 1)
            let v: Double
            if t < 1.0 / 6 { v = p + (q - p) * 6 * t } else if t < 0.5 { v = q } else if t < 2.0 / 3 { v = p + (q - p) * (2.0 / 3 - t) * 6 } else { v = p }
            return String(format: "%02x", Int((v * 255).rounded()))
        }
        return "#" + channel(h / 360 + 1.0 / 3) + channel(h / 360) + channel(h / 360 - 1.0 / 3)
    }
}

extension Cover {
    /// How the title sits on a template when she has not chosen: the mockup's own choice for that template.
    public static func defaultTitleMode(for template: String?) -> String {
        switch template {
        case "bauhaus", "sunset", "stars": "small"
        case "arcs": "big"
        default: "label"
        }
    }

    /// The mode in use: hers when it is one of `titleModes`, otherwise the template's default.
    public var titleMode: String {
        if let title, Cover.titleModes.contains(title) { return title }
        return Cover.defaultTitleMode(for: template)
    }
}

extension Cover {
    /// The longest name a cover shows; the server cuts at the same place (`CoverArt`).
    public static let maxTitleLength = 40

    /// The name as a cover shows it: trimmed and at most `maxTitleLength` characters as she sees them (an emoji is one).
    public static func shownTitle(_ title: String) -> String {
        String(title.trimmingCharacters(in: .whitespacesAndNewlines).prefix(maxTitleLength))
    }

    /// On a plain cover (colour, gradient, picture) the name shows only when she asked for a mode other than none (I9); the same rule on the shelf, in the editor and on the web.
    public var plainTitleMode: String? {
        guard let title, ["label", "big", "small"].contains(title) else { return nil }
        return title
    }

    /// A colour as "#rrggbb", or `fallback` when it is not one (a cover without a colour takes the folder's colour, I11).
    public static func colorOrFallback(_ hex: String, _ fallback: String) -> String {
        let digits = hex.dropFirst()
        return hex.hasPrefix("#") && digits.count == 6 && digits.allSatisfy(\.isHexDigit) ? hex : fallback
    }

    /// The same cover with its colours made safe: the first falls back to `fallback` (the folder's colour), the second to the first.
    public func resolved(fallback: String) -> Cover {
        var copy = self
        copy.colorA = Cover.colorOrFallback(colorA, Cover.colorOrFallback(fallback, Cover.fallbackColor))
        copy.colorB = Cover.colorOrFallback(colorB, copy.colorA)
        return copy
    }
}
