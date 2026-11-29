import Foundation
import Testing
@testable import JuNotesCore

struct ShapeTests {
    /// A hand's wobble that is the same on every run.
    private func wobble(_ points: [Vec], by amount: Double) -> [Vec] {
        points.enumerated().map { index, point in
            Vec(point.x + amount * sin(Double(index) * 1.7), point.y + amount * cos(Double(index) * 2.3))
        }
    }

    private func along(_ corners: [Vec], steps: Int = 12) -> [Vec] {
        var result: [Vec] = []
        for (a, b) in zip(corners, corners.dropFirst()) {
            for step in 0..<steps { result.append(Vec(a.x + (b.x - a.x) * Double(step) / Double(steps), a.y + (b.y - a.y) * Double(step) / Double(steps))) }
        }
        result.append(corners.last!)
        return result
    }

    @Test func aWobblyLineBecomesALine() {
        let stroke = wobble(along([Vec(100, 100), Vec(400, 130)], steps: 40), by: 1.5)
        guard case .line(let a, let b)? = ShapeRecognizer.recognize(stroke) else { Issue.record("no line"); return }
        #expect(a.distance(to: Vec(100, 100)) < 3)
        #expect(b.distance(to: Vec(400, 130)) < 3)
    }

    @Test func aCurveIsNotALine() {
        let arc = (0...40).map { Vec(100 + Double($0) * 8, 200 - 70 * sin(Double($0) / 40 * Double.pi)) }
        #expect(ShapeRecognizer.recognize(arc) == nil)
    }

    @Test func aRoundedCircleBecomesAnEllipseOfItsBox() {
        let circle = (0...60).map { Vec(300 + 80 * cos(Double($0) / 60 * 2 * Double.pi), 300 + 80 * sin(Double($0) / 60 * 2 * Double.pi)) }
        guard case .ellipse(let cx, let cy, let rx, let ry)? = ShapeRecognizer.recognize(wobble(circle, by: 2)) else { Issue.record("no ellipse"); return }
        #expect(abs(cx - 300) < 4 && abs(cy - 300) < 4)
        #expect(abs(rx - 80) < 6 && abs(ry - 80) < 6)
    }

    @Test func aRectangleWithRoundedHandCornersBecomesARectangle() {
        let rectangle = along([Vec(100, 100), Vec(300, 100), Vec(300, 220), Vec(100, 220), Vec(103, 104)], steps: 14)
        guard case .rectangle(let minX, let minY, let maxX, let maxY)? = ShapeRecognizer.recognize(wobble(rectangle, by: 1.5)) else { Issue.record("no rectangle"); return }
        #expect(abs(minX - 100) < 5 && abs(maxX - 300) < 5 && abs(minY - 100) < 5 && abs(maxY - 220) < 5)
    }

    @Test func aTriangleBecomesATriangle() {
        let triangle = along([Vec(200, 100), Vec(320, 260), Vec(80, 260), Vec(203, 104)], steps: 14)
        guard case .triangle(let a, let b, let c)? = ShapeRecognizer.recognize(wobble(triangle, by: 1.5)) else { Issue.record("no triangle"); return }
        let corners = [a, b, c]
        for expected in [Vec(200, 100), Vec(320, 260), Vec(80, 260)] { #expect(corners.contains { $0.distance(to: expected) < 12 }) }
    }

    @Test func aLineWithAHookAtTheEndBecomesAnArrow() {
        let tip = Vec(400, 200)
        let stroke = along([Vec(100, 200), tip, Vec(370, 182), tip, Vec(370, 218)], steps: 12)
        guard case .arrow(let from, let to)? = ShapeRecognizer.recognize(stroke) else { Issue.record("no arrow"); return }
        #expect(from.distance(to: Vec(100, 200)) < 3)
        #expect(to.distance(to: tip) < 3)
        let path = RecognizedShape.arrow(from: from, to: to).path
        #expect(path.count == 5 && path[1] == to && path[3] == to)
    }

    @Test func smallMarksAreLeftAlone() {
        #expect(ShapeRecognizer.recognize(along([Vec(100, 100), Vec(120, 105)], steps: 10)) == nil)
        let dot = (0..<10).map { Vec(100 + Double($0) * 0.3, 100) }
        #expect(ShapeRecognizer.recognize(dot) == nil)
    }

    @Test func aScribbleIsNotAShape() {
        var scribble: [Vec] = []
        for index in 0...60 {
            let t = Double(index)
            let x: Double = 100 + t * 4 + 30 * sin(t * 1.3)
            let y: Double = 100 + 50 * cos(t * 0.9)
            scribble.append(Vec(x, y))
        }
        #expect(ShapeRecognizer.recognize(scribble) == nil)
    }

    @Test func theShapesPathsAreClosedOrComplete() {
        let rectangle = RecognizedShape.rectangle(minX: 0, minY: 0, maxX: 10, maxY: 5).path
        #expect(rectangle.first == rectangle.last && rectangle.count == 5)
        let ellipse = RecognizedShape.ellipse(centerX: 0, centerY: 0, radiusX: 10, radiusY: 5).path
        #expect(ellipse.first == ellipse.last || ellipse.first!.distance(to: ellipse.last!) < 0.0001)
    }

    @Test func aDensePathKeepsEveryCornerAndNeverSkipsFarAhead() {
        let shape = RecognizedShape.rectangle(minX: 0, minY: 0, maxX: 100, maxY: 50)
        let dense = shape.densePath(spacing: 3)
        for corner in shape.path { #expect(dense.contains(corner)) }
        for (a, b) in zip(dense, dense.dropFirst()) { #expect(a.distance(to: b) <= 3.0001) }
    }

    private func pointsHeld(for seconds: Double, moving: Int = 20) -> [StrokePoint] {
        var points = (0..<moving).map { StrokePoint(x: 100 + Double($0) * 10, y: 100, time: Double($0) * 0.01) }
        let end = points.last!
        for step in 1...40 { points.append(StrokePoint(x: end.x + 0.5, y: end.y, time: end.time + seconds * Double(step) / 40)) }
        return points
    }

    @Test func holdingThePenAtTheEndIsTold() {
        let trimmed = HoldAtEnd.trimmed(pointsHeld(for: 0.7))
        #expect(trimmed != nil)
        #expect(trimmed!.count < pointsHeld(for: 0.7).count)
        #expect(HoldAtEnd.trimmed(pointsHeld(for: 0.2)) == nil)
    }
}
