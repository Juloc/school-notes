import JuNotesCore
import SwiftUI

/// The twelve cover templates of the approved mockup (docs/mockup/umschlaege.html), drawn in the mockup's 300 x 400 space and scaled to the view.
/// The server draws the same set as SVG (`CoverArt`); the cover's first colour tints each one.
struct TemplateCoverArt: View {
    let template: String
    let color: String
    let title: String
    /// One of `Cover.titleModes`.
    let mode: String

    var body: some View {
        Canvas { context, size in
            let scale = size.width / 300
            var c = context
            c.scaleBy(x: scale, y: size.height / 400)
            draw(&c, scale: scale)
        }
    }

    private func rect(_ x: Double, _ y: Double, _ w: Double, _ h: Double) -> Path { Path(CGRect(x: x, y: y, width: w, height: h)) }
    private func circle(_ x: Double, _ y: Double, _ r: Double) -> Path { Path(ellipseIn: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r)) }
    private func col(_ hex: String, _ opacity: Double = 1) -> GraphicsContext.Shading { .color(Color(hex: hex).opacity(opacity)) }
    private var full: Path { rect(0, 0, 300, 400) }

    private func draw(_ c: inout GraphicsContext, scale: CGFloat) {
        let main = Cover.templates.first { $0.id == template }?.main ?? Cover.fallbackColor
        let t = CoverTint(a: color, main: main)
        var ink = "#1d1a16"
        switch template {
        case "mesh":
            c.fill(full, with: col(t.of("#f6d5e4")))
            c.drawLayer { layer in
                layer.addFilter(.blur(radius: 40 * scale))
                layer.fill(circle(60, 80, 120), with: col(t.of("#ffd6a5")))
                layer.fill(circle(260, 140, 120), with: col(t.of("#bdb2ff")))
                layer.fill(circle(120, 360, 140), with: col(t.of("#a0e7e5")))
            }
        case "waves":
            c.fill(full, with: col(t.of("#0f4c5c")))
            // start y, first control, second control, end y, colour: the three waves of the mockup
            let waves: [(Double, (Double, Double), (Double, Double), Double, String)] = [
                (230, (80, 200), (160, 270), 220, "#1d7874"),
                (280, (90, 250), (190, 320), 270, "#5fb49c"),
                (330, (100, 300), (200, 370), 320, "#c4f1be"),
            ]
            for (y, c1, c2, end, hex) in waves {
                var p = Path()
                p.move(to: CGPoint(x: 0, y: y))
                p.addCurve(to: CGPoint(x: 300, y: end), control1: CGPoint(x: c1.0, y: c1.1), control2: CGPoint(x: c2.0, y: c2.1))
                p.addLine(to: CGPoint(x: 300, y: 400))
                p.addLine(to: CGPoint(x: 0, y: 400))
                p.closeSubpath()
                c.fill(p, with: col(t.of(hex)))
            }
            ink = t.of("#0f4c5c")
        case "terrazzo":
            c.fill(full, with: col(t.of("#f4f1de")))
            let palette = ["#e07a5f", "#3d405b", "#81b29a", "#f2cc8f"].map { t.of($0) }
            for i in 0..<46 {
                let x = Double(i * 97 % 300), y = Double((i * 53 + (i % 7) * 31) % 400), r = Double(4 + (i % 5) * 2)
                var e = c
                e.translateBy(x: x, y: y)
                e.rotate(by: .degrees(Double(i * 37)))
                e.fill(Path(ellipseIn: CGRect(x: -(r + 3), y: -r, width: 2 * (r + 3), height: 2 * r)), with: col(palette[i % 4]))
            }
        case "bauhaus":
            c.fill(full, with: col(t.of("#f1e9da")))
            c.fill(circle(210, 110, 70), with: col(t.of("#e63946")))
            var half = Path()
            half.move(to: CGPoint(x: 40, y: 190))
            for step in 0...48 {
                let angle = Double.pi + Double.pi * Double(step) / 48
                half.addLine(to: CGPoint(x: 120 + 80 * cos(angle), y: 190 + 80 * sin(angle)))
            }
            half.closeSubpath()
            c.fill(half, with: col(t.of("#1d3557")))
            c.fill(rect(40, 190, 160, 40), with: col(t.of("#f4a261")))
            c.fill(rect(200, 190, 60, 130), with: col(t.of("#2a9d8f")))
            ink = t.of("#1d3557")
        case "stripes":
            c.fill(full, with: col(t.of("#ffb4a2")))
            var r = c
            r.rotate(by: .degrees(35))
            var x = -700.0
            while x < 700 {
                r.fill(rect(x, -700, 18, 1400), with: col(t.of("#e5989b")))
                x += 40
            }
        case "sunset":
            c.fill(full, with: .linearGradient(Gradient(stops: [
                .init(color: Color(hex: t.of("#ff7e5f")), location: 0),
                .init(color: Color(hex: t.of("#feb47b")), location: 0.6),
                .init(color: Color(hex: t.of("#ffe29a")), location: 1),
            ]), startPoint: .zero, endPoint: CGPoint(x: 0, y: 400)))
            c.fill(circle(150, 250, 70), with: col(t.of("#fff6e0"), 0.8))
            ink = t.of("#5b2a1c")
        case "arcs":
            c.fill(full, with: col(t.of("#264653")))
            for i in 0..<9 { c.stroke(circle(300, 0, 60 + Double(i) * 34), with: col(t.of("#e9c46a")), lineWidth: 3) }
            ink = "#ffffff"
        case "leaves":
            c.fill(full, with: col(t.of("#dad7cd")))
            let palette = ["#588157", "#a3b18a", "#3a5a40"].map { t.of($0) }
            for i in 0..<9 {
                let x = Double(40 + (i % 3) * 110), y = Double(40 + (i / 3) * 70)
                var leaf = Path()
                leaf.move(to: CGPoint(x: x, y: y))
                leaf.addQuadCurve(to: CGPoint(x: x + 60, y: y), control: CGPoint(x: x + 30, y: y - 40))
                leaf.addQuadCurve(to: CGPoint(x: x, y: y), control: CGPoint(x: x + 30, y: y + 40))
                var l = c
                l.translateBy(x: x + 30, y: y)
                l.rotate(by: .degrees(Double(-30 + i * 17)))
                l.translateBy(x: -(x + 30), y: -y)
                l.fill(leaf, with: col(palette[i % 3]))
            }
        case "gingham":
            c.fill(full, with: col("#ffffff"))
            let blue = t.of("#9bb7e0")
            var x = 0.0
            while x < 300 { c.fill(rect(x, 0, 18, 400), with: col(blue, 0.55)); x += 36 }
            var y = 0.0
            while y < 400 { c.fill(rect(0, y, 300, 18), with: col(blue, 0.55)); y += 36 }
        case "stars":
            c.fill(full, with: col(t.of("#14213d")))
            for i in 0..<60 {
                c.fill(circle(Double(i * 71 % 300), Double(i * 113 % 330), Double(i % 3) * 0.8 + 0.6), with: col("#ffffff", 0.4 + Double(i % 4) * 0.15))
            }
            c.fill(circle(220, 80, 28), with: col(t.of("#fca311")))
            ink = "#ffffff"
        case "confetti":
            c.fill(full, with: col(t.of("#fffaf0")))
            let palette = ["#ff595e", "#ffca3a", "#8ac926", "#1982c4", "#6a4c93"].map { t.of($0) }
            for i in 0..<40 {
                let x = Double(i * 89 % 290), y = Double(i * 61 % 390)
                var p = c
                p.translateBy(x: x, y: y)
                p.rotate(by: .degrees(Double(i * 29)))
                p.fill(Path(roundedRect: CGRect(x: 0, y: 0, width: 10, height: 4), cornerRadius: 2), with: col(palette[i % 5]))
            }
        default: // kraft
            c.fill(full, with: col(t.of("#c8a27a")))
            for i in 0..<260 {
                let x = Double(i * 53 % 300), y = Double(i * 97 % 400)
                c.fill(circle(x, y, 0.7 + Double(i % 3) * 0.4), with: col("#4d3319", 0.10 + Double(i % 4) * 0.03))
            }
        }
        if template == "kraft" { kraftTitle(&c) } else if template == "waves" { wavesTitle(&c, ink: ink) } else { genericTitle(&c, ink: ink) }
        c.fill(rect(0, 0, 14, 400), with: col("#000000", 0.10))
    }

    // ---------- the title ----------

    private func fitted(_ size: Double, _ width: Double) -> Double {
        title.isEmpty ? size : min(size, max(9, (width / (0.58 * Double(title.count))).rounded(.down)))
    }

    private func put(_ c: inout GraphicsContext, _ x: Double, _ baseline: Double, _ size: Double, _ weight: Font.Weight, _ hex: String, _ width: Double, anchor: UnitPoint = .bottomLeading, design: Font.Design = .default, italic: Bool = false) {
        let s = fitted(size, width)
        var font = Font.system(size: s, weight: weight, design: design)
        if italic { font = font.italic() }
        c.draw(Text(title).font(font).foregroundColor(Color(hex: hex)), at: CGPoint(x: x, y: baseline + s * 0.2), anchor: anchor)
    }

    private func genericTitle(_ c: inout GraphicsContext, ink: String) {
        switch mode {
        case "label" where !title.isEmpty:
            c.fill(Path(roundedRect: CGRect(x: 40, y: 250, width: 220, height: 64), cornerRadius: 14), with: col("#ffffff", 0.92))
            put(&c, 150, 291, 26, .bold, "#1d1a16", 196, anchor: .bottom)
        case "big": put(&c, 28, 340, 56, .heavy, ink, 244)
        case "small": put(&c, 28, 368, 24, .bold, ink, 244)
        default: break
        }
    }

    private func wavesTitle(_ c: inout GraphicsContext, ink: String) {
        switch mode {
        case "label": put(&c, 28, 90, 44, .heavy, "#ffffff", 244)
        case "big": put(&c, 28, 90, 56, .heavy, "#ffffff", 244)
        case "small": put(&c, 28, 368, 24, .bold, ink, 244)
        default: break
        }
    }

    private func kraftTitle(_ c: inout GraphicsContext) {
        guard mode != "none" else { return }
        c.fill(Path(roundedRect: CGRect(x: 36, y: 70, width: 228, height: 110), cornerRadius: 8), with: col("#fffdf7"))
        c.stroke(Path { $0.move(to: CGPoint(x: 56, y: 140)); $0.addLine(to: CGPoint(x: 244, y: 140)) }, with: col("#d9cbb7"), lineWidth: 2)
        put(&c, 150, 125, mode == "big" ? 40 : (mode == "small" ? 22 : 30), .regular, "#3b2f25", 200, anchor: .bottom, design: .serif, italic: true)
    }
}

