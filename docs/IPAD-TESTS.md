# What to try on the iPad

For the owner. Each phase lists what could only be checked on a real iPad. Tick a line when it works; when it does not, write down what you saw and tell the
lead chat. Button names are quoted as the app shows them (German).

Installable now: the `latest` pre-release of this repository, built from `main`. It contains phase A and phase B.

## Before the first test

1. On the server, finish the first setup: the code is in the container log, in the line `FIRST SETUP`.
2. On the iPad, add this source in SideStore: `https://github.com/Juloc/school-notes/releases/download/latest/source.json`, then install School Notes.
3. Open the app and sign in: "Anmelden", then the sign-in window or the code/QR from the web page "Geräte".
4. In the web administration, set a passphrase for backups ("Sicherungen"). Without it, no copy goes to the NAS or to Google Drive.

## Phase A: reliability

- [ ] **Sign out keeps everything.** Turn off Wi-Fi, write on a page, turn Wi-Fi on, and sign out at once. The question names how many changes are only on
      the iPad. Choose "Erst abgleichen". After signing in again, the writing is there.
- [ ] **Trash for pages.** Delete a page in the page grid. It shows in the trash under its notebook and comes back with "Zurückholen".
- [ ] **No Paperless button** anywhere.
- [ ] **"Was ist neu"** shows once after the update, and again under Einstellungen.
- [ ] **Earlier state.** In a notebook, erase a few strokes, then open "Früherer Stand". The list offers a moment "vor den Änderungen". Reset to it: the
      strokes are back. Reset again to the newest moment: the erase is back.

## Phase B: writing

- [ ] **Undo after a highlighter.** Write some text, draw a highlighter stroke over it, then press undo. The button does nothing or is greyed out, no stroke
      vanishes, and after reopening the notebook everything is there.
- [ ] **Lasso and the app going away.** Select strokes with the lasso, and while dragging send the app to the background. Come back: the strokes are there.
      Write a bit more, reopen the notebook: the new writing is there too.
- [ ] **Lasso switched off while dragging.** Same as above, but turn off "Auswahl" while dragging.
- [ ] **Lasso delete.** Select, "Löschen", then "Rückgängig" within six seconds: the strokes come back.
- [ ] **A free highlighter stays free.** Pick a highlighter in another colour from the system tool box and circle something: it stays a circle.
- [ ] **The eraser stays in the hand.** Pick the eraser in the tool box, scroll to the next page, erase there: it is still the eraser.
- [ ] **The pen bar on a new page.** Pick a coloured pen in the bar, scroll to a new page, write: the stroke has that colour.
- [ ] **Zoom window.** Open it: the frame on the page has the right size at once. Change the pen in the bar: the strip writes with the new pen. Search for
      a word written in the strip: it is found after a few seconds.
- [ ] **Tabs.** Open nine notebooks: the tab used longest ago closes.
- [ ] **Tool box and shapes.** The tool box has no Apple lasso. With "Formen begradigen" off, a held stroke stays as drawn.
- [ ] **Shapes.** With "Formen begradigen" on, draw a rough rectangle and hold the pen still at the end: it becomes a clean rectangle.

## Later phases

C (pages and order) and D (learning) come here once they are on `main`. Their test steps already stand in [STATE.md](STATE.md), in the sections of each
phase.
