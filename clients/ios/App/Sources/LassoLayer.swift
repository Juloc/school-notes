import JuNotesCore
import SwiftUI
import UIKit

/// What the lasso holds: strokes and objects, and the box around them in page points.
struct LassoSelection: Equatable {
    var strokeIDs: [UUID]
    var objectIDs: [UUID]
    var box: SelectionBox
}

/// The selection tool of our own (PLAN-1.0 B4). The selection of PencilKit is not open to apps, so this is a layer over the page: a loop drawn with a finger or the Pencil
/// selects strokes and objects; then they can be moved (drag inside), made larger or smaller (drag the corner), coloured, copied, straightened or deleted. A stroke is only
/// ever added or deleted in the sync, so an edited stroke is a new stroke and the old one is deleted; the page is rewritten once per edit, not at every step of a drag.
struct LassoLayer: View {
    let handle: CanvasHandle
    let objects: [PageObject]
    let displayWidth: CGFloat
    let logicalSize: CGSize

    @Environment(AppModel.self) private var model
    @State private var path: [CGPoint] = []
    @State private var selection: LassoSelection?
    @State private var lifted: (image: UIImage, rect: CGRect)?
    @State private var offset: CGSize = .zero
    @State private var factor: CGFloat = 1
    /// True while a finger or the Pencil is on the loop, the box or the handle. A gesture the system cancels (the app goes to the background, a system gesture, the
    /// scroll view takes over) never ends, it only resets these; then the lifted strokes are put back (see `gestureReset`).
    @GestureState private var looping = false
    @GestureState private var moving = false
    @GestureState private var scaling = false

    private static let colors = ["#1d1d1f", "#1d2a8f", "#c0262d", "#2e7d32", "#ef6c00", "#6a1b9a"]

    private var scale: CGFloat { displayWidth / logicalSize.width }

    var body: some View {
        ZStack(alignment: .topLeading) {
            Color.clear
                .contentShape(Rectangle())
                .gesture(loopGesture)
            if path.count > 1 {
                Path { drawn in
                    drawn.addLines(path)
                    drawn.closeSubpath()
                }
                .stroke(Brand.accent, style: StrokeStyle(lineWidth: 2, lineCap: .round, dash: [6, 4]))
                .allowsHitTesting(false)
            }
            if let selection { selectionView(selection) }
        }
        .overlay(alignment: .top) { if let selection { actions(selection) } }
        .onChange(of: looping || moving || scaling) { _, active in if !active { gestureReset() } }
        // turning the selection off, leaving the notebook: lifted strokes go back onto the page
        .onDisappear { putBack() }
    }

    /// Runs after a gesture is over, whether it ended or was cancelled. After an end, `onEnded` has already written the edit; after a cancel the strokes are still
    /// lifted and go back as they were. Deferred, so it comes after `onEnded` whichever of the two SwiftUI calls first.
    private func gestureReset() {
        Task { @MainActor in
            guard !looping, !moving, !scaling else { return }
            path = []
            putBack()
        }
    }

    /// Puts lifted strokes back unchanged and forgets the drag.
    private func putBack() {
        if lifted != nil { handle.finish(removing: [], adding: []) }
        lifted = nil
        offset = .zero
        factor = 1
    }

    // MARK: The loop

    private var loopGesture: some Gesture {
        DragGesture(minimumDistance: 0)
            .updating($looping) { _, state, _ in state = true }
            .onChanged { value in path.append(value.location) }
            .onEnded { _ in
                defer { path = [] }
                if selection != nil {
                    // a touch outside the box ends the selection
                    putBack()
                    selection = nil
                    return
                }
                select(path.map { Vec(Double($0.x / scale), Double($0.y / scale)) })
            }
    }

    private func select(_ polygon: [Vec]) {
        let all = handle.strokes()
        let strokeIDs = Lasso.strokes(in: polygon, from: all)
        let chosenObjects = objects.filter { $0.type != .audio }
        let objectIDs = Lasso.objects(in: polygon, from: chosenObjects)
        guard !strokeIDs.isEmpty || !objectIDs.isEmpty else { return }
        let strokes = all.filter { strokeIDs.contains($0.id) }
        let held = chosenObjects.filter { objectIDs.contains($0.id) }
        guard let box = SelectionBox.around(strokes: strokes, objects: held) else { return }
        selection = LassoSelection(strokeIDs: strokeIDs, objectIDs: objectIDs, box: box)
    }

