import Foundation
import Testing
@testable import JuNotesCore
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

struct NotebookHistoryTests {
    @Test func momentsKeepTheTimeExactlyAsTheServerWroteIt() throws {
        let data = Data(#"{"moments":[{"at":"2026-11-28T17:04:59.883854+00:00","changes":5},{"at":"2026-11-27T08:00:00+00:00","changes":2},{"at":"kaputt","changes":1}]}"#.utf8)
        let moments = try NotebookHistory.decodeMoments(data)
        #expect(moments.map(\.at) == ["2026-11-28T17:04:59.883854+00:00", "2026-11-27T08:00:00+00:00"])
        #expect(moments[0].changes == 5)
        #expect(abs(moments[0].date.timeIntervalSince1970 - 1_795_885_499.883) < 0.01)
    }

    @Test func momentsAreGroupedByDayNewestFirst() {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Europe/Berlin")!
        let base = Date(timeIntervalSince1970: 1_795_885_499)
        let moments = [HistoryMoment(at: "a", date: base, changes: 1), HistoryMoment(at: "b", date: base - 3600, changes: 1), HistoryMoment(at: "c", date: base - 86400, changes: 1)]
        let days = NotebookHistory.byDay(moments, calendar: calendar)
        #expect(days.count == 2)
        #expect(days[0].moments.map(\.at) == ["a", "b"])
        #expect(days[1].moments.map(\.at) == ["c"])
    }

    @Test func aResetStartsOnlyAfterASyncThatRanAndLeftNothingWaiting() {
        #expect(NotebookHistory.resetRefusal(syncRan: true, pendingChanges: 0) == nil)
        #expect(NotebookHistory.resetRefusal(syncRan: false, pendingChanges: 0) != nil)
        #expect(NotebookHistory.resetRefusal(syncRan: true, pendingChanges: 2) != nil)
        #expect(NotebookHistory.resetRefusal(syncRan: false, pendingChanges: 2) != nil)
    }
}

extension URLSessionTransportTests {
    @Test func theResetSendsTheMomentBackUnchanged() async throws {
        StubProtocol.handler = { request in
            #expect(request.httpMethod == "POST")
            #expect(request.url?.path == "/api/v1/notebooks/00000000-0000-0000-0000-000000000005/reset")
            let body = try JSONSerialization.jsonObject(with: request.bodyData()) as? [String: String]
            #expect(body?["at"] == "2026-11-28T17:04:59.883854+00:00")
            return (200, Data(#"{"restored":2,"removed":1}"#.utf8))
        }
        let result = try await transport.resetNotebook(id: uuid(5), to: HistoryMoment(at: "2026-11-28T17:04:59.883854+00:00", date: Date(), changes: 1))
        #expect(result == ResetResult(restored: 2, removed: 1))
    }

    @Test func aNotebookOfSomebodyElseIsRefused() async {
        StubProtocol.handler = { _ in (404, Data()) }
        await #expect(throws: TransportError.self) { try await transport.notebookMoments(id: uuid(5)) }
    }
}

extension URLSessionTransportTests {
    @Test func theAISwitchIsReadAndSetOnTheServer() async throws {
        StubProtocol.handler = { request in
            #expect(request.url?.path == "/api/v1/me/ai")
            if request.httpMethod == "PUT" {
                let body = try JSONSerialization.jsonObject(with: request.bodyData()) as? [String: Bool]
                #expect(body?["enabled"] == false)
                return (200, Data(#"{"enabled":false}"#.utf8))
            }
            return (200, Data(#"{"enabled":true}"#.utf8))
        }
        #expect(try await transport.aiEnabled())
        #expect(try await transport.setAIEnabled(false) == false)
    }

    @Test func anAnswerWithoutTheValueIsAFailedAnswer() async {
        StubProtocol.handler = { _ in (200, Data("{}".utf8)) }
        await #expect(throws: TransportError.self) { try await transport.aiEnabled() }
    }
}
