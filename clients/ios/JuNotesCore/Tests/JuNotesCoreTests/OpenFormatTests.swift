import Foundation
import Testing
@testable import JuNotesCore

struct OpenFormatTests {
    private let created = Date(timeIntervalSince1970: 1_800_000_000)

    @Test func aNameForAFolderNeverLeavesTheFolderAndIsNeverEmpty() {
        #expect(OpenFormat.slug("Brüche: Übung 1") == "brueche-uebung-1")
        #expect(OpenFormat.slug("../../etc/passwd") == "etc-passwd")
        #expect(!OpenFormat.slug("a..b\\c").contains(".."))
        #expect(OpenFormat.slug("   ") == "heft")
        #expect(OpenFormat.slug(String(repeating: "a", count: 100)).count == 40)
        let book = Notebook(id: UUID(uuidString: "6A000000-0000-0000-0000-000000000002")!, title: "Mathe", createdAt: created)
        #expect(OpenFormat.folderName(for: book) == "mathe-6a000000")
    }

    @Test func theExtensionComesFromTheFirstBytes() {
        #expect(OpenFormat.fileExtension(for: Data([0xFF, 0xD8, 0xFF, 0xE0])) == "jpg")
        #expect(OpenFormat.fileExtension(for: Data([0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0])) == "png")
        #expect(OpenFormat.fileExtension(for: Data("%PDF-1.7".utf8)) == "pdf")
        #expect(OpenFormat.fileExtension(for: Data("nichts".utf8)) == "bin")
    }

    @Test func aNotebookBecomesJsonAndOneSvgPerPageWithRelativeFilesAndTheRightSize() throws {
        let file = UUID()
        let book = Notebook(title: "Brüche", template: .grid, createdAt: created, pageSize: .a5, landscape: true)
        let first = Page(notebookID: book.id, sort: "a", heading: "Do", printedText: "1/2 + 1/3", solution: "5/6")
        let second = Page(notebookID: book.id, sort: "b", content: .scan(assetID: file))
        let stroke = Stroke(tool: .marker, color: "#ffcc00", width: 14, points: [StrokePoint(x: 10, y: 20), StrokePoint(x: 30, y: 40)])
        let photo = PageObject(pageID: first.id, type: .image, x: 10, y: 10, width: 50, height: 50, assetID: file)
        let hostile = PageObject(pageID: first.id, type: .text, x: 0, y: 0, text: "<script>x()</script> & \"q\"", color: "#12345\"/><script>")
        let files = OpenFormat.files(notebook: book, folder: ["Mathe"], pages: [ExportPage(page: first, strokes: [stroke], objects: [photo, hostile]), ExportPage(page: second, strokes: [], objects: [])], fileNames: [file: "abc.jpg"])

        let byPath = Dictionary(uniqueKeysWithValues: files.map { ($0.path, $0.data) })
        #expect(Set(byPath.keys) == ["notebook.json", "pages/0001.svg", "pages/0002.svg"])
        let svg = String(decoding: byPath["pages/0001.svg"]!, as: UTF8.self)
        #expect(svg.contains("viewBox=\"0 0 595 420\""))
        #expect(svg.contains("href=\"../files/abc.jpg\""))
        #expect(svg.contains("stroke-opacity=\"0.45\""))
        #expect(!svg.contains("<script"))
        #expect(svg.contains("&lt;script&gt;"))
        let json = try #require(JSONSerialization.jsonObject(with: byPath["notebook.json"]!) as? [String: Any])
        #expect(json["format"] as? String == "school-notes-export")
        #expect(json["pageSize"] as? String == "a5" && json["landscape"] as? Bool == true)
        #expect(json["folder"] as? [String] == ["Mathe"])
        let pages = try #require(json["pages"] as? [[String: Any]])
        #expect(pages.count == 2 && pages[0]["solution"] as? String == "5/6")
        #expect((pages[1]["content"] as? [String: Any])?["file"] as? String == "files/abc.jpg")
    }

    @Test func theManifestNamesTheNotebooks() throws {
        let id = UUID()
        let file = OpenFormat.manifest(notebooks: [(id: id, title: "Mathe", path: "notebooks/mathe-1234abcd")], now: created)
        let json = try #require(JSONSerialization.jsonObject(with: file.data) as? [String: Any])
        #expect(json["version"] as? Int == 1)
        #expect((json["notebooks"] as? [[String: Any]])?.first?["path"] as? String == "notebooks/mathe-1234abcd")
    }
}
