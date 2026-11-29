import JuNotesCore
import PencilKit
import SwiftUI

/// One tool picker for the whole app: it follows whichever page the Pencil last touched, and it is what carries the Pencil Pro's squeeze, double tap and hover.
/// Beside it stands the bar of favourite pens (PLAN-1.0 B1); choosing one there sets the tool of every open page and of the picker.
@MainActor
final class ToolPicker {
    static let shared = ToolPicker()
    private let picker = PKToolPicker()
    private let canvases = NSHashTable<PKCanvasView>.weakObjects()
    /// The pen of the bar that is in the hand; nil until one was chosen, then the system's tool stays as it is.
    private(set) var tool: PKInkingTool?
    /// The marker in the hand pulls its stroke straight (PLAN-1.0 B2).
    private(set) var straightMarker = false

    func add(_ canvas: PKCanvasView) {
        picker.addObserver(canvas)
        canvases.add(canvas)
        if let tool { canvas.tool = tool }
    }

    func activate(_ canvas: PKCanvasView) {
        canvas.becomeFirstResponder()
        picker.setVisible(true, forFirstResponder: canvas)
    }

    /// Takes the pen of the favourites bar into the hand.
    func use(_ pen: FavoritePen) {
        let ink: PKInkingTool.InkType
        switch pen.tool {
        case .marker: ink = .marker
        case .pencil: ink = .pencil
        default: ink = .pen
        }
        let tool = PKInkingTool(ink, color: StrokeConversion.color(hex: pen.color), width: CGFloat(pen.clamped.width))
        self.tool = tool
        straightMarker = pen.tool == .marker && pen.straight
        picker.selectedTool = tool
        for canvas in canvases.allObjects { canvas.tool = tool }
    }
}

/// The way the lasso reaches the drawing of a page (PLAN-1.0 B4): which strokes there are, lifting some out while they are dragged, and putting them back changed.
/// The drawing registers itself here; without one (the page is not shown) every call does nothing.
@MainActor
final class CanvasHandle {
    fileprivate weak var coordinator: PencilCanvas.Coordinator?

    /// Every stroke on the page, with the id it has in the sync.
    func strokes() -> [Stroke] { coordinator?.currentStrokes() ?? [] }

    func strokes(ids: Set<UUID>) -> [Stroke] { strokes().filter { ids.contains($0.id) } }

    /// Lifts the strokes off the page and gives a picture of them and where it belongs, so they can be dragged without the page being rewritten at every step.
    func lift(ids: Set<UUID>) -> (image: UIImage, rect: CGRect)? { coordinator?.beginEditing(ids) }

    /// Puts the page together again: the strokes with these ids are gone (deleted in the sync), the new ones are saved. Returns the ids of the new ones. With nothing
    /// to remove and nothing to add the lifted strokes just come back.
    @discardableResult
    func finish(removing ids: Set<UUID>, adding strokes: [Stroke]) -> [UUID] { coordinator?.finishEditing(removing: ids, adding: strokes) ?? [] }
}

/// A page's drawing. The Pencil draws, a finger scrolls. Every stroke is saved the moment it is made.
struct PencilCanvas: UIViewRepresentable {
    let pageID: UUID
    let notebookID: UUID
    /// Drawing pages are read for text so they can be found; a scan keeps the text of the scan itself.
    let indexDrawing: Bool
    let logicalSize: CGSize
    let displayWidth: CGFloat
    let initialStrokes: [Stroke]
    let store: SQLiteStore
    let onStrokeCount: (Int) -> Void
    let onNearBottom: () -> Void
    let onStoreFailure: () -> Void
    let onChanged: () -> Void
    var handle: CanvasHandle?

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeUIView(context: Context) -> PKCanvasView {
        let canvas = PKCanvasView()
        canvas.backgroundColor = .clear
        canvas.isOpaque = false
        // The paper stays white and the ink dark, in dark mode too.
        canvas.overrideUserInterfaceStyle = .light
        canvas.drawingPolicy = .pencilOnly
        canvas.isScrollEnabled = false
        canvas.contentSize = logicalSize
        canvas.minimumZoomScale = 0.05
        canvas.maximumZoomScale = 8
        canvas.delegate = context.coordinator
        context.coordinator.attach(canvas, strokes: initialStrokes)
        handle?.coordinator = context.coordinator
        applyScale(canvas)
        return canvas
    }

