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
    /// Strokes written in the strip that could not go onto the page yet, because its drawing was not ready. They stay in the strip and go onto the page as soon as it
    /// is; never dropped (rule 6).
    @State private var pending: [Stroke] = []
    @State private var pendingPageID: UUID?

    var body: some View {
        GeometryReader { geometry in
            let frame = currentFrame(stripWidth: geometry.size.width)
            let mapping = ZoomMapping(frame: frame, magnification: Self.magnification)
            ZStack(alignment: .topTrailing) {
                ZoomCanvas(
                    strokes: shownStrokes().filter(mapping.shows).map(mapping.toStrip),
                    revision: revision,
                    frameKey: "\(frame.x),\(frame.y)",
                    // the pen of the bar, read from the model so the strip changes with it
                    pen: model.favoritePens.current,
                    magnification: Self.magnification,
                    onWritten: { written in write(written, mapping: mapping) }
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
            .onAppear { startIfNeeded(stripWidth: geometry.size.width) }
            .onChange(of: pageID) {
                flushPending()
                model.zoomFrame = nil
                startIfNeeded(stripWidth: geometry.size.width)
            }
            .onChange(of: geometry.size.width) { _, width in fitFrame(stripWidth: width) }
        }
        .frame(height: Self.height)
        .overlay(alignment: .top) { Divider() }
        .task(id: pending.count) { await applyPendingWhenReady() }
        .onDisappear { flushPending() }
    }

    /// The strokes of the page, and what is still waiting to go onto it.
    private func shownStrokes() -> [Stroke] {
        (model.canvasHandles[pageID]?.strokes() ?? []) + (pendingPageID == pageID ? pending : [])
    }

    private func size(stripWidth: CGFloat) -> (width: Double, height: Double) {
        ZoomWindow.frame(forStripWidth: Double(stripWidth), stripHeight: Double(Self.height), magnification: Self.magnification)
    }

    private func currentFrame(stripWidth: CGFloat) -> ZoomWindow {
        let size = size(stripWidth: stripWidth)
        if let frame = model.zoomFrame { return ZoomWindow(x: frame.x, y: frame.y, width: size.width, height: size.height) }
        return ZoomWindow(x: 0, y: 80, width: size.width, height: size.height)
    }

    /// The frame starts at the beginning of the last line she wrote, or at the top of the page, with the size the strip shows, so the frame on the page is right
    /// from the start.
    private func startIfNeeded(stripWidth: CGFloat) {
        model.zoomPageID = pageID
        guard model.zoomFrame == nil else {
            fitFrame(stripWidth: stripWidth)
            return
        }
        let size = size(stripWidth: stripWidth)
        let lowest = shownStrokes().flatMap(\.points).map(\.y).max() ?? 110
        let y = min(max(0, lowest - size.height * 0.6), max(0, Double(pageSize.height) - size.height))
        model.zoomFrame = ZoomWindow(x: 0, y: y, width: size.width, height: size.height)
        revision += 1
    }

    /// The strip changed its width (the iPad turned): the frame keeps its place and takes the new size.
    private func fitFrame(stripWidth: CGFloat) {
        guard let frame = model.zoomFrame else { return }
        let size = size(stripWidth: stripWidth)
        guard abs(frame.width - size.width) > 0.5 || abs(frame.height - size.height) > 0.5 else { return }
        model.zoomFrame = ZoomWindow(x: min(frame.x, max(0, Double(pageSize.width) - size.width)), y: min(frame.y, max(0, Double(pageSize.height) - size.height)),
                                     width: size.width, height: size.height)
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
    private func write(_ written: [Stroke], mapping: ZoomMapping) {
        let onPage = written.map { stroke -> Stroke in
            var copy = mapping.toPage(stroke)
            copy.id = UUID()
            return copy
        }
        if let handle = model.canvasHandles[pageID], handle.isReady {
            handle.finish(removing: [], adding: onPage)
        } else {
            if pendingPageID != pageID { flushPending() }
            pendingPageID = pageID
            pending += onPage
        }
        if let pen = onPage.last?.points.last {
            model.zoomFrame = mapping.frame.following(penX: pen.x, penY: pen.y, pageWidth: Double(pageSize.width), pageHeight: Double(pageSize.height))
        }
        revision += 1
    }

    /// Waits for the page's drawing and then puts the waiting strokes on it.
    private func applyPendingWhenReady() async {
        while !pending.isEmpty, !Task.isCancelled {
            if let page = pendingPageID, let handle = model.canvasHandles[page], handle.isReady {
                handle.finish(removing: [], adding: pending)
                pending = []
                pendingPageID = nil
                revision += 1
                return
            }
            try? await Task.sleep(for: .milliseconds(300))
        }
    }

    /// The strip goes away or moves to another page while strokes still wait: onto the page if it is there, else straight into the database (the page reads them
    /// when it opens).
    private func flushPending() {
        guard !pending.isEmpty, let page = pendingPageID else { return }
        let strokes = pending
        pending = []
        pendingPageID = nil
        if let handle = model.canvasHandles[page], handle.isReady {
            handle.finish(removing: [], adding: strokes)
            return
        }
        let store = model.store
        Task { await model.write { for stroke in strokes { try await store.put(stroke, on: page) } } }
    }
}

/// The strip's own canvas. It shows the strokes of the page that lie in the frame, enlarged, and reports what is written on it; the strokes it reports are taken off it
/// again and the strip is drawn anew from the page.
struct ZoomCanvas: UIViewRepresentable {
    let strokes: [Stroke]
    let revision: Int
    let frameKey: String
    let pen: FavoritePen?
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
        guard let pen else {
            canvas.tool = PKInkingTool(.pen, color: .black, width: 2.5 * magnification)
            return
        }
        canvas.tool = ToolPicker.inkingTool(for: pen, magnified: magnification)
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