    // MARK: The selection

    private func selectionView(_ selection: LassoSelection) -> some View {
        let box = selection.box
        let width = CGFloat(box.width) * scale * factor
        let height = CGFloat(box.height) * scale * factor
        let x = (CGFloat(box.minX) + offset.width) * scale
        let y = (CGFloat(box.minY) + offset.height) * scale
        return ZStack(alignment: .topLeading) {
            if let lifted {
                // the lifted strokes, where they are while being dragged
                let anchorX = CGFloat(box.minX), anchorY = CGFloat(box.minY)
                Image(uiImage: lifted.image)
                    .resizable()
                    .frame(width: lifted.rect.width * scale * factor, height: lifted.rect.height * scale * factor)
                    .offset(x: (anchorX + (lifted.rect.minX - anchorX) * factor + offset.width) * scale, y: (anchorY + (lifted.rect.minY - anchorY) * factor + offset.height) * scale)
                    .allowsHitTesting(false)
            }
            Rectangle()
                .fill(Brand.accent.opacity(0.08))
                .overlay(Rectangle().stroke(Brand.accent, style: StrokeStyle(lineWidth: 1.5, dash: [5, 3])))
                .frame(width: max(width, 24), height: max(height, 24))
                .offset(x: x, y: y)
                .gesture(moveGesture)
            Circle()
                .fill(Brand.accent)
                .overlay(Image(systemName: "arrow.up.left.and.arrow.down.right").font(.system(size: 11, weight: .bold)).foregroundStyle(.white))
                .frame(width: 30, height: 30)
                .offset(x: x + max(width, 24) - 15, y: y + max(height, 24) - 15)
                .gesture(scaleGesture(width: max(width, 24) / factor))
                .accessibilityLabel("Größe ändern")
        }
    }

    private var moveGesture: some Gesture {
        DragGesture(minimumDistance: 4)
            .updating($moving) { _, state, _ in state = true }
            .onChanged { value in
                liftIfNeeded()
                offset = CGSize(width: value.translation.width / scale, height: value.translation.height / scale)
            }
            .onEnded { value in
                let move = CGSize(width: value.translation.width / scale, height: value.translation.height / scale)
                commit(.move(dx: Double(move.width), dy: Double(move.height)))
            }
    }

    private func scaleGesture(width: CGFloat) -> some Gesture {
        DragGesture(minimumDistance: 4)
            .updating($scaling) { _, state, _ in state = true }
            .onChanged { value in
                liftIfNeeded()
                factor = Self.factor(forDrag: value.translation.width, startWidth: width)
            }
            .onEnded { value in
                guard let box = selection?.box else { putBack(); return }
                commit(.scale(factor: Double(Self.factor(forDrag: value.translation.width, startWidth: width)), aroundX: box.minX, aroundY: box.minY))
            }
    }

    private static func factor(forDrag drag: CGFloat, startWidth: CGFloat) -> CGFloat {
        min(max((startWidth + drag) / max(startWidth, 1), 0.2), 6)
    }

    private func liftIfNeeded() {
        guard lifted == nil, let selection, !selection.strokeIDs.isEmpty else { return }
        lifted = handle.lift(ids: Set(selection.strokeIDs))
    }

    // MARK: Edits

    private func selectedObjects(_ selection: LassoSelection) -> [PageObject] { objects.filter { selection.objectIDs.contains($0.id) } }

