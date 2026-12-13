import Foundation
import Testing
@testable import JuNotesCore

struct CoverDesignTests {
    @Test func theServersAnswerBecomesACoverTheAppCanDraw() throws {
        let json = Data(##"{"colorA":"#6fb1ff","colorB":"#3478f6","emoji":null,"symbol":"function","pattern":"grid"}"##.utf8)
        let design = try JSONDecoder().decode(CoverDesign.self, from: json)
        let cover = design.cover
        #expect(cover.style == .gradient)
        #expect(cover.colorA == "#6fb1ff" && cover.colorB == "#3478f6")
        #expect(cover.symbol == "function" && cover.emoji == nil)
        #expect(cover.pattern == .grid)
    }

    @Test func anEmojiWinsOverASymbolAndAnUnknownPatternIsNone() throws {
        let json = Data(##"{"colorA":"#ff9f0a","colorB":"#ffd15c","emoji":"🧸","symbol":"star","pattern":"spiral"}"##.utf8)
        let cover = try JSONDecoder().decode(CoverDesign.self, from: json).cover
        #expect(cover.emoji == "🧸" && cover.symbol == nil)
        #expect(cover.pattern == .none)
    }

    @Test func theCoverTaskHasItsOwnPath() {
        #expect(AITask.cover.rawValue == "cover")
    }
}

struct CoverTemplateTests {
    @Test func oldCoverJSONDecodesAsBeforeAndEncodesWithoutTheNewKeys() throws {
        let json = Data(##"{"style":"gradient","colorA":"#6fb1ff","colorB":"#3478f6","emoji":"🧸","pattern":"dots"}"##.utf8)
        let cover = try JSONDecoder().decode(Cover.self, from: json)
        #expect(cover.style == .gradient && cover.colorA == "#6fb1ff" && cover.colorB == "#3478f6")
        #expect(cover.emoji == "🧸" && cover.pattern == .dots)
        #expect(cover.template == nil && cover.title == nil)
        let text = String(decoding: try JSONEncoder().encode(cover), as: UTF8.self)
        #expect(!text.contains("template") && !text.contains("title"))
    }

    @Test func aTemplateCoverRoundTrips() throws {
        let cover = Cover(style: .template, colorA: "#bdb2ff", template: "mesh", title: "big")
        let back = try JSONDecoder().decode(Cover.self, from: try JSONEncoder().encode(cover))
        #expect(back == cover)
        #expect(back.style == .template && back.template == "mesh" && back.title == "big")
    }

    @Test func anUnknownStyleStillDecodesAsAGradientAndTheTwelveTemplatesAreHere() throws {
        let cover = try JSONDecoder().decode(Cover.self, from: Data(##"{"style":"hologram","colorA":"#112233"}"##.utf8))
        #expect(cover.style == .gradient)
        #expect(Cover.templates.count == 12)
        #expect(Cover.templated("kraft").template == "kraft")
    }
}

struct CoverTintTests {
    private func close(_ x: String, _ y: String) -> Bool {
        let a = CoverTint.rgb(x), b = CoverTint.rgb(y)
        return abs(a.0 - b.0) < 0.01 && abs(a.1 - b.1) < 0.01 && abs(a.2 - b.2) < 0.01
    }

    @Test func theMainColourKeepsTheMockupsOwnColours() {
        let tint = CoverTint(a: "#bdb2ff", main: "#bdb2ff")
        for color in ["#f6d5e4", "#ffd6a5", "#a0e7e5", "#bdb2ff"] { #expect(close(tint.of(color), color)) }
    }

    @Test func anotherColourMovesTheMainColourAndTheRestFollows() {
        let tint = CoverTint(a: "#2a9d3f", main: "#e63946")
        #expect(abs(CoverTint.hsl(tint.of("#e63946")).h - CoverTint.hsl("#2a9d3f").h) < 1)
        #expect(!close(tint.of("#1d3557"), "#1d3557"))
        #expect(tint.of("#ffffff") == "#ffffff" && tint.of("#fffdf7") == "#fffdf7")
        // only the hue moves: lightness and saturation of a colour stay
        let moved = CoverTint.hsl(tint.of("#2a9d8f")), own = CoverTint.hsl("#2a9d8f")
        #expect(abs(moved.l - own.l) < 0.01 && abs(moved.s - own.s) < 0.02)
        #expect(CoverTint.luminance("#ffffff") > 0.99 && CoverTint.luminance("#000000") < 0.01)
    }

    @Test func theTitleModeIsHersOrTheTemplatesDefault() {
        #expect(Cover.templated("bauhaus").titleMode == "small")
        #expect(Cover.templated("mesh").titleMode == "label")
        #expect(Cover(style: .template, colorA: "#bdb2ff", template: "arcs", title: "none").titleMode == "none")
        #expect(Cover(style: .template, colorA: "#bdb2ff", template: "arcs", title: "weird").titleMode == "big")
    }
}

/// I9 to I11: one rule for the name and the colour on every cover, the same as the server's `CoverArt`.
struct CoverSameAsWebTests {
    @Test func aPlainCoverShowsTheNameOnlyWithAModeOtherThanNone() {
        #expect(Cover(style: .color, colorA: "#112233").plainTitleMode == nil)
        #expect(Cover(style: .gradient, colorA: "#112233", title: "none").plainTitleMode == nil)
        #expect(Cover(style: .gradient, colorA: "#112233", title: "weird").plainTitleMode == nil)
        #expect(Cover(style: .image, colorA: "#112233", title: "big").plainTitleMode == "big")
        #expect(Cover(style: .color, colorA: "#112233", title: "label").plainTitleMode == "label")
    }

    @Test func theNameIsCutToFortyCharactersAsSheSeesThem() {
        #expect(Cover.shownTitle("  Heft  ") == "Heft")
        #expect(Cover.shownTitle(String(repeating: "a", count: 50)).count == 40)
        #expect(Cover.shownTitle(String(repeating: "👨‍👩‍👧", count: 41)).count == 40)
    }

    @Test func aCoverWithoutAColourTakesTheFolderColour() throws {
        let cover = try JSONDecoder().decode(Cover.self, from: Data(##"{"style":"color"}"##.utf8))
        let shown = cover.resolved(fallback: "#a1b2c3")
        #expect(shown.colorA == "#a1b2c3" && shown.colorB == "#a1b2c3")
        // her own colours stay, a broken one falls back
        let own = Cover(style: .gradient, colorA: "#112233", colorB: "red;}").resolved(fallback: "#a1b2c3")
        #expect(own.colorA == "#112233" && own.colorB == "#112233")
        // a broken folder colour falls back to the grey
        #expect(cover.resolved(fallback: "nope").colorA == Cover.fallbackColor)
    }
}
