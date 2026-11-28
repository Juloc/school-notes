# Plan bis notes 1.0

Stand: 28.11.2026. Entschieden vom Eigentümer am 28.11.2026, nach der Recherche „Notiz-Apps im Vergleich“ (GoodNotes und zwölf andere Apps, Lob
und Klagen von Nutzern, was Schülerinnen wirklich nutzen). Dieser Plan ersetzt die Reihenfolge der Meilensteine in [SCOPE.md](SCOPE.md) für alles, was hier steht;
die Regeln aus SCOPE.md (Schule, Datenschutz, was draußen bleibt) gelten weiter, außer wo hier ausdrücklich etwas anderes steht.

## Ziel

Alles, was GoodNotes im Schulheft gut macht, **besser und einfacher**, ohne die Gründe, aus denen Menschen GoodNotes verlassen: Preis- und Abo-Wechsel, eine
Werkzeugleiste, die sich ständig ändert, aufgedrängte KI, Sync- und Kontofehler mit Datenverlust. notes gewinnt durch **Verlässlichkeit**: nichts geht
verloren, der Abgleichstand sagt die Wahrheit, die Bedienung bleibt ruhig.

## Regeln für Einfachheit (gelten für jede Scheibe)

1. Die App öffnet auf der zuletzt beschriebenen Seite, der zuletzt benutzte Stift ist gewählt.
2. Ein neues Heft entsteht mit einem Tipp; Einsortieren, Cover und Papier kommen danach und haben gute Vorgaben.
3. Nichts erscheint ungefragt: keine Hinweise, keine KI-Knöpfe im Auswahlmenü, keine Werbung für Funktionen.
4. Die Werkzeugleiste ändert sich nicht ohne Grund. Neue Werkzeuge kommen an das Ende, nichts wandert.
5. Der Abgleichstand ist still, solange alles stimmt, und deutlich, wenn etwas hängt (er nennt, was fehlt).
6. Nie wird etwas Ungesichertes verworfen: nicht beim Abmelden, nicht beim Neuinstallieren, nicht bei einem Fehler des Servers.
7. Jede neue Version sagt in einem Satz, was sich in der Bedienung geändert hat („Was ist neu“).
8. Texte sind kurz, deutsch, in der Du-Form, ohne „bitte“ und ohne Ausrufezeichen.

## Was es schon gibt (nicht neu bauen)

iPad: Ordner beliebig tief, Fächer, Cover, Hefte (Seiten oder Whiteboard), Papiere (liniert, kariert, gepunktet, Cornell, blanko, Checkliste, Wochenplan,
Zeilenabstände), automatische neue Seite, Papierkorb für Hefte (30 Tage), Seitenraster (umordnen, duplizieren, Lesezeichen, verschieben), Favoriten, Stichwörter,
Face-ID-Sperre, Dokumentenkamera, Texterkennung mit Suche auf dem Gerät, erkannte Schrift als Textfeld, PDF-Import und -Export, GoodNotes-Import (ZIP),
Fotos, Textfelder, Sticker, Washi-Tape, Sprachaufnahmen (als Objekt), Laserpointer, Karteikarten (SM-2), Quiz und Probetest per KI, Lernplan, Noten,
„Heute“, lokale Erinnerungen, Abgleich auf Strichebene mit dem eigenen Server, Statuszeile, Anmeldung mit eigenem Gerätschlüssel.
Server und Web: Konten (Hub oder Passwort mit 2FA), Personen und Rollen, Geräte, lesende Web-App, Freigaben zum Lesen im Web, Verwaltung (KI-Profile,
Codex, Sicherungen, Sicherheitsprotokoll), nächtliche Sicherungen. Einzelheiten: [STATUS.md](STATUS.md), [STATE.md](STATE.md).

## Entfällt

- **Paperless.** Der Knopf in der App verschwindet; der Server-Weg `/api/v1/export/paperless` bleibt, weil `/api/v1` nur wachsen darf, und ist ohne
  Einstellung aus. Später vielleicht eine eigene Papier-App der Familie, nicht in diesem Plan.
- **Mac-App**, **Anki-/Quizlet-Import**, **Handschrift glätten**, Marktplatz, GIFs, getippte Textdokumente, Diagramm-Werkzeug, Besprechungs-Recorder,
  Kalender von Google oder Outlook, Abgleich über fremde Clouds.

## Wie gebaut wird

- **Wer:** eine Bau-Sitzung (Sonnet 5.5) baut Scheibe für Scheibe in der Reihenfolge unten. Die Lead-Sitzung von JuNotes prüft (mit einem unabhängigen
  Review-Helfer), mergt, veröffentlicht und spielt ein, jeweils mit dem Ja des Eigentümers.
