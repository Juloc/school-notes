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
        let files = try OpenFormat.files(notebook: book, folder: ["Mathe"], pages: [ExportPage(page: first, strokes: [stroke], objects: [photo, hostile]), ExportPage(page: second, strokes: [], objects: [])], fileNames: [file: "abc.jpg"])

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
        let file = try OpenFormat.manifest(notebooks: [(id: id, title: "Mathe", path: "notebooks/mathe-1234abcd")], now: created)
        let json = try #require(JSONSerialization.jsonObject(with: file.data) as? [String: Any])
        #expect(json["version"] as? Int == 1)
        #expect((json["notebooks"] as? [[String: Any]])?.first?["path"] as? String == "notebooks/mathe-1234abcd")
    }

    @Test func filesAreNamedLikeTheWebExportAndTheCoverIsInTheJson() throws {
        let asset = UUID(uuidString: "6A000000-0000-0000-0000-0000000000F1")!
        #expect(OpenFormat.fileName(for: asset, data: Data([0xFF, 0xD8, 0xFF, 0xE0])) == "6a0000000000000000000000000000f1.jpg")
        let book = Notebook(title: "Mathe", createdAt: created, cover: Cover(style: .image, colorA: "#112233", colorB: "#445566", assetID: asset, emoji: "📐"))
        let page = Page(notebookID: book.id, sort: "a", content: .scan(assetID: asset))
        let files = try OpenFormat.files(notebook: book, folder: [], pages: [ExportPage(page: page, strokes: [], objects: [])], fileNames: [asset: "6a0000000000000000000000000000f1.jpg"])
        let notebookFile = try #require(files.first { $0.path == "notebook.json" })
        let json = try #require(JSONSerialization.jsonObject(with: notebookFile.data) as? [String: Any])
        let cover = try #require(json["cover"] as? [String: Any])
        #expect(cover["style"] as? String == "image" && cover["emoji"] as? String == "📐")
        #expect(cover["file"] as? String == "files/6a0000000000000000000000000000f1.jpg")
        // a scan lies under the strokes
        let pageFile = try #require(files.first { $0.path == "pages/0001.svg" })
        let svg = String(decoding: pageFile.data, as: UTF8.self)
        #expect(svg.contains("<image href=\"../files/6a0000000000000000000000000000f1.jpg\" x=\"0\" y=\"0\""))
    }

    @Test func hugeAndBrokenValuesDoNotTrapAndControlCharactersAreDropped() throws {
        let book = Notebook(title: "x", createdAt: created)
        let page = Page(notebookID: book.id, sort: "a")
        let wild = PageObject(pageID: page.id, type: .text, x: 1e300, y: -.infinity, width: .nan, height: 1e30, rotation: 1e300, text: "a\u{0}b\u{8}c\u{1F}d\ne\tf")
        let stroke = Stroke(tool: .pen, color: "#000000", width: .nan, points: [StrokePoint(x: 1e300, y: -1e300)])
        let svg = OpenFormat.svg(size: (595, 842), template: .blank, strokes: [stroke], objects: [wild], fileNames: [:])
        #expect(!svg.unicodeScalars.contains { $0.value < 0x20 && $0 != "\n" && $0 != "\t" })
        #expect(svg.contains(">abcd<") && svg.contains(">e\tf<"))
        #expect(svg.contains("x=\"5000\""))
        #expect(OpenFormat.num(1e300) == "1000000000000" && OpenFormat.num(.nan) == "0")
    }

    @Test func aValueThatCannotBeWrittenAsJsonFailsTheExport() {
        #expect(throws: OpenFormat.Failure.self) { _ = try OpenFormat.json(["bad": Double.nan]) }
        #expect((try? OpenFormat.json(["good": 1.5])) != nil)
    }
}
