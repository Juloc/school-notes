import JuNotesCore
import PencilKit
import SwiftUI

/// One tool picker for the whole app: it follows whichever page the Pencil last touched, and it is what carries the Pencil Pro's squeeze, double tap and hover.
/// Beside it stands the bar of favourite pens (PLAN-1.0 B1); choosing one there sets the tool of every open page and of the picker.
@MainActor
final class ToolPicker {
    static let shared = ToolPicker()
    /// The tools of the system's tool box without its lasso: the selection is our own (PLAN-1.0 B4), and two lassos side by side only confuse. The eraser is the one
    /// that takes whole strokes, the way the sync keeps them (a stroke is added or deleted, never cut).
    private let picker = PKToolPicker(toolItems: [
        PKToolPickerInkingItem(type: .pen),
        PKToolPickerInkingItem(type: .monoline),
        PKToolPickerInkingItem(type: .fountainPen),
        PKToolPickerInkingItem(type: .marker),
        PKToolPickerInkingItem(type: .watercolor),
        PKToolPickerInkingItem(type: .crayon),
        PKToolPickerInkingItem(type: .pencil),
        PKToolPickerEraserItem(type: .vector),
        PKToolPickerRulerItem(),
    ])
    private let canvases = NSHashTable<PKCanvasView>.weakObjects()
    /// The pen of the bar that is in the hand; nil until one was chosen, then the system's tool stays as it is.
    private(set) var tool: PKInkingTool?
    /// The marker of the bar pulls its stroke straight (PLAN-1.0 B2).
    private(set) var straightMarker = false

    /// A drawn stroke becomes a clean shape when the pen rests at its end (PLAN-1.0 B3); a setting, on unless she turned it off.
    static let snapShapesKey = "snapShapes"
    var snapsShapes: Bool { UserDefaults.standard.object(forKey: Self.snapShapesKey) as? Bool ?? true }

    /// A new page takes the tool that is in the hand now, also one chosen in the system's tool box (an eraser, say), not the pen of the bar.
    func add(_ canvas: PKCanvasView) {
        picker.addObserver(canvas)
        canvases.add(canvas)
        canvas.tool = picker.selectedTool
    }

    /// Whether a stroke made with this tool is pulled straight: it is the straight marker of the bar (same ink and colour), not a marker chosen in the system's tool box.
    func pullsStraight(_ tool: PKTool) -> Bool {
        guard straightMarker, let ink = tool as? PKInkingTool, ink.inkType == .marker, let bar = self.tool, bar.inkType == .marker else { return false }
        return StrokeConversion.hex(ink.color) == StrokeConversion.hex(bar.color)
    }

    func activate(_ canvas: PKCanvasView) {
        canvas.becomeFirstResponder()
        picker.setVisible(true, forFirstResponder: canvas)
    }

    /// The PencilKit tool of a pen of the bar, `magnified` times as thick (for the zoom window).
    static func inkingTool(for pen: FavoritePen, magnified: Double = 1) -> PKInkingTool {
        let ink: PKInkingTool.InkType
        switch pen.tool {
        case .marker: ink = .marker
        case .pencil: ink = .pencil
        default: ink = .pen
        }
        return PKInkingTool(ink, color: StrokeConversion.color(hex: pen.color), width: CGFloat(pen.clamped.width * magnified))
    }

