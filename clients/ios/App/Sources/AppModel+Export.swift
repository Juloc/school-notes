import JuNotesCore
import UIKit
import ZIPFoundation

/// The open format on the iPad (PLAN-1.0 F2, docs/OPEN-FORMAT.md): her notebooks, all or one, as a ZIP that needs no program of ours to read. The same layout as the export
/// of the web app. It is written into a temporary folder and zipped; the share sheet then hands the file on. The reading, writing and zipping run off the main actor, so the
/// screen stays usable; the status line says where the export is.
extension AppModel {
    /// Only one export runs at a time (a second tap says so and does nothing).
    func beginExport(_ text: String) -> Bool {
        guard !exportActive else {
            notice = "Es läuft schon ein Export. Warte, bis er fertig ist."
            return false
        }
        exportActive = true
        exportProgress = text
        return true
    }

    func endExport() {
        exportActive = false
        exportProgress = nil
    }

    /// Progress from the task off the main actor; a message that arrives after the export ended is dropped.
    func reportExport(_ text: String) {
        if exportActive { exportProgress = text }
    }

    /// All notebooks (not those in the trash), or the given one; nil with a message when it could not be made. Locked notebooks are left out unless one is asked for by name.
    func exportOpenFormat(only notebook: Notebook? = nil) async -> URL? {
        guard beginExport("Export wird vorbereitet") else { return nil }
        defer { endExport() }
        do {
            // what lives in the model (the folder tree) is read here, on the main actor; the rest runs off it
            let notebooks: [Notebook]
            if let notebook {
                notebooks = [notebook]
            } else {
                let all = try await store.allNotebooks()
                notebooks = all.filter { !$0.locked }.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
            }
            var folders: [UUID: [String]] = [:]
            for book in notebooks { folders[book.id] = tree.path(to: book.subjectID ?? UUID()).map(\.name) }
            let store = store
            let name = notebook.map { OpenFormat.slug($0.title) } ?? "school-notes"
            let paths = folders
            let progress: @Sendable (String) -> Void = { [weak self] text in Task { @MainActor in self?.reportExport(text) } }
            return try await Task.detached(priority: .userInitiated) {
                try await OpenFormatWriter.zip(notebooks, folders: paths, store: store, name: name, progress: progress)
            }.value
        } catch is OpenFormat.Failure {
            self.notice = "Der Export konnte nicht erstellt werden: Die Beschreibung eines Hefts lässt sich nicht schreiben."
            return nil
        } catch {
            self.notice = "Der Export konnte nicht erstellt werden."
            return nil
        }
    }
}

/// Writes the files of the export and zips them. Not bound to the main actor: it reads the store (an actor) and the files of the device, and copies each file as it is
/// instead of holding it in memory.
enum OpenFormatWriter {
    static func zip(_ notebooks: [Notebook], folders: [UUID: [String]], store: SQLiteStore, name: String, progress: @Sendable (String) -> Void) async throws -> URL {
        let fileManager = FileManager.default
        let root = fileManager.temporaryDirectory.appendingPathComponent("SchoolNotesExport-\(UUID().uuidString)", isDirectory: true)
        defer { try? fileManager.removeItem(at: root) }
        try fileManager.createDirectory(at: root, withIntermediateDirectories: true)
        var listed: [(id: UUID, title: String, path: String)] = []
        var used = Set<String>()
        for (index, book) in notebooks.enumerated() {
            progress("Export: Heft \(index + 1) von \(notebooks.count)")
            var folder = OpenFormat.folderName(for: book)
            while !used.insert(folder).inserted { folder += "-x" }
            let path = "notebooks/\(folder)"
            listed.append((book.id, book.title, path))
            try await write(book, folder: folders[book.id] ?? [], store: store, to: root.appendingPathComponent(path, isDirectory: true))
        }
        try write(try OpenFormat.manifest(notebooks: listed, now: Date()), under: root)
        try write(ExportFile(path: "README.txt", data: Data(OpenFormat.readme.utf8)), under: root)

        progress("Export: Die Datei wird gepackt")
        let zip = fileManager.temporaryDirectory.appendingPathComponent("\(name).zip")
        try? fileManager.removeItem(at: zip)
        try fileManager.zipItem(at: root, to: zip, shouldKeepParent: false, compressionMethod: .deflate)
        return zip
    }

    private static func write(_ book: Notebook, folder: [String], store: SQLiteStore, to directory: URL) async throws {
        let pages = try await store.pages(notebookID: book.id)
        var exported: [ExportPage] = []
        var fileNames: [UUID: String] = [:]
        // A file of the device is copied as it is, named by its id (no hyphens, as in the web export) and the extension its first bytes tell.
        func keep(_ asset: UUID?) throws {
            guard let asset, fileNames[asset] == nil, AssetFiles.exists(asset) else { return }
            let source = AssetFiles.url(for: asset)
            let handle = try FileHandle(forReadingFrom: source)
            let head = (try? handle.read(upToCount: 8)) ?? Data()
            try? handle.close()
            let name = OpenFormat.fileName(for: asset, data: head)
            let target = directory.appendingPathComponent("files/" + name)
            try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? FileManager.default.removeItem(at: target)
            try FileManager.default.copyItem(at: source, to: target)
            fileNames[asset] = name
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
        for file in try OpenFormat.files(notebook: book, folder: folder, pages: exported, fileNames: fileNames) { try write(file, under: directory) }
    }

    private static func write(_ file: ExportFile, under directory: URL) throws {
        let target = directory.appendingPathComponent(file.path)
        try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
        try file.data.write(to: target, options: .atomic)
    }
}