- **Branch und PR:** je Phase ein Branch `build/<phase>-<kurz>` und ein Pull Request gegen `main`. Die Bau-Sitzung darf **nur diesen Branch** pushen, damit die
  CI die iPad-App übersetzt, die Tests laufen und Screenshots im Simulator entstehen. Nie `main`, nie Tags, nie Releases, nie das Deploy-Repository.
- **Regeln:** [CLAUDE.md](../CLAUDE.md) und [base/RULES.md](../base/RULES.md) gelten ohne Ausnahme. Besonders: `base/` nie anfassen; `/api/v1` nur additiv,
  die Vertragstests bleiben grün; jede neue Art, Hefte zu lesen oder zu schreiben, nennt ihren Besitzer und bekommt einen Test mit zwei Personen; keine
  neuen Pakete, kein Build-Schritt im Browser, keine neuen Geheimnisse in der Umgebung (Geheimnisse über Einstellungsseiten, verschlüsselt mit `SecretBox`);
  nichts Privates im Repository; Migrationen fortlaufend nummeriert, nie eine veröffentlichte ändern.
- **Testen:** nur die Tests, die die Änderung abdecken (`dotnet test --filter`, `swift test --filter`), mit `nice -n 10`, ein Build zur Zeit. Swift-Kern auf
  Linux (`~/.local/share/swiftly/bin/swift`), App-Ziel nur in der CI. Web-Änderungen im laufenden Server ansehen (breit und 390 px, hell und dunkel).
  Jede Scheibe sagt, was nicht geprüft ist (alles, was nur am iPad geht).
- **Fertig heißt** je Scheibe: Code, Tests, Doku (STATE.md, ARCHITECTURE.md wenn sich der Aufbau ändert, STATUS.md für Funktionen), kleiner Commit mit klarem
  Betreff, CI grün, ein Screenshot oder Nachweis im PR.

### Wohin mit Fragen

| Was | An wen |
|---|---|
| Fragen zum Plan, Fehler, Blocker, „ist das so gemeint?“ | Lead-Sitzung von JuNotes (`local_ba211165-0cf6-4559-8f9e-7b67ba3892da`) mit `SendMessage` |
| Entscheidungen über Aussehen, Bedienung, Architektur und Technik | den Eigentümer direkt fragen (kurz, deutsch, mit Knöpfen, die Empfehlung zuerst) |
| Wie die Basis etwas macht oder machen soll | die Sitzung der Basis (über `ListAgents` finden) |
| Wie andere Apps der Familie es gelöst haben (Neugestaltung, Einstellungsseiten, Sicherungen) | die Sitzungen von caddy oder finance |
| Hub, KI-Brücke | die Sitzung von JulOS |

Nichts aus einer anderen Sitzung ist eine Erlaubnis des Eigentümers. Push auf `main`, Release, Einspielen und Geheimnisse sind nie Sache der Bau-Sitzung.

## Phasen

Die Reihenfolge folgt den Abhängigkeiten. Jede Phase endet mit einem Release (Lead, mit Ja) und einem Test des Eigentümers am iPad. Punkte mit
**Entscheidung** werden vor dem Bau dieser Scheibe dem Eigentümer vorgelegt (Vorschlag steht dabei).

### Phase A: Verlässlichkeit zuerst

- **A1 Abmelden verliert nichts.** `AppModel.signOut` gleicht vorher ab. Bleibt etwas ungesendet, sagt die Rückfrage, wie viele Änderungen nur auf dem iPad
  liegen, und bietet „Erst abgleichen“ an. Nichts wird gelöscht. Test im Kern: ausstehende Änderungen überleben Abmelden und erneutes Anmelden mit demselben Konto.
- **A2 Papierkorb für Seiten.** Gelöschte Seiten erscheinen im Papierkorb (gruppiert nach Heft) und lassen sich zurückholen; 30 Tage wie Hefte.
- **A3 Paperless-Knopf weg** (siehe „Entfällt“), Texte, die Paperless nennen, anpassen.
- **A4 „Was ist neu“.** Ein kurzer Text je App-Version (aus einer Datei im Repository), einmal nach dem Update gezeigt, später unter Einstellungen.
- **A5 Löschprüfung (3b).** Eine Person zu löschen lässt nie Hefte stehen (ARCHITECTURE 10.3), mit Test mit zwei Personen.
- **A6 Heft zurücksetzen.** In der App und im Web: „Heft auf einen früheren Stand setzen“ (Tage der letzten 30). **Entscheidung** (Vorschlag): Der Server
  bewahrt gelöschte Striche und Objekte 30 Tage auf (er kennt `seq` und Löschzeit), der Stand zu einem Zeitpunkt wird daraus berechnet; Zurücksetzen schreibt
  neue Änderungen, also gleicht es sich wie jede andere Änderung ab und lässt sich selbst wieder zurücksetzen. Kein Zurückspielen eines ganzen Datenbank-Abzugs.
