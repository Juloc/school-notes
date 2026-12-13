import Foundation

/// How the front of a folder or notebook looks: a colour, a gradient or her own picture, with a symbol or emoji and a pattern on top.
public struct Cover: Sendable, Codable, Equatable {
    public enum Style: String, Sendable, Codable, Equatable, CaseIterable {
        case color, gradient, image, template
    }

    public enum Pattern: String, Sendable, Codable, Equatable, CaseIterable {
        case none, lines, grid, dots
    }

    public var style: Style
    /// Hex colours such as "#6c5ce7": the colour, or the two ends of the gradient.
    public var colorA: String
    public var colorB: String
    /// The picture of an image cover; a file kept like a scan, on the device and on the server.
    public var assetID: UUID?
    /// An SF Symbol name; ignored when an emoji is set.
    public var symbol: String?
    public var emoji: String?
    public var pattern: Pattern
    /// One of `Cover.templates` for style `.template`; the cover is drawn from it and tinted by `colorA`. An unknown id is drawn as a gradient.
    public var template: String?
    /// How the notebook's name sits on a template: one of `Cover.titleModes`; nil means the template's own default.
    public var title: String?

    public init(style: Style = .gradient, colorA: String, colorB: String? = nil, assetID: UUID? = nil, symbol: String? = nil, emoji: String? = nil, pattern: Pattern = .none, template: String? = nil, title: String? = nil) {
        self.style = style
        self.colorA = colorA
        self.colorB = colorB ?? colorA
        self.assetID = assetID
        self.symbol = symbol
        self.emoji = emoji
        self.pattern = pattern
        self.template = template
        self.title = title
    }

    enum CodingKeys: String, CodingKey { case style, colorA, colorB, assetID, symbol, emoji, pattern, template, title }

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        style = (try? values.decodeIfPresent(Style.self, forKey: .style)) ?? .gradient
        // a cover without a colour stays without one; whoever draws it takes the folder's colour (`resolved(fallback:)`)
        colorA = try values.decodeIfPresent(String.self, forKey: .colorA) ?? ""
        colorB = try values.decodeIfPresent(String.self, forKey: .colorB) ?? colorA
        assetID = try values.decodeIfPresent(UUID.self, forKey: .assetID)
        symbol = try values.decodeIfPresent(String.self, forKey: .symbol)
        emoji = try values.decodeIfPresent(String.self, forKey: .emoji)
        pattern = (try? values.decodeIfPresent(Pattern.self, forKey: .pattern)) ?? .none
        template = try? values.decodeIfPresent(String.self, forKey: .template)
        title = try? values.decodeIfPresent(String.self, forKey: .title)
    }

    /// The twelve templates of the approved mockup, with the name she sees; the server draws the same set (`CoverArt`).
    public static let templates: [(id: String, name: String, main: String)] = [
        ("mesh", "Pastell-Mesh", "#bdb2ff"),
        ("waves", "Wellen", "#1d7874"),
        ("terrazzo", "Terrazzo", "#e07a5f"),
        ("bauhaus", "Bauhaus", "#e63946"),
        ("stripes", "Streifen", "#e5989b"),
        ("sunset", "Sonnenuntergang", "#ff7e5f"),
        ("arcs", "Linien-Bögen", "#264653"),
        ("leaves", "Blätter", "#588157"),
        ("gingham", "Vichy-Karo", "#9bb7e0"),
        ("stars", "Sternenhimmel", "#14213d"),
        ("confetti", "Konfetti", "#ff595e"),
        ("kraft", "Kraftpapier", "#c8a27a"),
    ]

    public static let titleModes = ["label", "big", "small", "none"]

    /// A template cover in the template's own colour.
    public static func templated(_ id: String) -> Cover {
        let main = templates.first { $0.id == id }?.main ?? fallbackColor
        return Cover(style: .template, colorA: main, template: id)
    }

    public static let fallbackColor = "#8e8e93"

    /// A cover that is just a folder's own colour, used while she has not designed one.
    public static func plain(color: String, symbol: String? = nil) -> Cover {
        Cover(style: .color, colorA: color, symbol: symbol)
    }

    /// The same cover with a different picture, or nil when the picture goes away and the cover falls back to a gradient.
    public func withImage(_ id: UUID?) -> Cover {
        var copy = self
        copy.assetID = id
        copy.style = id == nil ? .gradient : .image
        return copy
    }

    /// Gradients to choose from: a name and two colours.
    public static let presets: [(name: String, a: String, b: String)] = [
        ("Lavendel", "#8f7cf5", "#5b4bd6"),
        ("Himmel", "#6fb1ff", "#3478f6"),
        ("Minze", "#5fd8b5", "#12a78a"),
        ("Wiese", "#8fd96b", "#3fa73e"),
        ("Sonne", "#ffd15c", "#ff9f0a"),
        ("Koralle", "#ff9a7a", "#f2545b"),
        ("Rosé", "#ff9fc4", "#d6478a"),
        ("Beere", "#c87cf0", "#7b3fc4"),
        ("Meer", "#4fd1d9", "#1f7fb5"),
        ("Schiefer", "#8e9aaf", "#4a5568"),
        ("Sand", "#e6cfa5", "#b98a52"),
        ("Nacht", "#3c3f6b", "#14152e"),
    ]
}