    func updateUIView(_ canvas: PKCanvasView, context: Context) {
        context.coordinator.parent = self
        applyScale(canvas)
    }

    private func applyScale(_ canvas: PKCanvasView) {
        let scale = displayWidth / logicalSize.width
        if abs(canvas.zoomScale - scale) > 0.0001 { canvas.zoomScale = scale }
    }

    @MainActor
    final class Coordinator: NSObject, PKCanvasViewDelegate {
        var parent: PencilCanvas
        private var known: [String: UUID] = [:]
        private var writes: Task<Void, Never>?
        private var counter = 0
        private var loading = false
        private var replacing = false
        private weak var canvas: PKCanvasView?
        /// While the lasso drags strokes, they are not on the canvas: these are the lifted strokes, and the whole drawing as it was when they were lifted. Every way out
        /// (the edit is written, the drag is cancelled, the selection goes away, anything else changes the page) puts them back first, so nothing stays off the page.
        private var suspended = false
        private var lifted: [PKStroke] = []
        private var heldOriginals: [PKStroke] = []
        private var heldRest: [String] = []
        private var idleTask: Task<Void, Never>?

        init(parent: PencilCanvas) { self.parent = parent }

        func attach(_ canvas: PKCanvasView, strokes: [Stroke]) {
            self.canvas = canvas
            loading = true
            var converted: [PKStroke] = []
            for stroke in strokes {
                counter += 1
                let pk = StrokeConversion.pkStroke(from: stroke, creationDate: Date(timeIntervalSince1970: 1_000_000_000 + Double(counter)))
                known[StrokeConversion.fingerprint(pk)] = stroke.id
                converted.append(pk)
            }
            canvas.drawing = PKDrawing(strokes: Self.markersBehind(converted))
            loading = false
            ToolPicker.shared.add(canvas)
            let count = strokes.count
            let report = parent.onStrokeCount
            Task { @MainActor in report(count) }
        }

        nonisolated func canvasViewDidBeginUsingTool(_ canvasView: PKCanvasView) {
            MainActor.assumeIsolated { ToolPicker.shared.activate(canvasView) }
        }

        nonisolated func canvasViewDrawingDidChange(_ canvasView: PKCanvasView) {
            MainActor.assumeIsolated { drawingChanged(canvasView) }
        }

        // MARK: The lasso (PLAN-1.0 B4)

        private var allStrokes: [PKStroke] { (canvas?.drawing.strokes ?? []) + (suspended ? lifted : []) }

        func currentStrokes() -> [Stroke] {
            allStrokes.compactMap { pk in
                guard let id = known[StrokeConversion.fingerprint(pk)] else { return nil }
                var stroke = StrokeConversion.stroke(from: pk)
                stroke.id = id
                return stroke
            }
        }

        func beginEditing(_ ids: Set<UUID>) -> (image: UIImage, rect: CGRect)? {
            guard let canvas, !suspended else { return nil }
            let all = canvas.drawing.strokes
            var chosen: [PKStroke] = []
            var rest: [PKStroke] = []
            for pk in all {
                if known[StrokeConversion.fingerprint(pk)].map(ids.contains) ?? false { chosen.append(pk) } else { rest.append(pk) }
            }
            guard !chosen.isEmpty else { return nil }
            let rect = chosen.map(\.renderBounds).reduce(CGRect.null) { $0.union($1) }.insetBy(dx: -2, dy: -2)
            var image = UIImage()
            UITraitCollection(userInterfaceStyle: .light).performAsCurrent {
                image = PKDrawing(strokes: chosen).image(from: rect, scale: canvas.traitCollection.displayScale)
            }
            heldOriginals = all
            heldRest = rest.map { StrokeConversion.fingerprint($0) }
            lifted = chosen
            suspended = true
            replaceDrawing(rest)
            return (image, rect)
        }

