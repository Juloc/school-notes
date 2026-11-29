import Foundation
import Testing
@testable import JuNotesCore

struct TabsAndZoomTests {
    private func id(_ n: Int) -> UUID { UUID(uuidString: String(format: "00000000-0000-0000-0000-%012d", n))! }

    @Test func openingAnOpenNotebookGoesToItsTabWithoutMovingIt() {
        var tabs = OpenTabs()
        tabs.open(id(1)); tabs.open(id(2)); tabs.open(id(3))
        tabs.open(id(1))
        #expect(tabs.ids == [id(1), id(2), id(3)] && tabs.active == id(1))
    }

    @Test func atMostEightAndTheOneInUseNeverGoes() {
        var tabs = OpenTabs()
        for n in 1...8 { tabs.open(id(n)) }
        tabs.open(id(1))                                  // the first tab is in use
        tabs.open(id(9))
        #expect(tabs.ids.count == 8 && tabs.ids.contains(id(1)) && tabs.ids.contains(id(9)) && !tabs.ids.contains(id(2)))
        #expect(tabs.active == id(9))
    }

    @Test func theTabUsedLongestAgoGoesNotTheLeftmost() {
        var tabs = OpenTabs()
        for n in 1...8 { tabs.open(id(n)) }
        tabs.open(id(1)); tabs.open(id(2))                // 1 and 2 were used just now, 3 longest ago
        tabs.open(id(9))
        #expect(tabs.ids == [id(1), id(2), id(4), id(5), id(6), id(7), id(8), id(9)])
        tabs.open(id(10))                                 // now 4
        #expect(!tabs.ids.contains(id(4)) && tabs.ids.contains(id(1)) && tabs.active == id(10))
    }

    @Test func savedTabsWithoutAnOrderOfUseStillLoad() {
        let old = Data(#"{"ids":["00000000-0000-0000-0000-000000000001","00000000-0000-0000-0000-000000000002"],"active":"00000000-0000-0000-0000-000000000001"}"#.utf8)
        var tabs = OpenTabs.decode(old)
        #expect(tabs.ids == [id(1), id(2)] && tabs.active == id(1))
        #expect(tabs.used == [id(2), id(1)])
        tabs.open(id(3))
        #expect(OpenTabs.decode(tabs.encoded()) == tabs)
    }

    @Test func closingPassesTheActiveTabToItsNeighbour() {
        var tabs = OpenTabs(ids: [id(1), id(2), id(3)], active: id(2))
        tabs.close(id(2))
        #expect(tabs.active == id(3))
        tabs.close(id(3))
        #expect(tabs.active == id(1))
        tabs.close(id(1))
        #expect(tabs.active == nil && tabs.ids.isEmpty)
    }

    @Test func tabsSurviveARestartAndDropWhatIsGone() {
        let tabs = OpenTabs(ids: [id(1), id(2), id(3)], active: id(2))
        let back = OpenTabs.decode(tabs.encoded())
        #expect(back == tabs)
        let kept = back.restoring(existing: [id(1), id(3)])
        #expect(kept.ids == [id(1), id(3)] && kept.active == id(3))
        #expect(OpenTabs.decode(Data("kaputt".utf8)) == OpenTabs())
    }

    // MARK: Zoom window

    private let frame = ZoomWindow(x: 0, y: 100, width: 200, height: 60)

    @Test func theFrameStaysWhilethePenIsInTheMiddle() {
        #expect(frame.following(penX: 100, penY: 130, pageWidth: 595, pageHeight: 842) == frame)
    }

    @Test func theFrameMovesOnJustFarEnoughWhenThePenLeavesTheMiddle() {
        let moved = frame.following(penX: 190, penY: 130, pageWidth: 595, pageHeight: 842)
        #expect(moved.x == 190 - 200 * 0.8 && moved.y == 100)
        #expect(moved.following(penX: 190, penY: 130, pageWidth: 595, pageHeight: 842) == moved)
    }

    @Test func theFrameJumpsToTheNextLineWhenThePenGoesBackAndDown() {
        let far = ZoomWindow(x: 380, y: 100, width: 200, height: 60)
        let next = far.following(penX: 30, penY: 150, pageWidth: 595, pageHeight: 842)
        #expect(next.x == 0 && next.y > 100 && next.y <= 150)
    }

    @Test func theFrameNeverLeavesThePage() {
        let corner = frame.following(penX: 590, penY: 840, pageWidth: 595, pageHeight: 842)
        #expect(corner.x == 595 - 200 && corner.y == 842 - 60)
        #expect(frame.following(penX: 2, penY: 2, pageWidth: 595, pageHeight: 842).x == 0)
    }

    @Test func theStripShowsAnEnlargedPartOfThePage() {
        let size = ZoomWindow.frame(forStripWidth: 700, stripHeight: 140, magnification: 3.5)
        #expect(size.width == 200 && size.height == 40)
    }

    @Test func aStrokeWrittenInTheStripGoesBackToThePageSmallerWithItsInk() {
        let mapping = ZoomMapping(frame: ZoomWindow(x: 100, y: 200, width: 200, height: 60), magnification: 3.5)
        let written = Stroke(color: "#112233", width: 7, points: [StrokePoint(x: 35, y: 70), StrokePoint(x: 350, y: 140)])
        let onPage = mapping.toPage(written)
        #expect(onPage.points.map(\.x) == [110, 200] && onPage.points.map(\.y) == [220, 240])
        #expect(onPage.width == 2 && onPage.color == "#112233")
        let back = mapping.toStrip(onPage)
        #expect(back.points.map(\.x) == [35, 350] && back.width == 7)
    }

    @Test func theStripShowsOnlyWhatTouchesTheFrame() {
        let mapping = ZoomMapping(frame: ZoomWindow(x: 100, y: 200, width: 200, height: 60), magnification: 3)
        #expect(mapping.shows(Stroke(points: [StrokePoint(x: 150, y: 220)])))
        #expect(!mapping.shows(Stroke(points: [StrokePoint(x: 500, y: 700)])))
    }
}
