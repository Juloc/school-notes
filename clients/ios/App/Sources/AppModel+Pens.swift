import Foundation
import JuNotesCore

/// The favourite pens (PLAN-1.0 B1), kept on this iPad.
extension AppModel {
    private static let pensKey = "favoritePens"

    static func loadPens() -> FavoritePens { FavoritePens.decode(UserDefaults.standard.data(forKey: pensKey)) }

    /// Puts the pen she used last into the hand of every page.
    func applyCurrentPen() {
        if let pen = favoritePens.current { ToolPicker.shared.use(pen) }
    }

    func selectPen(_ id: UUID) {
        favoritePens.select(id)
        savePens()
        applyCurrentPen()
    }

    func updatePen(_ pen: FavoritePen) {
        favoritePens.update(pen)
        savePens()
        if favoritePens.selected == pen.id { applyCurrentPen() }
    }

    /// A new pen at the end, like the one she has chosen now.
    func addPen() {
        let base = favoritePens.current ?? FavoritePens.standard.pens[0]
        let pen = FavoritePen(tool: base.tool, color: base.color, width: base.width, straight: base.straight)
        if favoritePens.add(pen) {
            favoritePens.select(pen.id)
            savePens()
            applyCurrentPen()
        }
    }

    func removePen(_ id: UUID) {
        favoritePens.remove(id)
        savePens()
        applyCurrentPen()
    }

    private func savePens() { UserDefaults.standard.set(favoritePens.encoded(), forKey: Self.pensKey) }
}
