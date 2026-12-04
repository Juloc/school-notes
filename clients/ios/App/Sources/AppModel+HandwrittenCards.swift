import JuNotesCore
import UIKit

/// Flashcards made of her own handwriting, without the AI (PLAN-1.0 D1): she selects the front with the lasso, then the back; the card holds two pictures.
extension AppModel {
    /// Keeps the picture like a scan, so it goes to the server and to her other devices. nil when it cannot be saved.
    private func keepPicture(_ image: UIImage) async -> UUID? {
        guard let jpeg = image.scaled(maxDimension: 1600).jpegData(compressionQuality: 0.85) else { return nil }
        let id = UUID()
        do {
            try AssetFiles.save(jpeg, id: id)
            try await store.registerAsset(id)
            return id
        } catch {
            notice = "Das Bild konnte nicht gespeichert werden."
            return nil
        }
    }

    func setCardFront(_ image: UIImage) async {
        if let id = await keepPicture(image) {
            await cancelCardFront()
            cardFrontImageID = id
            notice = "Vorderseite gemerkt. Wähle jetzt die Rückseite und tippe wieder auf das Symbol."
        }
    }

    /// The back is chosen: the card is made, in the subject of the notebook (or the first subject there is).
    func finishHandwrittenCard(back image: UIImage, pageID: UUID, subjectID: UUID?) async {
        guard let front = cardFrontImageID else { return }
        guard let subject = subjectID ?? activeSubjects.first?.id else {
            notice = "Lege zuerst ein Fach an. Karteikarten gehören zu einem Fach."
            return
        }
        // The front is taken now, before the await: a cancel that comes in while the back is saved must not delete the picture this card points to.
        cardFrontImageID = nil
        guard let back = await keepPicture(image) else {
            // no card was made: the front waits again for another try (unless a front was set meanwhile)
            if cardFrontImageID == nil { cardFrontImageID = front } else { await forgetPicture(front) }
            return
        }
        let card = Flashcard(subjectID: subject, front: "", back: "", sourcePageID: pageID, frontImageID: front, backImageID: back)
        await write { try await self.store.put(card) }
        cards = (try? await store.cards()) ?? cards
        notice = "Die Karteikarte liegt bei „Karteikarten“."
    }

    /// Drops the front that waits for its back (a cancel, another page or notebook, another account): its picture leaves this iPad and is not sent (review D5).
    /// Her handwriting stays on the page; only the copy for the card goes.
    /// `announce`: tell her when the drop was not her own cancel (page, notebook or account changed).
    func cancelCardFront(announce: Bool = false) async {
        guard let id = cardFrontImageID else { return }
        cardFrontImageID = nil
        if announce { notice = "Die Vorderseite der Karteikarte ist verworfen." }
        await forgetPicture(id)
    }

    /// Removes a picture the app made for a card from this iPad and from what is still to be sent. A copy already on the server stays there: the server has no way yet
    /// to delete a file (see docs/STATE.md, phase D).
    func forgetPicture(_ id: UUID) async {
        AssetFiles.delete(id)
        try? await store.forgetAsset(id)
    }
}