        /// The whole drawing with the lifted strokes back in it, and the lasso no longer holding them. When nothing else changed meanwhile it is the drawing exactly as it
        /// was (same order); when something did (she wrote, an undo), it is what is on the page now plus the lifted strokes.
        private func takeBackLifted() -> [PKStroke] {
            let now = canvas?.drawing.strokes ?? []
            let back = now.map { StrokeConversion.fingerprint($0) } == heldRest ? heldOriginals : Self.markersBehind(now + lifted)
            suspended = false
            lifted = []
            heldOriginals = []
            heldRest = []
            return back
        }

        /// Ends a lift without an edit: the strokes come back where they were.
        private func endSuspension() {
            guard suspended else { return }
            replaceDrawing(takeBackLifted())
        }

        func finishEditing(removing ids: Set<UUID>, adding strokes: [Stroke]) -> [UUID] {
            guard let canvas else { return [] }
            let originals = suspended ? takeBackLifted() : canvas.drawing.strokes
            var kept: [PKStroke] = []
            for pk in originals {
                let key = StrokeConversion.fingerprint(pk)
                if let id = known[key], ids.contains(id) { known[key] = nil } else { kept.append(pk) }
            }
            var created: [PKStroke] = []
            for stroke in strokes {
                // the same whole-second dates as `attach`, so the fingerprint of the stroke read back from the canvas is the one remembered here
                counter += 1
                let pk = StrokeConversion.pkStroke(from: stroke, creationDate: Date(timeIntervalSince1970: 1_000_000_000 + Double(counter)))
                known[StrokeConversion.fingerprint(pk)] = stroke.id
                created.append(pk)
            }
            replaceDrawing(Self.markersBehind(kept + created))

            if !ids.isEmpty || !strokes.isEmpty {
                // saved by hand, because the drawing was set under `replacing`: one chain with the other writes, the new strokes before the old ones are deleted,
                // so a failure in between leaves a stroke twice rather than not at all
                let pageID = parent.pageID
                let store = parent.store
                let failed = parent.onStoreFailure
                let changed = parent.onChanged
                let previous = writes
                writes = Task {
                    await previous?.value
                    do {
                        for stroke in strokes { try await store.put(stroke, on: pageID) }
                        for id in ids { try await store.remove(Stroke(id: id, points: []), on: pageID) }
                        await MainActor.run { changed() }
                    } catch {
                        await MainActor.run { failed() }
                    }
                }
                parent.onStrokeCount(canvas.drawing.strokes.count)
                // written in the zoom window or by the lasso: searchable like any other writing, and writing near the foot adds the next page
                scheduleIndexing(canvas)
                if let lowest = created.map(\.renderBounds.maxY).max(),
                   AutoPages.needsNewPage(writingAtY: Double(lowest), pageHeight: Double(parent.logicalSize.height), isLastPage: true) {
                    parent.onNearBottom()
                }
            }
            return strokes.map(\.id)
        }

        /// Sets the drawing from the app (not from the Pencil); this change itself is not saved, whoever calls it saves what it means.
        private func replaceDrawing(_ strokes: [PKStroke]) {
            guard let canvas else { return }
            replacing = true
            canvas.drawing = PKDrawing(strokes: strokes)
            replacing = false
        }

        /// Highlighter strokes lie behind everything else (PLAN-1.0 B2); the order inside each group stays.
        static func markersBehind(_ strokes: [PKStroke]) -> [PKStroke] {
            StraightHighlighter.behindTheWriting(strokes) { $0.ink.inkType == .marker }
        }

        /// What a stroke that was just made turns into, if anything: a marker stroke pulled straight (when the marker of the bar is straight), or, when the pen rested
        /// at the end of a stroke, the clean shape it was meant to be (PLAN-1.0 B2, B3). nil leaves it as she drew it.
        private func refined(_ stroke: PKStroke) -> PKStroke? {
            let model = StrokeConversion.stroke(from: stroke)
            if model.tool == .marker {
                guard ToolPicker.shared.straightMarker else { return nil }
                return StrokeConversion.pkStroke(from: StraightHighlighter.straightened(model), creationDate: stroke.path.creationDate)
            }
            guard model.tool != .eraser, let held = HoldAtEnd.trimmed(model.points), let shape = ShapeRecognizer.recognize(held.map { Vec($0.x, $0.y) }) else { return nil }
            let points = shape.densePath().enumerated().map { StrokePoint(x: $1.x, y: $1.y, time: Double($0) * 0.004) }
            return StrokeConversion.pkStroke(from: Stroke(tool: model.tool, color: model.color, width: model.width, points: points), creationDate: stroke.path.creationDate)
        }

