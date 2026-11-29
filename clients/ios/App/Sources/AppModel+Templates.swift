import Foundation
import JuNotesCore
import PDFKit
import UIKit

/// The small collection of templates of her own (PLAN-1.0 C3): a PDF or a picture used as the paper of pages. The list is kept on this iPad; the file is kept like a scan
/// and goes to the server with the pages that use it, so the page looks the same on every device.
extension AppModel {
    private static let templatesKey = "paperTemplates"

    static func loadTemplates() -> PaperTemplates { PaperTemplates.decode(UserDefaults.standard.data(forKey: templatesKey)) }

    private func saveTemplates() { UserDefaults.standard.set(paperTemplates.encoded(), forKey: Self.templatesKey) }

    /// Reads a PDF or a picture from the files and adds it to the collection; nil (with a message) when it cannot be used.
    func importTemplate(from url: URL) async -> PaperTemplate? {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        guard let data = try? Data(contentsOf: url) else {
            notice = "\(url.lastPathComponent) konnte nicht gelesen werden."
            return nil
        }
        let isPDF = url.pathExtension.lowercased() == "pdf"
        let stored: Data
        if isPDF {
            // the server takes files up to 20 MB
            guard data.count <= 20 * 1024 * 1024, let document = PDFDocument(data: data), document.pageCount > 0 else {
                notice = "Aus \(url.lastPathComponent) lässt sich keine Vorlage machen. Die Datei ist kein PDF oder größer als 20 MB."
                return nil
            }
            stored = data
        } else {
            guard let image = UIImage(data: data), let jpeg = image.scaled(maxDimension: 2000).jpegData(compressionQuality: 0.85) else {
                notice = "Aus \(url.lastPathComponent) lässt sich keine Vorlage machen. Die Datei ist kein Bild."
                return nil
            }
            stored = jpeg
        }
        let id = UUID()
        do {
            try AssetFiles.save(stored, id: id)
            try await store.registerAsset(id)
        } catch {
            notice = "Die Vorlage konnte nicht gespeichert werden."
            return nil
        }
        let name = String(url.deletingPathExtension().lastPathComponent.prefix(60))
        let template = PaperTemplate(name: name.isEmpty ? "Vorlage" : name, paper: CustomPaper(assetID: id, isPDF: isPDF))
        paperTemplates.add(template)
        saveTemplates()
        return template
    }

    func removeTemplate(_ id: UUID) {
        paperTemplates.remove(id)
        saveTemplates()
    }

    func renameTemplate(_ id: UUID, to name: String) {
        paperTemplates.rename(id, to: name)
        saveTemplates()
    }
}