/// The name on a plain cover (colour, gradient, picture), in the same three modes and places as `CoverArt` on the server: a label, big, or small at the foot; the ink is white
/// on a dark colour and dark on a light one.
struct PlainCoverTitle: View {
    let title: String
    /// One of "label", "big", "small".
    let mode: String
    let color: String

    var body: some View {
        Canvas { context, size in
            guard !title.isEmpty else { return }
            var c = context
            c.scaleBy(x: size.width / 300, y: size.height / 400)
            let ink = CoverTint.luminance(color) < 0.5 ? "#ffffff" : "#1d1a16"
            switch mode {
            case "label":
                c.fill(Path(roundedRect: CGRect(x: 40, y: 250, width: 220, height: 64), cornerRadius: 14), with: .color(.white.opacity(0.92)))
                put(&c, 150, 291, 26, .bold, "#1d1a16", 196, anchor: .bottom)
            case "big": put(&c, 28, 340, 56, .heavy, ink, 244)
            case "small": put(&c, 28, 368, 24, .bold, ink, 244)
            default: break
            }
        }
        .allowsHitTesting(false)
    }

    private func fitted(_ size: Double, _ width: Double) -> Double {
        min(size, max(9, (width / (0.58 * Double(title.count))).rounded(.down)))
    }

    private func put(_ c: inout GraphicsContext, _ x: Double, _ baseline: Double, _ size: Double, _ weight: Font.Weight, _ hex: String, _ width: Double, anchor: UnitPoint = .bottomLeading) {
        let s = fitted(size, width)
        c.draw(Text(title).font(.system(size: s, weight: weight)).foregroundColor(Color(hex: hex)), at: CGPoint(x: x, y: baseline + s * 0.2), anchor: anchor)
    }
}