        /// The strokes of the drawing with the new ones refined; nil when nothing changed.
        private func refinedStrokes(_ strokes: [PKStroke]) -> [PKStroke]? {
            var result = strokes
            var changed = false
            var newMarker = false
            for index in strokes.indices where known[StrokeConversion.fingerprint(strokes[index])] == nil {
                if strokes[index].ink.inkType == .marker { newMarker = true }
                if let replacement = refined(strokes[index]) {
                    result[index] = replacement
                    changed = true
                }
            }
            guard changed || newMarker else { return nil }
            return Self.markersBehind(result)
        }

        private func drawingChanged(_ canvas: PKCanvasView) {
            guard !loading, !replacing else { return }
            // The page changed while the lasso held strokes off it (an undo, say): they go back first, else they would be taken for deleted. Nothing is dropped.
            endSuspension()
            var strokes = canvas.drawing.strokes
            if let better = refinedStrokes(strokes) {
                // set the refined drawing in place of the one she drew; the replaced stroke was never saved, the new one is saved as any other
                replaceDrawing(better)
                strokes = better
            }
            var seen = Set<String>()
            var added: [(stroke: Stroke, lowest: CGFloat)] = []
            for pk in strokes {
                let fingerprint = StrokeConversion.fingerprint(pk)
                seen.insert(fingerprint)
                if known[fingerprint] == nil {
                    let stroke = StrokeConversion.stroke(from: pk)
                    known[fingerprint] = stroke.id
                    added.append((stroke, pk.renderBounds.maxY))
                }
            }
            let removed = known.filter { !seen.contains($0.key) }
            for key in removed.keys { known[key] = nil }

            let pageID = parent.pageID
            let store = parent.store
            let failed = parent.onStoreFailure
            let changed = parent.onChanged
            let additions = added.map(\.stroke)
            let deletions = Array(removed.values)
            if !additions.isEmpty || !deletions.isEmpty {
                // One chain, so a stroke drawn and undone at once is never deleted before it was saved.
                let previous = writes
                writes = Task {
                    await previous?.value
                    do {
                        for stroke in additions { try await store.put(stroke, on: pageID) }
                        for id in deletions { try await store.remove(Stroke(id: id, points: []), on: pageID) }
                        await MainActor.run { changed() }
                    } catch {
                        await MainActor.run { failed() }
                    }
                }
            }

            parent.onStrokeCount(strokes.count)
            scheduleIndexing(canvas)
            if let lowest = added.map(\.lowest).max(), AutoPages.needsNewPage(writingAtY: Double(lowest), pageHeight: Double(parent.logicalSize.height), isLastPage: true) {
                parent.onNearBottom()
            }
        }

        /// A few seconds after she stops writing, the page is read for text, so what she wrote can be searched.
        private func scheduleIndexing(_ canvas: PKCanvasView) {
            guard parent.indexDrawing else { return }
            idleTask?.cancel()
            let pageID = parent.pageID
            let notebookID = parent.notebookID
            let store = parent.store
            let size = parent.logicalSize
            idleTask = Task { [weak canvas] in
                try? await Task.sleep(for: .seconds(6))
                guard !Task.isCancelled, let canvas else { return }
                let drawing = canvas.drawing
                var text = ""
                if !drawing.strokes.isEmpty {
                    var ink = UIImage()
                    UITraitCollection(userInterfaceStyle: .light).performAsCurrent { ink = drawing.image(from: CGRect(origin: .zero, size: size), scale: 1.5) }
                    // Text recognition wants dark ink on white, not on transparent.
                    let flat = UIGraphicsImageRenderer(size: ink.size).image { context in
                        UIColor.white.setFill()
                        context.fill(CGRect(origin: .zero, size: ink.size))
                        ink.draw(at: .zero)
                    }
                    text = await TextRecognition.recognize(flat)
                }
                try? await store.index(pageID: pageID, notebookID: notebookID, text: text)
            }
        }
    }
}
