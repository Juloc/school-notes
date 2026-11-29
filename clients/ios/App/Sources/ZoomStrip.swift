import JuNotesCore
import PencilKit
import SwiftUI

/// The zoom window (PLAN-1.0 B5): a strip at the foot of the notebook shows a small part of the page enlarged, and she writes in the strip. What she writes goes onto the
/// page small, as if written there, and the frame on the page moves on with the pen and jumps to the next line at the end of the line.
struct ZoomStrip: View {
    let pageID: UUID
    let pageSize: CGSize

    static let magnification = 3.5
    static let height: CGFloat = 150

    @Environment(AppModel.self) private var model
    /// Counts up when the strip has to be drawn again (a stroke came in, the frame moved).
    @State private var revision = 0

    var body: some View {
        GeometryReader { geometry in
            let frame = currentFrame(stripWidth: geometry.size.width)
            let mapping = ZoomMapping(frame: frame, magnification: Self.magnification)
            ZStack(alignment: .topTrailing) {
                ZoomCanvas(
                    strokes: (model.canvasHandles[pageID]?.strokes() ?? []).filter(mapping.shows).map(mapping.toStrip),
                    revision: revision,
                    frameKey: "\(frame.x),\(frame.y)",
                    tool: ToolPicker.shared.tool,
                    magnification: Self.magnification,
                    onWritten: { written in write(written, mapping: mapping, stripWidth: geometry.size.width) }
                )
                HStack(spacing: 10) {
                    Button { step(by: -0.8, stripWidth: geometry.size.width) } label: { Image(systemName: "chevron.left") }.accessibilityLabel("Zurück")
                    Button { step(by: 0.8, stripWidth: geometry.size.width) } label: { Image(systemName: "chevron.right") }.accessibilityLabel("Weiter")
                    Button { model.zoomOn = false } label: { Image(systemName: "xmark.circle.fill") }.accessibilityLabel("Zoom-Fenster schließen")
                }
                .font(.title3)
                .padding(8)
                .background(.regularMaterial, in: Capsule())
                .padding(8)
            }
            .background(Color.white)
        }
        .frame(height: Self.height)
        .overlay(alignment: .top) { Divider() }
        .onAppear { startIfNeeded() }
        .onChange(of: pageID) { model.zoomFrame = nil; startIfNeeded() }
    }

    private func size(stripWidth: CGFloat) -> (width: Double, height: Double) {
        ZoomWindow.frame(forStripWidth: Double(stripWidth), stripHeight: Double(Self.height), magnification: Self.magnification)
    }

    private func currentFrame(stripWidth: CGFloat) -> ZoomWindow {
        let size = size(stripWidth: stripWidth)
        if let frame = model.zoomFrame { return ZoomWindow(x: frame.x, y: frame.y, width: size.width, height: size.height) }
        return ZoomWindow(x: 0, y: 80, width: size.width, height: size.height)
    }

    /// The frame starts at the beginning of the last line she wrote, or at the top of the page.
    private func startIfNeeded() {
        model.zoomPageID = pageID
        guard model.zoomFrame == nil else { return }
        let lowest = (model.canvasHandles[pageID]?.strokes() ?? []).flatMap(\.points).map(\.y).max() ?? 110
        model.zoomFrame = ZoomWindow(x: 0, y: max(0, lowest - 40), width: 100, height: 40)
        revision += 1
    }

    private func step(by share: Double, stripWidth: CGFloat) {
        let frame = currentFrame(stripWidth: stripWidth)
        var next = frame
        next.x = min(max(0, frame.x + frame.width * share), max(0, Double(pageSize.width) - frame.width))
        model.zoomFrame = next
        revision += 1
    }

    /// Strokes written in the strip go onto the page, and the frame follows the pen.
    private func write(_ written: [Stroke], mapping: ZoomMapping, stripWidth: CGFloat) {
        guard let handle = model.canvasHandles[pageID] else { return }
        let onPage = written.map { stroke -> Stroke in
            var copy = mapping.toPage(stroke)
            copy.id = UUID()
            return copy
        }
        handle.finish(removing: [], adding: onPage)
        if let pen = onPage.last?.points.last {
            model.zoomFrame = mapping.frame.following(penX: pen.x, penY: pen.y, pageWidth: Double(pageSize.width), pageHeight: Double(pageSize.height))
        }
        revision += 1
    }
}

/// The strip's own canvas. It shows the strokes of the page that lie in the frame, enlarged, and reports what is written on it; the strokes it reports are taken off it
/// again and the strip is drawn anew from the page.
struct ZoomCanvas: UIViewRepresentable {
    let strokes: [Stroke]
    let revision: Int
    let frameKey: String
    let tool: PKInkingTool?
    let magnification: Double
    let onWritten: ([Stroke]) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeUIView(context: Context) -> PKCanvasView {
        let canvas = PKCanvasView()
        canvas.backgroundColor = .clear
        canvas.isOpaque = false
        canvas.overrideUserInterfaceStyle = .light
        canvas.drawingPolicy = .pencilOnly
        canvas.isScrollEnabled = false
        canvas.delegate = context.coordinator
        context.coordinator.canvas = canvas
        context.coordinator.load(strokes)
        context.coordinator.lastKey = "\(revision)|\(frameKey)"
        applyTool(canvas)
        return canvas
    }

    func updateUIView(_ canvas: PKCanvasView, context: Context) {
        context.coordinator.parent = self
        applyTool(canvas)
        let key = "\(revision)|\(frameKey)"
        if key != context.coordinator.lastKey {
            context.coordinator.lastKey = key
            context.coordinator.load(strokes)
        }
    }

    /// The pen of the bar, with the thickness the strip multiplies, so the ink looks as thick next to the enlarged page as it will be on the page.
    private func applyTool(_ canvas: PKCanvasView) {
        guard let tool else {
            canvas.tool = PKInkingTool(.pen, color: .black, width: 2.5 * magnification)
            return
        }
        canvas.tool = PKInkingTool(tool.inkType, color: tool.color, width: tool.width * magnification)
    }

    @MainActor
    final class Coordinator: NSObject, PKCanvasViewDelegate {
        var parent: ZoomCanvas
        weak var canvas: PKCanvasView?
        var lastKey = ""
        private var loading = false
        private var shown = Set<String>()

        init(parent: ZoomCanvas) { self.parent = parent }

        func load(_ strokes: [Stroke]) {
            guard let canvas else { return }
            loading = true
            var converted: [PKStroke] = []
            for (index, stroke) in strokes.enumerated() {
                converted.append(StrokeConversion.pkStroke(from: stroke, creationDate: Date(timeIntervalSince1970: 1_000_000_000 + Double(index))))
            }
            canvas.drawing = PKDrawing(strokes: converted)
            shown = Set(converted.map { StrokeConversion.fingerprint($0) })
            loading = false
        }

        nonisolated func canvasViewDrawingDidChange(_ canvasView: PKCanvasView) {
            MainActor.assumeIsolated { changed(canvasView) }
        }

        private func changed(_ canvas: PKCanvasView) {
            guard !loading else { return }
            let fresh = canvas.drawing.strokes.filter { !shown.contains(StrokeConversion.fingerprint($0)) }
            guard !fresh.isEmpty else { return }
            for stroke in fresh { shown.insert(StrokeConversion.fingerprint(stroke)) }
            let written = fresh.map { StrokeConversion.stroke(from: $0) }
            let report = parent.onWritten
            // after this change has finished: the page changes, and the strip is drawn again from it
            Task { @MainActor in report(written) }
        }
    }
}