    /// Writes one edit: the selected strokes become new strokes (the old ones are deleted), the objects change in place; the box follows.
    private func commit(_ edit: SelectionEdit) {
        guard let current = selection else { putBack(); return }
        if case .move(let dx, let dy) = edit, abs(dx) < 1, abs(dy) < 1 {
            // hardly moved: the strokes simply go back
            putBack()
            return
        }
        defer {
            lifted = nil
            offset = .zero
            factor = 1
        }
        let old = handle.strokes(ids: Set(current.strokeIDs))
        let edited = old.map { stroke -> Stroke in
            var copy = stroke.applying(edit)
            copy.id = UUID()
            return copy
        }
        let newIDs = handle.finish(removing: Set(old.map(\.id)), adding: edited)
        let held = selectedObjects(current)
        Task { for object in held { await model.save(object.applying(edit)) } }
        selection = LassoSelection(strokeIDs: newIDs, objectIDs: current.objectIDs, box: current.box.moved(by: edit))
    }

    private func delete(_ current: LassoSelection) {
        putBack()
        handle.finish(removing: Set(current.strokeIDs), adding: [])
        let held = selectedObjects(current)
        Task { for object in held { await model.delete(object) } }
        selection = nil
    }

    /// A copy a little to the side, which is then the selection.
    private func copy(_ current: LassoSelection) {
        putBack()
        let shift = SelectionEdit.move(dx: 24, dy: 24)
        let copies = handle.strokes(ids: Set(current.strokeIDs)).map { stroke -> Stroke in
            var duplicate = stroke.applying(shift)
            duplicate.id = UUID()
            return duplicate
        }
        let newIDs = handle.finish(removing: [], adding: copies)
        let top = (objects.map(\.z).max() ?? 0) + 1
        var newObjects: [PageObject] = []
        for (index, object) in selectedObjects(current).enumerated() {
            var duplicate = object.applying(shift)
            duplicate.id = UUID()
            duplicate.z = top + index
            newObjects.append(duplicate)
        }
        let saved = newObjects
        Task { for object in saved { await model.save(object) } }
        selection = LassoSelection(strokeIDs: newIDs, objectIDs: newObjects.map(\.id), box: current.box.moved(by: shift))
    }

    /// One stroke that was meant to be a shape becomes the clean shape, for the case that holding the Pencil at the end did not do it.
    private func straighten(_ current: LassoSelection) {
        putBack()
        guard current.strokeIDs.count == 1, current.objectIDs.isEmpty, let stroke = handle.strokes(ids: Set(current.strokeIDs)).first,
              let shape = ShapeRecognizer.recognize(stroke.points.map { Vec($0.x, $0.y) }) else {
            model.notice = "Daraus ließ sich keine Form erkennen."
            return
        }
        let points = shape.densePath().enumerated().map { StrokePoint(x: $1.x, y: $1.y, time: Double($0) * 0.004) }
        let clean = Stroke(tool: stroke.tool, color: stroke.color, width: stroke.width, points: points)
        let newIDs = handle.finish(removing: [stroke.id], adding: [clean])
        selection = LassoSelection(strokeIDs: newIDs, objectIDs: [], box: SelectionBox.around(strokes: [clean], objects: []) ?? current.box)
    }

    // MARK: The bar of actions

    private func actions(_ current: LassoSelection) -> some View {
        HStack(spacing: 14) {
            ForEach(Self.colors, id: \.self) { hex in
                Circle().fill(Color(hex: hex)).frame(width: 26, height: 26)
                    .overlay(Circle().stroke(.white.opacity(0.9), lineWidth: 1.5))
                    .onTapGesture { commit(.recolor(hex)) }
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel("Umfärben")
                    .accessibilityAddTraits(.isButton)
            }
            Divider().frame(height: 24)
            if current.strokeIDs.count == 1, current.objectIDs.isEmpty {
                Button { straighten(current) } label: { Image(systemName: "scribble.variable") }.accessibilityLabel("Form begradigen")
            }
            Button { copy(current) } label: { Image(systemName: "plus.square.on.square") }.accessibilityLabel("Kopieren")
            Button(role: .destructive) { delete(current) } label: { Image(systemName: "trash") }.accessibilityLabel("Löschen")
            Button { putBack(); selection = nil } label: { Image(systemName: "checkmark.circle.fill") }.accessibilityLabel("Fertig")
        }
        .font(.title3)
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .background(.regularMaterial, in: Capsule())
        .shadow(radius: 3, y: 1)
        .padding(.top, 10)
    }
}
