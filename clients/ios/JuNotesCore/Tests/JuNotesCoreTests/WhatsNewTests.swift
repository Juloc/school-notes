import Foundation
import Testing
@testable import JuNotesCore

struct WhatsNewTests {
    let entries = [
        WhatsNewEntry(version: "0.6.0", text: "sechs"),
        WhatsNewEntry(version: "0.5.0", text: "fünf"),
        WhatsNewEntry(version: "0.4.0", text: "vier"),
    ]

    @Test func theFileInTheRepositoryReadsAndEveryEntryIsOneShortGermanSentence() {
        let list = WhatsNew.entries()
        #expect(!list.isEmpty)
        for entry in list {
            #expect(!entry.text.isEmpty && entry.text.count <= 300)
            #expect(!entry.text.contains("!"))
            #expect(!entry.text.lowercased().contains("bitte"))
        }
        #expect(list.map(\.version) == list.map(\.version).sorted { WhatsNew.isNewer($0, than: $1) })
    }

    @Test func afterAnUpdateEverythingSinceTheLastSeenVersionShowsOnce() {
        #expect(WhatsNew.toShow(entries, current: "0.6.0", lastSeen: "0.4.0").map(\.version) == ["0.6.0", "0.5.0"])
        #expect(WhatsNew.toShow(entries, current: "0.6.0", lastSeen: "0.6.0").isEmpty)
        #expect(WhatsNew.toShow(entries, current: "0.5.1", lastSeen: "0.5.0").isEmpty)
    }

    @Test func theFirstStartShowsOnlyTheRunningVersion() {
        #expect(WhatsNew.toShow(entries, current: "0.5.0", lastSeen: nil).map(\.version) == ["0.5.0"])
        #expect(WhatsNew.toShow(entries, current: "0.1.0", lastSeen: nil).isEmpty)
    }

    @Test func versionsCompareByTheirNumbers() {
        #expect(WhatsNew.isNewer("0.10.0", than: "0.9.9"))
        #expect(!WhatsNew.isNewer("0.5", than: "0.5.0"))
        #expect(WhatsNew.isNewer("1.0", than: "0.99"))
    }

    @Test func aBrokenFileIsAnEmptyList() { #expect(WhatsNew.decode(Data("nicht json".utf8)).isEmpty) }
}