    /// Takes the pen of the favourites bar into the hand.
    func use(_ pen: FavoritePen) {
        let tool = Self.inkingTool(for: pen)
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

    /// The page's drawing is on the screen and can take strokes; until then `finish` does nothing.
    var isReady: Bool { coordinator != nil }

    /// Every stroke on the page, with the id it has in the sync.
    func strokes() -> [Stroke] { coordinator?.currentStrokes() ?? [] }

    func strokes(ids: Set<UUID>) -> [Stroke] { strokes().filter { ids.contains($0.id) } }

    /// A picture of these strokes on white, tight around them, for a side of a flashcard (PLAN-1.0 D1); nil when there are none.
    func snapshot(ids: Set<UUID>) -> UIImage? { coordinator?.snapshot(ids) }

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
    /// The Pencil began a stroke here: this is the page she is on (review C5).
    var onBegan: () -> Void = {}
    /// A tap with a finger, at a point given as a share of the page's width and height (0 to 1). The Pencil never reaches it, so a
    /// link of a PDF answers a finger and the Pencil writes over it (review C6).
    var onFingerTap: ((CGPoint) -> Void)?
    /// A notebook somebody shared with her only for reading (PLAN-1.0 H1): the Pencil draws nothing; a finger still scrolls and taps links.
    var readOnly = false

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeUIView(context: Context) -> PKCanvasView {
        let canvas = PKCanvasView()
        canvas.backgroundColor = .clear
        canvas.isOpaque = false
        // The paper stays white and the ink dark, in dark mode too.
        canvas.overrideUserInterfaceStyle = .light
        canvas.drawingPolicy = .pencilOnly
        canvas.drawingGestureRecognizer.isEnabled = !readOnly
        canvas.isScrollEnabled = false
        canvas.contentSize = logicalSize
        context.coordinator.lastLogicalSize = logicalSize
        canvas.minimumZoomScale = 0.05
        canvas.maximumZoomScale = 8
        canvas.delegate = context.coordinator
        let tap = UITapGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.fingerTapped(_:)))
        tap.allowedTouchTypes = [NSNumber(value: UITouch.TouchType.direct.rawValue)]
        tap.cancelsTouchesInView = false
        canvas.addGestureRecognizer(tap)
        context.coordinator.attach(canvas, strokes: initialStrokes)
        handle?.coordinator = context.coordinator
        applyScale(canvas)
        return canvas
    }

    func updateUIView(_ canvas: PKCanvasView, context: Context) {
        context.coordinator.parent = self
        // the page may have changed its size or turning (PLAN-1.0 C1); the drawing area follows before the scale (review C7)
        // contentSize is in zoomed points: only when the logical size changes it is set again, at zoom 1 like in makeUIView, and the scale is applied after
        if context.coordinator.lastLogicalSize != logicalSize {
            context.coordinator.lastLogicalSize = logicalSize
            canvas.zoomScale = 1
            canvas.contentSize = logicalSize
        }
        canvas.drawingGestureRecognizer.isEnabled = !readOnly
        applyScale(canvas)
    }

    private func applyScale(_ canvas: PKCanvasView) {
        let scale = displayWidth / logicalSize.width
        if abs(canvas.zoomScale - scale) > 0.0001 { canvas.zoomScale = scale }
    }

    @MainActor
    final class Coordinator: NSObject, PKCanvasViewDelegate {
        var parent: PencilCanvas
        /// The logical size the drawing area was last set to (review C7).
        var lastLogicalSize: CGSize?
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
            MainActor.assumeIsolated {
                ToolPicker.shared.activate(canvasView)
                parent.onBegan()
            }
        }

        @objc func fingerTapped(_ recognizer: UITapGestureRecognizer) {
            guard recognizer.state == .ended, let canvas, let onTap = parent.onFingerTap, canvas.bounds.width > 0, canvas.bounds.height > 0 else { return }
            let point = recognizer.location(in: canvas)
            onTap(CGPoint(x: (point.x - canvas.bounds.minX) / canvas.bounds.width, y: (point.y - canvas.bounds.minY) / canvas.bounds.height))
        }

        nonisolated func canvasViewDrawingDidChange(_ canvasView: PKCanvasView) {
            MainActor.assumeIsolated { drawingChanged(canvasView) }
        }

        // MARK: The lasso (PLAN-1.0 B4)

        private var allStrokes: [PKStroke] { (canvas?.drawing.strokes ?? []) + (suspended ? lifted : []) }

        /// The strokes the lasso and the zoom window can use. A stroke with a mask (partly erased by a pixel eraser) is left out: the stored format has no mask, so a
        /// lasso edit would bring back the erased part.
        func currentStrokes() -> [Stroke] {
            allStrokes.compactMap { pk in
                guard pk.mask == nil, let id = known[StrokeConversion.fingerprint(pk)] else { return nil }
                var stroke = StrokeConversion.stroke(from: pk)
                stroke.id = id
                return stroke
            }
        }

        func snapshot(_ ids: Set<UUID>) -> UIImage? {
            guard let canvas else { return nil }
            let chosen = allStrokes.filter { known[StrokeConversion.fingerprint($0)].map(ids.contains) ?? false }
            guard !chosen.isEmpty else { return nil }
            let rect = chosen.map(\.renderBounds).reduce(CGRect.null) { $0.union($1) }.insetBy(dx: -10, dy: -10)
            let scale: CGFloat = rect.width > 1200 ? 1 : 2
            var ink = UIImage()
            UITraitCollection(userInterfaceStyle: .light).performAsCurrent {
                ink = PKDrawing(strokes: chosen).image(from: rect, scale: scale)
            }
            _ = canvas
            return UIGraphicsImageRenderer(size: rect.size).image { context in
                UIColor.white.setFill()
                context.fill(CGRect(origin: .zero, size: rect.size))
                ink.draw(at: .zero)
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
        /// PencilKit's undo knows nothing of such a change, so an undo afterwards could take away the wrong stroke, and whatever it does is synced at once. So the
        /// steps to undo end here: after a straightened marker, a clean shape, a lasso edit or writing in the zoom window there is nothing to undo (the eraser and the
        /// lasso's own "Rückgängig" after deleting still help).
        private func replaceDrawing(_ strokes: [PKStroke]) {
            guard let canvas else { return }
            replacing = true
            canvas.drawing = PKDrawing(strokes: strokes)
            replacing = false
            // A turn later, so a step PencilKit still registers for the stroke that was just replaced is cleared too, and never in the middle of an undo or redo.
            Task { @MainActor [weak canvas] in
                guard let undo = canvas?.undoManager, !undo.isUndoing, !undo.isRedoing else { return }
                undo.removeAllActions()
            }
        }

        /// Highlighter strokes lie behind everything else (PLAN-1.0 B2); the order inside each group stays.
        static func markersBehind(_ strokes: [PKStroke]) -> [PKStroke] {
            StraightHighlighter.behindTheWriting(strokes) { $0.ink.inkType == .marker }
        }

        /// What a stroke that was just made turns into, if anything: a marker stroke pulled straight (when the tool in the hand is the straight marker of the bar), or, when
        /// the pen rested at the end of a stroke, the clean shape it was meant to be (PLAN-1.0 B2, B3). nil leaves it as she drew it.
        private func refined(_ stroke: PKStroke, tool: PKTool) -> PKStroke? {
            // only what was drawn with the pen in the hand: never pieces an eraser left
            guard let ink = tool as? PKInkingTool, stroke.ink.inkType == ink.inkType else { return nil }
            let model = StrokeConversion.stroke(from: stroke)
            if model.tool == .marker {
                guard ToolPicker.shared.pullsStraight(ink) else { return nil }
                return StrokeConversion.pkStroke(from: StraightHighlighter.straightened(model), creationDate: stroke.path.creationDate)
            }
            guard ToolPicker.shared.snapsShapes, let held = HoldAtEnd.trimmed(model.points), let shape = ShapeRecognizer.recognize(held.map { Vec($0.x, $0.y) }) else { return nil }
            let points = shape.densePath().enumerated().map { StrokePoint(x: $1.x, y: $1.y, time: Double($0) * 0.004) }
            return StrokeConversion.pkStroke(from: Stroke(tool: model.tool, color: model.color, width: model.width, points: points), creationDate: stroke.path.creationDate)
        }

        /// The strokes of the drawing with the new one refined and markers behind the writing; nil when nothing would change.
        private func refinedStrokes(_ strokes: [PKStroke], tool: PKTool) -> [PKStroke]? {
            let keys = strokes.map { StrokeConversion.fingerprint($0) }
            let fresh = strokes.indices.filter { known[keys[$0]] == nil }
            guard !fresh.isEmpty else { return nil }
            var result = strokes
            // A stroke just drawn is one new stroke at the end, nothing gone, made a moment ago. Pieces of an erased stroke or a stroke an undo brought back look
            // different and stay as they are.
            let present = Set(keys)
            if fresh == [strokes.count - 1], known.keys.allSatisfy(present.contains), abs(strokes[fresh[0]].path.creationDate.timeIntervalSinceNow) < 60,
               let replacement = refined(strokes[fresh[0]], tool: tool) {
                result[fresh[0]] = replacement
            }
            let ordered = Self.markersBehind(result)
            // replaced only when something is different, so a page is not rewritten for nothing
            guard ordered.map({ StrokeConversion.fingerprint($0) }) != keys else { return nil }
            return ordered
        }

        private func drawingChanged(_ canvas: PKCanvasView) {
            guard !loading, !replacing else { return }
            // The page changed while the lasso held strokes off it (an undo, say): they go back first, else they would be taken for deleted. Nothing is dropped.
            endSuspension()
            var strokes = canvas.drawing.strokes
            if let better = refinedStrokes(strokes, tool: canvas.tool) {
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
            let changed = parent.onChanged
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
                // the text also goes into the page, to the server, so the web can search what she wrote
                if (try? await store.syncRecognizedText(pageID: pageID, text: text)) == true { await MainActor.run { changed() } }
            }
        }
    }
}
