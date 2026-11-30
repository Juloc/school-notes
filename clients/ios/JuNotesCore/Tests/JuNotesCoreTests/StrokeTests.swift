import Foundation
import Testing
@testable import JuNotesCore

struct StrokeTests {
    let page = UUID(uuidString: "00000000-0000-0000-0000-000000000001")!

    func stroke(_ n: Int) -> Stroke {
        Stroke(id: UUID(uuidString: "00000000-0000-0000-0000-00000000010\(n)")!, points: [StrokePoint(x: Double(n), y: 2)])
    }

    @Test func aDocumentSurvivesEncodingAndDecoding() throws {
        let document = StrokeDocument(pageID: page, strokes: [
            Stroke(tool: .marker, color: "#ffcc00", width: 12, points: [StrokePoint(x: 1.5, y: 2.5, pressure: 0.4, altitude: 0.9, azimuth: 1.1, roll: 0.3, time: 0.02)]),
        ])
        #expect(try StrokeDocument.decode(document.encoded()) == document)
    }

    @Test func theEncodingIsStable() throws {
        let document = StrokeDocument(pageID: page, strokes: [stroke(1)])
        #expect(try document.encoded() == document.encoded())
    }

    @Test func aNewerFormatIsRefusedInsteadOfBeingMisread() throws {
        var document = StrokeDocument(pageID: page)
        document.version = StrokeDocument.currentVersion + 1
        let data = try document.encoded()
        #expect(throws: StrokeDocument.DecodingFailure.newerVersion(2)) { try StrokeDocument.decode(data) }
    }

    @Test func mergingKeepsStrokesFromBothSidesOnce() {
        let left = StrokeDocument(pageID: page, strokes: [stroke(1), stroke(2)])
        let right = StrokeDocument(pageID: page, strokes: [stroke(2), stroke(3)])
        #expect(left.merged(with: right).strokes.map(\.id) == [stroke(1), stroke(2), stroke(3)].map(\.id))
    }

    @Test func mergingIsTheSameInEitherOrderAsASet() {
        let left = StrokeDocument(pageID: page, strokes: [stroke(1)])
        let right = StrokeDocument(pageID: page, strokes: [stroke(2)])
        #expect(Set(left.merged(with: right).strokes.map(\.id)) == Set(right.merged(with: left).strokes.map(\.id)))
    }

    @Test func theSVGPathFollowsThePoints() {
        let stroke = Stroke(points: [StrokePoint(x: 0, y: 0), StrokePoint(x: 10.126, y: 5.5), StrokePoint(x: 20, y: 0)])
        #expect(stroke.svgPath == "M0 0 L10.13 5.5 L20 0")
        #expect(Stroke(points: []).svgPath == "")
    }

    @Test func theDirectPayloadDecodeGivesTheSameStrokeAsTheJSONValuePath() throws {
        let points = (0..<60).map { StrokePoint(x: Double($0) * 1.5, y: Double($0) / 3, pressure: 0.4) }
        let original = Stroke(id: UUID(), tool: .marker, color: "#ffcc00", width: 3, points: points)
        let data = try JSONEncoder().encode(try EntityCoding.payload(original))
        let id = UUID()
        let viaTree = try Stroke.decode(SyncRecord(kind: .stroke, id: id, parentID: page, payload: try JSONDecoder().decode(JSONValue.self, from: data), seq: 0)).stroke
        let direct = try Stroke.decodePayload(data, id: id)
        #expect(direct == viaTree)
        #expect(direct.id == id)
        #expect(direct.points.count == 60)
        #expect(throws: (any Error).self) { try Stroke.decodePayload(Data("{}".utf8), id: id) }
    }

    /// The shape `WriteApi.Payload` writes for a stroke from the browser (PLAN-1.0 G2): the app must be able to read it, or the stroke is silently dropped on the iPad.
    @Test func aStrokeWrittenInTheBrowserDecodesInTheApp() throws {
        let id = UUID()
        let json = """
        {"id":"\(id.uuidString)","tool":"pen","color":"#1d2a8f","width":2.5,"points":[
          {"x":10,"y":20,"pressure":1,"altitude":1.5707963267948966,"azimuth":0,"roll":0,"time":0},
          {"x":30.46,"y":40.1,"pressure":1,"altitude":1.5707963267948966,"azimuth":0,"roll":0,"time":0.02}]}
        """
        let stroke = try Stroke.decodePayload(Data(json.utf8), id: id)
        #expect(stroke.id == id && stroke.tool == .pen && stroke.color == "#1d2a8f" && stroke.width == 2.5)
        #expect(stroke.points.count == 2 && stroke.points[1].x == 30.46 && stroke.points[1].time == 0.02)
        // through the sync record path as well, as a pulled change is read
        let record = SyncRecord(kind: .stroke, id: id, parentID: page, payload: try JSONDecoder().decode(JSONValue.self, from: Data(json.utf8)), seq: 1)
        #expect(try Stroke.decode(record).stroke == stroke)
        // without the id the app drops the stroke (the mistake this test guards against)
        let without = json.replacingOccurrences(of: "\"id\":\"\(id.uuidString)\",", with: "")
        #expect(throws: (any Error).self) { try Stroke.decodePayload(Data(without.utf8), id: id) }
    }
}
