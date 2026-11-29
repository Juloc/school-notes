import Foundation
import Testing
@testable import JuNotesCore

struct DrawingToolsTests {
    private func stroke(_ points: [(Double, Double)], tool: StrokeTool = .pen, width: Double = 2) -> Stroke {
        Stroke(tool: tool, color: "#000000", width: width, points: points.enumerated().map { StrokePoint(x: $1.0, y: $1.1, time: Double($0) * 0.01) })
    }

    private let square = [Vec(0, 0), Vec(100, 0), Vec(100, 100), Vec(0, 100)]

    // MARK: Lasso

    @Test func aPointIsInsideAPolygonOrNot() {
        #expect(Lasso.contains(square, Vec(50, 50)))
        #expect(!Lasso.contains(square, Vec(150, 50)))
        #expect(!Lasso.contains([Vec(0, 0), Vec(1, 1)], Vec(0, 0)))
    }

    @Test func theLassoTakesStrokesMostlyInsideAndObjectsWithTheirMiddleInside() {
        let inside = stroke([(10, 10), (50, 50), (90, 90)])
        let halfOut = stroke([(50, 50), (60, 60), (200, 200), (210, 210), (220, 220)])
        let outside = stroke([(300, 300), (310, 310)])
        #expect(Lasso.strokes(in: square, from: [inside, halfOut, outside]) == [inside.id])
        let page = UUID()
        let near = PageObject(pageID: page, type: .sticker, x: 40, y: 40)
        let far = PageObject(pageID: page, type: .sticker, x: 300, y: 300)
        #expect(Lasso.objects(in: square, from: [near, far]) == [near.id])
    }

    @Test func aTinyPathIsATapNotASelection() {
        let tiny = [Vec(0, 0), Vec(5, 0), Vec(5, 5), Vec(0, 5)]
        #expect(Lasso.strokes(in: tiny, from: [stroke([(1, 1), (2, 2)])]).isEmpty)
    }

    @Test func movingScalingAndRecolouringEdit() {
        let original = stroke([(10, 10), (30, 10)], width: 4)
        let moved = original.applying(.move(dx: 5, dy: -2))
        #expect(moved.points.map(\.x) == [15, 35] && moved.points.map(\.y) == [8, 8])
        let scaled = original.applying(.scale(factor: 2, aroundX: 10, aroundY: 10))
        #expect(scaled.points.map(\.x) == [10, 50] && scaled.width == 8)
        #expect(original.applying(.recolor("#ff0000")).color == "#ff0000")
        #expect(original.id == moved.id)
    }

    @Test func objectsFollowTheSameEdits() {
        let sticker = PageObject(pageID: UUID(), type: .sticker, x: 100, y: 100, width: 40, height: 40)
        let scaled = sticker.applying(.scale(factor: 0.5, aroundX: 100, aroundY: 100))
        #expect(scaled.x == 100 && scaled.width == 20)
        #expect(sticker.applying(.recolor("#00ff00")).color == "#00ff00")
        let photo = PageObject(pageID: UUID(), type: .image, x: 0, y: 0)
        #expect(photo.applying(.recolor("#00ff00")).color == nil)
    }

    @Test func theBoxAroundASelectionFollowsTheEdit() {
        let box = SelectionBox.around(strokes: [stroke([(10, 10), (30, 50)], width: 2)], objects: [])
        #expect(box == SelectionBox(minX: 9, minY: 9, maxX: 31, maxY: 51))
        #expect(box!.moved(by: .scale(factor: 2, aroundX: 9, aroundY: 9)).maxX == 53)
        #expect(SelectionBox.around(strokes: [], objects: []) == nil)
    }

    // MARK: Highlighter

    @Test func aMarkerBecomesOneStraightLineAndSnapsWhenNearlyLevel() {
        let wobbly = stroke([(10, 100), (60, 103), (110, 98), (200, 104)], tool: .marker, width: 14)
        let straight = StraightHighlighter.straightened(wobbly)
        #expect(straight.points.count == 2)
        #expect(straight.points[0].x == 10 && straight.points[1].x == 200)
        #expect(straight.points[1].y == straight.points[0].y)
        let slanted = StraightHighlighter.straightened(stroke([(10, 100), (200, 160)], tool: .marker))
        #expect(slanted.points[1].y == 160)
        #expect(StraightHighlighter.straightened(stroke([(10, 100), (200, 160)])).points.count == 2)
        let pen = stroke([(10, 10), (20, 30), (40, 20)])
        #expect(StraightHighlighter.straightened(pen) == pen)
    }

    @Test func highlighterStrokesGoBehindAndTheOrderOtherwiseStays() {
        let items = ["a", "M1", "b", "M2", "c"]
        #expect(StraightHighlighter.behindTheWriting(items) { $0.hasPrefix("M") } == ["M1", "M2", "a", "b", "c"])
    }

    // MARK: Favourite pens

    @Test func atMostFivePensAndTheLastOneStays() {
        var pens = FavoritePens.standard
        #expect(pens.pens.count == 5)
        let added = pens.add(FavoritePen(tool: .pen, color: "#000000", width: 1))
        #expect(!added)
        let first = pens.pens[0].id
        pens.remove(first)
        #expect(pens.pens.count == 4 && pens.selected == pens.pens[0].id)
        var single = FavoritePens(pens: [pens.pens[0]])
        single.remove(pens.pens[0].id)
        #expect(single.pens.count == 1)
    }

    @Test func thicknessStaysInsideWhatTheInkAllowsAndOnlyAMarkerCanBeStraight() {
        let thick = FavoritePen(tool: .pen, color: "#000000", width: 99, straight: true).clamped
        #expect(thick.width == 12 && !thick.straight)
        #expect(FavoritePen(tool: .marker, color: "#ffe14d", width: 2, straight: true).clamped.width == 8)
        #expect(FavoritePens.standard.pens[3].straight)
        // a store from before the flag existed still reads
        let old = Data(##"{"pens":[{"id":"00000000-0000-0000-0000-0000000000f1","tool":"pen","color":"#000000","width":2}],"selected":"00000000-0000-0000-0000-0000000000f1"}"##.utf8)
        #expect(FavoritePens.decode(old).pens.first?.straight == false)
    }

    @Test func aPenIsChangedInPlaceAndTheSelectionSurvivesAStoreRoundTrip() {
        var pens = FavoritePens.standard
        let blue = pens.pens[1]
        pens.select(blue.id)
        var changed = blue
        changed.width = 4
        pens.update(changed)
        #expect(pens.pens[1].width == 4 && pens.pens[1].id == blue.id)
        let back = FavoritePens.decode(pens.encoded())
        #expect(back == pens)
        #expect(back.current?.id == blue.id)
        #expect(FavoritePens.decode(Data("kaputt".utf8)) == .standard)
        #expect(FavoritePens.decode(nil) == .standard)
    }
}
