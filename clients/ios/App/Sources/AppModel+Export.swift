import JuNotesCore
import UIKit
import ZIPFoundation

/// The open format on the iPad (PLAN-1.0 F2, docs/OPEN-FORMAT.md): her notebooks, all or one, as a ZIP that needs no program of ours to read. The same layout as the export
/// of the web app. It is written into a temporary folder and zipped; the share sheet then hands the file on.
extension AppModel {
    /// All notebooks (not those in the trash), or the given one; nil with a message when it could not be made. Locked notebooks are left out unless one is asked for by name.
    func exportOpenFormat(only notebook: Notebook? = nil) async -> URL? {
        let fileManager = FileManager.default
        let root = fileManager.temporaryDirectory.appendingPathComponent("SchoolNotesExport-\(UUID().uuidString)", isDirectory: true)
        defer { try? fileManager.removeItem(at: root) }
        do {
            try fileManager.createDirectory(at: root, withIntermediateDirectories: true)
            var notebooks: [Notebook]
            if let notebook {
                notebooks = [notebook]
            } else {
                notebooks = try await store.allNotebooks().filter { !$0.locked }.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
            }
            var listed: [(id: UUID, title: String, path: String)] = []
            var used = Set<String>()
            for book in notebooks {
                var folder = OpenFormat.folderName(for: book)
                while !used.insert(folder).inserted { folder += "-x" }
                let path = "notebooks/\(folder)"
                listed.append((book.id, book.title, path))
                try await write(book, to: root.appendingPathComponent(path, isDirectory: true))
            }
            try write(OpenFormat.manifest(notebooks: listed, now: Date()), under: root)
            try write(ExportFile(path: "README.txt", data: Data(OpenFormat.readme.utf8)), under: root)

            let name = notebook.map { OpenFormat.slug($0.title) } ?? "school-notes"
            let zip = fileManager.temporaryDirectory.appendingPathComponent("\(name).zip")
            try? fileManager.removeItem(at: zip)
            try fileManager.zipItem(at: root, to: zip, shouldKeepParent: false, compressionMethod: .deflate)
            return zip
        } catch {
            self.notice = "Der Export konnte nicht erstellt werden."
            return nil
        }
    }

    private func write(_ book: Notebook, to directory: URL) async throws {
        let pages = try await store.pages(notebookID: book.id)
        var exported: [ExportPage] = []
        var fileNames: [UUID: String] = [:]
        func keep(_ asset: UUID?) throws {
            guard let asset, fileNames[asset] == nil, let data = AssetFiles.data(for: asset) else { return }
            let name = asset.uuidString.lowercased() + "." + OpenFormat.fileExtension(for: data)
            fileNames[asset] = name
            try write(ExportFile(path: "files/" + name, data: data), under: directory)
        }
        for page in pages {
            let objects = try await store.objects(pageID: page.id)
            exported.append(ExportPage(page: page, strokes: try await store.strokes(pageID: page.id), objects: objects))
            switch page.content {
            case .scan(let asset): try keep(asset)
            case .pdf(let asset, _): try keep(asset)
            case .drawing: break
            }
            try keep(page.customPaper?.assetID)
            for object in objects { try keep(object.assetID) }
        }
        try keep(book.cover?.assetID)
        let folder = tree.path(to: book.subjectID ?? UUID()).map(\.name)
        for file in OpenFormat.files(notebook: book, folder: folder, pages: exported, fileNames: fileNames) { try write(file, under: directory) }
    }

    private func write(_ file: ExportFile, under directory: URL) throws {
        let target = directory.appendingPathComponent(file.path)
        try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
        try file.data.write(to: target, options: .atomic)
    }
}
