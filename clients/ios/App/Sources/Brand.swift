import JuNotesCore
import SwiftUI

/// The one colour JuNotes adds to the system look: a soft violet. Everything else is the system's.
enum Brand {
    static let accent = Color(red: 0.424, green: 0.361, blue: 0.906)
}

extension Color {
    /// A colour from the hex text the library stores, such as "#6c5ce7".
    init(hex: String) { self.init(uiColor: StrokeConversion.color(hex: hex)) }
}

extension View {
    /// A rounded card on the grouped background, the way Apple's own apps lay out an overview.
    func card() -> some View {
        padding(18)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Color(.secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 22, style: .continuous))
    }
}

/// A small heading for a card: symbol and words.
struct CardTitle: View {
    let text: String
    let symbol: String

    init(_ text: String, symbol: String) {
        self.text = text
        self.symbol = symbol
    }

    var body: some View {
        Label(text, systemImage: symbol)
            .font(.subheadline.weight(.semibold))
            .foregroundStyle(.secondary)
    }
}

/// A ring with a number inside, such as the minutes a lesson has left.
struct ProgressRing: View {
    let progress: Double
    let value: String
    let caption: String

    var body: some View {
        ZStack {
            Circle().stroke(Brand.accent.opacity(0.16), lineWidth: 10)
            Circle()
                .trim(from: 0, to: max(0.02, min(1, progress)))
                .stroke(Brand.accent, style: StrokeStyle(lineWidth: 10, lineCap: .round))
                .rotationEffect(.degrees(-90))
            VStack(spacing: 0) {
                Text(value).font(.title2.weight(.bold)).monospacedDigit()
                Text(caption).font(.caption).foregroundStyle(.secondary)
            }
        }
        .frame(width: 104, height: 104)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(value) \(caption)")
    }
}

/// A page in small: the paper, its ruling and the handwriting, drawn from the stored strokes.
struct PageThumbnail: View {
    let page: Page
    let template: PageTemplate
    /// The size of the sheet in page points (PLAN-1.0 C1).
    var size: (width: Double, height: Double) = (PageGeometry.width, PageGeometry.height)

    @Environment(AppModel.self) private var model
    @State private var strokes: [Stroke] = []
    @State private var paperImage: UIImage?

    var body: some View {
        ZStack {
            Color.white
            if page.customPaper != nil {
                // a template of her own: its picture, and a plain sheet until it is there, never the printed ruling it replaces (review C8)
                if let paperImage { Image(uiImage: paperImage).resizable().scaledToFit() }
            } else {
                PageBackground(template: template, logicalWidth: size.width)
            }
            Canvas { context, drawn in
                let scale = drawn.width / size.width
                for stroke in strokes where stroke.points.count > 1 {
                    var path = Path()
                    for (index, point) in stroke.points.enumerated() {
                        let location = CGPoint(x: point.x * scale, y: point.y * scale)
                        if index == 0 { path.move(to: location) } else { path.addLine(to: location) }
                    }
                    context.stroke(path, with: .color(Color(uiColor: StrokeConversion.color(hex: stroke.color))), lineWidth: max(0.7, stroke.width * scale))
                }
            }
            .allowsHitTesting(false)
        }
        .aspectRatio(size.width / size.height, contentMode: .fit)
        .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
        .shadow(color: .black.opacity(0.14), radius: 2, y: 1)
        .task(id: page.id) { strokes = (try? await model.store.strokes(pageID: page.id)) ?? [] }
        .task(id: ThumbnailPaperKey(paper: page.customPaper, assetRevision: model.assetRevision)) {
            guard let paper = page.customPaper else { paperImage = nil; return }
            if paper.isPDF {
                paperImage = PDFPages.shared.image(assetID: paper.assetID, pageIndex: paper.pageIndex, width: 240)
            } else {
                let id = paper.assetID
                paperImage = await Task.detached { AssetFiles.image(for: id) }.value
            }
        }
    }
}

private struct ThumbnailPaperKey: Equatable {
    let paper: CustomPaper?
    let assetRevision: Int
}