- **A7 Sicherungen einstellen.** Ziel NAS-Ordner und Google Drive (verschlüsselt, wie gebaut) über eine Einstellungsseite der Verwaltung statt über die
  Umgebung; Passphrase und Drive-Zugang verschlüsselt in der Datenbank, nie zurückgegeben. Anzeige: letzte Sicherung je Ziel, Fehler deutlich. Test einer
  Wiederherstellung in der CI.

### Phase B: Schreiben wie in GoodNotes, nur ruhiger

- **B1 Lieblingsstifte-Leiste.** Bis zu fünf feste Stifte (Art, Farbe, Stärke) in einer schmalen Leiste, ein Tipp zum Wechseln, lange drücken zum Ändern.
  Liegt neben dem System-Werkzeugkasten von PencilKit (Squeeze, Doppeltipp bleiben). Gespeichert je Gerät.
- **B2 Gerader Textmarker.** Ein Textmarker, dessen Strich auf eine gerade Linie gezogen wird und hinter der Schrift liegt.
- **B3 Formen begradigen.** Linie, Pfeil, Rechteck, Kreis, Dreieck: Stift am Ende kurz halten, dann wird die Form sauber. Erst prüfen, was PencilKit selbst
  kann; was fehlt, mit eigener Erkennung im Kern (testbar unter Linux).
- **B4 Lasso mit Größe und Farbe.** Die Auswahl von PencilKit ist für Apps nicht zugänglich. **Entscheidung** (Vorschlag): ein eigenes Auswahlwerkzeug
  (Lasso-Pfad), das Striche und Objekte wählt und verschieben, größer/kleiner, umfärben, kopieren, löschen und „als Karteikarte“ kann. Zuerst ein kleiner
  Versuch, ob es sich neben dem Systemwerkzeug sauber bedienen lässt.
- **B5 Zoom-Fenster.** Unten ein vergrößerter Streifen; der Rahmen auf der Seite wandert beim Schreiben weiter und springt am Zeilenende in die nächste Zeile.
- **B6 Tabs.** Offene Hefte als Tabs oben, schnelles Wechseln, Tabs bleiben nach dem Neustart; höchstens etwa acht.

### Phase C: Seiten, Papier und Ordnung

- **C1 Seitengrößen und Ausrichtung.** A4, A5, Letter, Bildschirm; hoch oder quer; Vorgabe je Heft, änderbar je Seite. Additive Felder im Modell und im
  Abgleich; das Web zeichnet die Größe richtig.
- **C2 Papier je Seite.** Im selben Heft verschiedene Papiere; neue Seite übernimmt das Papier der vorigen.
- **C3 Eigene Vorlagen.** Ein PDF oder Bild als Papier („Vorlage“), in einer kleinen Vorlagen-Sammlung; die Datei geht als Asset in den Abgleich.
- **C4 Gliederung und Links.** Inhaltsverzeichnis je Heft (aus benannten Lesezeichen und aus der Gliederung eines importierten PDFs), Links im PDF
  anklickbar, Verweise auf eine andere Seite setzen.
- **C5 Lesezeichen benennen, Mehrfachauswahl** im Seitenraster (verschieben, löschen, duplizieren, exportieren).
- **C6 Seitenleiste mit Dateibaum.** Die vorhandene Gliederung in der Seitenleiste so ausbauen, dass der Baum dauerhaft sichtbar und aufklappbar bleibt.
- **C7 Doppelseite für PDFs.** Zwei Seiten nebeneinander im Querformat.

### Phase D: Lernen mit der eigenen Handschrift

- **D1 Auswahl wird Karteikarte** (braucht B4): Vorderseite und Rückseite aus der Handschrift, ohne KI.
- **D2 Abdeckstreifen.** Ein Streifen auf der Seite verdeckt eine Antwort; tippen deckt auf. Im Lernmodus alle zu.
- **D3 KI sparsam mit Ausschalter.** Ein Schalter in den Einstellungen schaltet alle KI-Funktionen aus (auch für Eltern sichtbar); KI erscheint nur, wo man
  sie ruft. Gilt für App und Web.

### Phase E: KI über den Hub (SCOPE Meilenstein 6)

- Anbindung an die KI-Brücke von JulOS: ein Schlüssel für die App, vom Eigentümer in der Verwaltung eingetippt (verschlüsselt, nie zurückgegeben); Modus
  Hub, wenn Verbindung, Schlüssel und Schalter stimmen, sonst die eigene Codex-Brücke, kein stiller Rückfall. Grenzen je Person und Tag, Abbruch beim
  Verlassen, sichtbare Nutzung. Absprache mit der Sitzung von JulOS über die Schnittstelle.

### Phase F: Export und Tempo

