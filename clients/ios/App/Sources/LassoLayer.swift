import JuNotesCore
import SwiftUI
import UIKit

/// What the lasso holds: strokes and objects, and the box around them in page points.
struct LassoSelection: Equatable {
    var strokeIDs: [UUID]
    var objectIDs: [UUID]
    var box: SelectionBox
}

/// What the last "Löschen" took away, for a few seconds, so it can come back.
struct DeletedSelection {
    let id = UUID()
    var strokes: [Stroke]
    var objects: [PageObject]
    var box: SelectionBox
}

/// The selection tool of our own (PLAN-1.0 B4). The selection of PencilKit is not open to apps, so this is a layer over the page: a loop drawn with a finger or the Pencil
/// selects strokes and objects; then they can be moved (drag inside), made larger or smaller (drag the corner), coloured, copied, straightened or deleted. A stroke is only
/// ever added or deleted in the sync, so an edited stroke is a new stroke and the old one is deleted; the page is rewritten once per edit, not at every step of a drag.
struct LassoLayer: View {
    let pageID: UUID
    let subjectID: UUID?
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
    /// The objects as the lasso last changed them. The page reads its objects again only after they are saved, so a second quick edit starts from these.
    @State private var edited: [UUID: PageObject] = [:]
    /// The saves of objects run one after the other, so a later edit never lands before an earlier one.
    @State private var saving: Task<Void, Never>?
    @State private var deleted: DeletedSelection?
    /// The part of the page that is on the screen, and the size of the bars, so a bar stands next to the selection where she can see it.
    @State private var visible: CGRect?
    @State private var barSize = CGSize(width: 440, height: 48)
    @State private var undoSize = CGSize(width: 220, height: 48)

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
            if let selection {
                selectionView(selection)
                actions(selection)
                    .onGeometryChange(for: CGSize.self) { $0.size } action: { barSize = $0 }
                    .position(barPosition(for: selection.box, size: barSize))
            } else if let deleted {
                undoBar(deleted)
                    .onGeometryChange(for: CGSize.self) { $0.size } action: { undoSize = $0 }
                    .position(barPosition(for: deleted.box, size: undoSize))
            }
        }
        .onGeometryChange(for: CGRect?.self) { $0.bounds(of: .scrollView) } action: { visible = $0 }
        .onChange(of: objects) { _, fresh in
            // what the page has read back is the newest now
            edited = edited.filter { id, mine in fresh.first { $0.id == id } != mine }
        }
        .onChange(of: looping || moving || scaling) { _, active in if !active { gestureReset() } }
        // turning the selection off, leaving the notebook: lifted strokes go back onto the page
        .onDisappear { putBack() }
    }

    /// Runs after a gesture is over, whether it ended or was cancelled. After an end, `onEnded` has already written the edit; after a cancel the strokes are still
    /// lifted and go back as they were. Deferred, so it comes after `onEnded` whichever of the two SwiftUI calls first.
    private func gestureReset() {
        Task {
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
        // the objects where the lasso last put them, also copies the page has not read back yet
        let current = objects.map { edited[$0.id] ?? $0 } + edited.values.filter { mine in !objects.contains { $0.id == mine.id } }
        let chosenObjects = current.filter { $0.type != .audio }
        let objectIDs = Lasso.objects(in: polygon, from: chosenObjects)
        guard !strokeIDs.isEmpty || !objectIDs.isEmpty else { return }
        let strokes = all.filter { strokeIDs.contains($0.id) }
        let held = chosenObjects.filter { objectIDs.contains($0.id) }
        guard let box = SelectionBox.around(strokes: strokes, objects: held) else { return }
        deleted = nil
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

    private func selectedObjects(_ selection: LassoSelection) -> [PageObject] {
        selection.objectIDs.compactMap { id in edited[id] ?? objects.first { $0.id == id } }
    }

    /// Saves and deletes objects after the saves before it.
    private func persist(saving changed: [PageObject] = [], deleting gone: [PageObject] = []) {
        let previous = saving
        let model = model
        saving = Task {
            await previous?.value
            for object in gone { await model.delete(object) }
            for object in changed { await model.save(object) }
        }
    }

    private func remember(_ changed: [PageObject]) { for object in changed { edited[object.id] = object } }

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
        let held = selectedObjects(current).map { $0.applying(edit) }
        remember(held)
        persist(saving: held)
        selection = LassoSelection(strokeIDs: newIDs, objectIDs: current.objectIDs, box: current.box.moved(by: edit))
    }

    /// Deletes at once, and offers "Rückgängig" for a few seconds.
    private func delete(_ current: LassoSelection) {
        putBack()
        let strokes = handle.strokes(ids: Set(current.strokeIDs))
        let held = selectedObjects(current)
        handle.finish(removing: Set(current.strokeIDs), adding: [])
        for object in held { edited[object.id] = nil }
        persist(deleting: held)
        selection = nil
        let gone = DeletedSelection(strokes: strokes, objects: held, box: current.box)
        deleted = gone
        Task {
            try? await Task.sleep(for: .seconds(6))
            if deleted?.id == gone.id { deleted = nil }
        }
    }

    /// Brings back what was deleted, as new strokes and objects in the same place (in the sync a stroke is only added or deleted), selected again.
    private func undoDelete(_ gone: DeletedSelection) {
        deleted = nil
        let strokes = gone.strokes.map { stroke -> Stroke in
            var copy = stroke
            copy.id = UUID()
            return copy
        }
        let newIDs = handle.finish(removing: [], adding: strokes)
        let back = gone.objects.map { object -> PageObject in
            var copy = object
            copy.id = UUID()
            return copy
        }
        remember(back)
        persist(saving: back)
        selection = LassoSelection(strokeIDs: newIDs, objectIDs: back.map(\.id), box: gone.box)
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
        remember(saved)
        persist(saving: saved)
        selection = LassoSelection(strokeIDs: newIDs, objectIDs: newObjects.map(\.id), box: current.box.moved(by: shift))
    }

    /// The first press keeps the selection as the front of a flashcard, the second makes the card with the new selection as its back (PLAN-1.0 D1).
    private func cardStep(_ current: LassoSelection) {
        guard let picture = handle.snapshot(ids: Set(current.strokeIDs)) else { return }
        let page = pageID, subject = subjectID
        Task {
            if model.cardFrontImageID == nil {
                await model.setCardFront(picture)
            } else {
                await model.finishHandwrittenCard(back: picture, pageID: page, subjectID: subject)
            }
        }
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
            if !current.strokeIDs.isEmpty {
                Button { cardStep(current) } label: { Image(systemName: model.cardFrontImageID == nil ? "rectangle.on.rectangle.angled" : "rectangle.on.rectangle.angled.fill") }
                    .accessibilityLabel(model.cardFrontImageID == nil ? "Als Vorderseite einer Karteikarte" : "Als Rückseite, Karteikarte anlegen")
            }
            if model.cardFrontImageID != nil {
                Button { Task { await model.cancelCardFront() } } label: { Image(systemName: "rectangle.on.rectangle.slash") }.accessibilityLabel("Karteikarte abbrechen")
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
    }

    private func undoBar(_ gone: DeletedSelection) -> some View {
        HStack(spacing: 14) {
            Text("Gelöscht").foregroundStyle(.secondary)
            Button("Rückgängig", systemImage: "arrow.uturn.backward") { undoDelete(gone) }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .background(.regularMaterial, in: Capsule())
        .shadow(radius: 3, y: 1)
    }

    /// Where a bar stands (its middle, in page points on the screen): under the selection, or over it when there is no room below, kept on the page and inside the
    /// part of it that is on the screen.
    private func barPosition(for box: SelectionBox, size: CGSize) -> CGPoint {
        let page = CGRect(x: 0, y: 0, width: displayWidth, height: logicalSize.height * scale)
        let area = visible.map { $0.intersection(page) }.flatMap { $0.isNull || $0.height < size.height + 24 ? nil : $0 } ?? page
        let margin: CGFloat = 12
        let top = CGFloat(box.minY) * scale
        let bottom = CGFloat(box.minY + box.height) * scale
        let below = bottom + margin + size.height / 2
        let above = top - margin - size.height / 2
        var y = below + size.height / 2 <= area.maxY - margin ? below : above
        y = min(max(y, area.minY + margin + size.height / 2), area.maxY - margin - size.height / 2)
        let half = min(size.width / 2, page.width / 2)
        let x = min(max(CGFloat(box.minX + box.width / 2) * scale, page.minX + half + 8), max(page.minX + half + 8, page.maxX - half - 8))
        return CGPoint(x: x, y: y)
    }
}