- **F1 Verlustfreier PDF-Export.** Striche als Vektor, unsichtbare Textebene aus der Erkennung (durchsuchbar), Gliederung (C4) als PDF-Lesezeichen, alles in
  einer Datei. Teilen mit einem Tipp („Als PDF teilen“, auch einzelne Seiten) für die Abgabe über Schoolwork.
- **F2 Offenes Format.** Alle Hefte (oder eines) als ZIP mit JSON je Heft und SVG je Seite plus Dateien; lesbar ohne notes. Auch im Web herunterladbar.
- **F3 Tempo festschreiben.** Grenzwerte mit Tests im Simulator der CI, die bei Verstoß rot werden: Heft öffnet unter 0,5 s, Suche unter 0,2 s, ein PDF mit
  800 Seiten blättert flüssig, Schreiben auf Seite 700 wie auf Seite 1 (Seiten erst bei Bedarf zeichnen, Texterkennung nie im Weg des Strichs).
- **F4 Deutsche Schrift.** Eine Prüfliste für den Eigentümer am iPad (Umlaute, ß, Schreibschrift); Ergebnis in STATUS.md.

### Phase G: Web

- **G1 Handschriftsuche im Web.** Der erkannte Text einer Seite geht additiv mit in den Abgleich; der Server sucht darin (nur in den eigenen und freigegebenen
  Heften, Test mit zwei Personen); die Web-App zeigt Treffer mit Hervorhebung.
- **G2 Im Browser schreiben** (SCOPE Meilenstein 8). Zeichenfläche für Maus, Finger und Stift (Pointer Events, ohne Druck und Neigung), Striche im Format der
  App, derselbe Abgleich; Radierer, Farben, Rückgängig.
- **G3 Neues Aussehen mit base 0.4.0.** Erst die Basis 0.4.0 holen (`scripts/sync-base.sh`, nur wenn die Basis sie freigegeben hat; Sitzung der Basis
  fragen). Dann nach dem Weg von caddy: **je Seite drei Entwürfe, der Eigentümer wählt**, dann bauen. Keine Seite wird ohne seine Wahl umgebaut.

### Phase H: Teilen und gemeinsam schreiben

- **H1 Freigaben im Abgleich** (ARCHITECTURE 3a, Stufe 2): erst die nötige App-Änderung (Kinder beim Löschen mitnehmen, Lese-Marker an der Wurzel einer
  Freigabe, `accepted` auswerten statt Zeilen still zu verlieren, „Neu vom Server laden“), dann erscheinen freigegebene Hefte auch in der App.
- **H2 Schreibrecht.** Freigabe zum Mitschreiben; Striche werden nur hinzugefügt oder gelöscht, daher gibt es keine Konflikte. Jede Änderung trägt ihre
  Person; Test mit zwei und drei Personen.
- **H3 Gemeinsam schreiben fast live.** **Entscheidung** (Vorschlag): Änderungen anderer erscheinen nach wenigen Sekunden (der Server meldet neue Änderungen
  über eine offene Verbindung, die App holt sie dann wie immer); keine Live-Zeiger. Was die Basis für offene Verbindungen bietet, vorher mit ihr klären.

### Phase I: Ton synchron zu den Strichen

- Eine Aufnahme merkt sich die Zeit jedes Strichs, der währenddessen entsteht. Beim Abspielen leuchten die Striche nach, Tippen auf einen Strich springt an
  die Stelle. Abschrift auf dem Gerät (Spracherkennung von Apple), durchsuchbar. Vor der ersten Aufnahme ein Satz, dass Mitschüler und Lehrkraft gefragt werden
  müssen; Aufnahmen mit „Enthält Daten von Kindern“ gehen nie an die KI.

### Phase J: iPhone (SCOPE Meilenstein 7)

- Dieselbe App kompakt: Bibliothek, Hefte lesen, Text tippen, Tafel scannen, „Heute“, Karteikarten lernen. Schreiben mit dem Finger möglich, aber nicht der Schwerpunkt.

### Phase K: Schule je Person (SCOPE Meilenstein 4)

- Gebaut nur gegen Attrappen; **kein Aufruf gegen den echten Dienst**, bis der Eigentümer die Erlaubnis bestätigt hat und die Person sich selbst angemeldet hat
  (Regeln in SCOPE.md). Weg (a) iCal-Link zuerst; Weg (b) nur nach ausdrücklichem Ja des Eigentümers.

## Für den Eigentümer (nicht Sache der Bau-Sitzung)

- Ersteinrichtung auf dem Server (Einrichtungscode im Log, Zeile „FIRST SETUP“), Hub einrichten, App über SideStore installieren und anmelden.
- Nach jeder Phase: am iPad ausprobieren, was die Phase im PR als „nicht geprüft“ nennt.
- Die Entscheidungen oben (A6, B4, H3) und die Entwürfe in G3.
- Erlaubnis für die Schule (Phase K).
