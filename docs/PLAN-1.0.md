# Plan bis School Notes 1.0

Der eine Plan des Projekts. Stand: 30.11.2026. Er vereint den früheren Umfang (`SCOPE.md`, Entscheidungen vom 24. und 25.11.2026) und den Plan bis 1.0
vom 28.11.2026 (nach der Recherche „Notiz-Apps im Vergleich“: GoodNotes und zwölf andere Apps, Lob und Klagen, was Schülerinnen wirklich nutzen).
Technische Einzelheiten stehen in [ARCHITECTURE.md](ARCHITECTURE.md), der heutige Stand in [STATE.md](STATE.md), die Funktionen in [STATUS.md](STATUS.md).

## Ziel

School Notes ist ein Notizbuch für mehrere Menschen. Es zeigt im Browser und auf iPad und iPhone dieselben Hefte, jede Person sieht nur die eigenen, und die
KI läuft über den gemeinsamen Zugang des Hubs. Es macht alles, was GoodNotes im Schulheft gut macht, **besser und einfacher**, ohne die Gründe, aus denen
Menschen GoodNotes verlassen: Preis- und Abo-Wechsel, eine Werkzeugleiste, die sich ständig ändert, aufgedrängte KI, Sync- und Kontofehler mit Datenverlust.
School Notes gewinnt durch **Verlässlichkeit**: nichts geht verloren, der Abgleichstand sagt die Wahrheit, die Bedienung bleibt ruhig.

## Name

**29.11.2026:** Das Projekt heißt **School Notes** (Entscheidung des Eigentümers; ersetzt `notes` aus Entscheidung 1). Das Repository heißt
`Juloc/school-notes`, auf dem iPad und im Browser steht „School Notes“, das Image wird `ghcr.io/juloc/school-notes`. Technische Namen bleiben, weil ein
Wechsel Daten oder die Verbindung kosten würde: Bundle-ID `app.junotes.ios`, Kennung der Quelle `app.junotes.source`, der Ordner der App auf dem iPad,
C#-Namensräume `JuNotes.*`, das Swift-Paket `JuNotesCore`, Datenbank und Benutzer `junotes`, `ConnectionStrings__JuNotes`, die Kennung `notes` bei der Basis
(Name des Sitzungs-Cookies) und `name` in `/api/v1/status` (eingefrorener Vertrag). Der lokale Ordner heißt noch `JuNotes` und zieht nach `school-notes`
um, wenn darin keine Sitzung läuft (agent rules C-18).

## Entscheidungen des Eigentümers

### Vom 24.11.2026

1. **Name und Umzug.** Server und Web ziehen schrittweise auf die gemeinsame Basis um; die Swift-Logik der App bleibt. (Name: siehe oben.)
2. **Ziele:** Web, iOS und eine Web-Verwaltung. Ein Windows-Programm kommt später.
3. **iOS ist eine App für iPad und iPhone.** Auf dem iPad mit Pencil, auf dem iPhone zum Lesen, Tippen und Scannen. Verteilung wie heute. Nur als Notiz für
   später: eine eigene Installationsquelle mit Selbst-Update.
4. **Im Browser geht alles außer den Feinheiten des Pencils:** Hefte, Seiten, Tippen, Scans, Suche, Lernhilfen und KI. Gezeichnet wird mit Maus, Finger
   oder Stift, ohne Druck, Neigung oder Radiergeste.
5. **Menschen:** der Eigentümer und die Familie, mehrere Personen mit eigenen Heften. Anmeldung über den Hub (JulOS) oder mit einem eigenen Konto. Jede
   Person sieht nur das Eigene; einzelne Hefte lassen sich teilen.
6. **Offline:** auf iOS ja (lokal arbeiten, später abgleichen), im Web nur online.
7. **KI: beides, sauber.** Mit Hub-Anbindung läuft alles über den KI-Zugang des Hubs, die eigene Codex-Brücke ist dann aus (nicht sichtbar an, keine
   doppelte Anmeldung). Ohne Hub bleibt die eigene Brücke. Der Weg über den Hub soll keine Token verschwenden: Grenzen pro Person und Tag, keine doppelten
   Anfragen, keine Anfragen im Hintergrund ohne Anlass, Abbruch beim Verlassen der Seite, sichtbare Nutzung. Der Hub zählt pro App, nicht pro Person;
   School Notes zählt selbst pro Person, das Budget der App im Hub ist die äußere Schranke.
8. **Verwaltung im Web:** Personen und Rollen (aus der Basis), KI-Profile und Grenzen, Sicherungen und Geräte mit Abgleichstand. **Die Schule gehört nicht
   in die Verwaltung.** Jede Person verbindet Stundenplan und Schul-Intranet mit ihrem eigenen Zugang, nur für sich. Präzisiert am 24.11.2026: „Eigene
   Anmeldung“ für den Stundenplan. Das **Schul-Intranet** ist **noch nicht entschieden**: Der Eigentümer sieht sich erst an, was es offiziell anbietet.

### Vom 25.11.2026

9. **Einspielen von Meilenstein 1 und 2 auf die laufende Installation: Ja** (erledigt).
10. **Die Hefte auf dem iPad gehören einer anderen Person der Familie als dem Eigentümer: Fall B1.** Diese Person schließt die Einrichtung ab und wird die
    erste Person mit der Rolle Administrator; der Eigentümer lädt sich danach selbst ein. Die alten Hefte und der gemeinsame App-Token gehören dieser Person.
    „Person hinter dem alten Token ändern“ und die Übergabe von Heften (ARCHITECTURE 10.4) werden nicht gebaut.
11. **Stundenplan:** der derzeit beste Weg der Anbindung; der Eigentümer kümmert sich selbst darum, dass es erlaubt ist (nur privat, zuerst als einzelner
    Test). Kein Aufruf gegen den echten Dienst, bevor er die Erlaubnis bestätigt hat **und** die Person sich selbst angemeldet hat.

### Vom 28.11.2026 (zum Plan bis 1.0)

12. **A6 Heft zurücksetzen:** Der Server bewahrt gelöschte Striche und Objekte 30 Tage auf und berechnet daraus den Stand zu einem Zeitpunkt; Zurücksetzen
    schreibt neue Änderungen. Kein Zurückspielen eines Datenbank-Abzugs.
13. **B4 eigenes Lasso** als Versuch (die Auswahl von PencilKit ist für Apps nicht zugänglich); **B1 Leiste oben**.
14. **Paperless entfällt, keine Mac-App.**

### Vom 29. und 30.11.2026

15. Nach der Prüfung festgelegt (Lead): Zurücksetzen ändert nur, was **jetzt** zum Heft gehört (verschobene Seiten bleiben, wo sie sind); ohne lesbare
    Passphrase gehen keine Kopien aufs NAS oder nach Google Drive; die App öffnet auf der zuletzt **angesehenen** Seite; „Formen begradigen“ hat einen
    Schalter (an); eine verschobene Seite behält ihre Größe; im Lernmodus sind alle Abdeckstreifen zu.
16. **Arbeitsweise (agent rules 1.2):** gebaut wird auf `dev`; ein Release (`dev` nach `main`, Tag, GitHub-Release) nur mit dem Ja des Eigentümers.

## Regeln für alles Schulische

1. **Die Person meldet sich selbst an,** in ihrer eigenen Einstellungsseite, mit ihren eigenen Händen. Niemand sonst tippt ihr Passwort, auch keine Sitzung
   und kein Test. Es gibt keinen gemeinsamen Schulzugang und nichts Schulisches in der Verwaltung; ein Administrator sieht nur „verbunden / nicht verbunden“,
   nie Zugangsdaten oder Inhalte.
2. **So wenig Geheimnis wie möglich.** Gibt es nach einer einmaligen Anmeldung ein dauerhaftes App-Geheimnis oder einen Token, dann liegt das Passwort nur
   für diesen einen Austausch im Speicher und wird nie gespeichert. Nur wenn es nachweislich nicht anders geht, liegt es je Person verschlüsselt (`SecretBox`
   der Basis, Schlüssel außerhalb der Datenbank). In beiden Fällen: nie in der Umgebung, nie im Protokoll, nie in einer Antwort der API, nie im Klartext in
   einer Sicherung; „Trennen“ löscht es sofort und endgültig; das Löschen der Person löscht es mit.
3. **Nur das Eigene der Person:** ihr Stundenplan (Zeiten, Fächer, Räume, Klassenbezeichnungen). Keine Schülerlisten, keine Noten, keine Nachrichten mit
   Schülernamen; keine Schülerdaten verlassen das System der Schule. Abgerufen wird sparsam (feste Abstände, kein Dauerabruf) und nur über die dokumentierte
   Schnittstelle des Dienstes.
4. **Das Schul-Intranet** ist ein eigener Fall: Hat es keine dokumentierte Schnittstelle, wäre „eigene Anmeldung“ dort das Auslesen von Seiten hinter der
   Anmeldung. Das bleibt ausgeschlossen, solange die Schule es nicht erlaubt hat. **Offener Punkt, ohne Entwurf und ohne Code.** Geplant wird nur, was es
   offiziell anbietet (Feed, Export, Kalender-Abo); der vorhandene Import-Code für Neuigkeiten bleibt unangetastet und inaktiv.
5. Schulname und Domain stehen nie in einem Repository (nur in der nicht eingecheckten `LOCAL.md`). Tests laufen gegen eine Attrappe, nie gegen den echten
   Dienst und nie mit echten Zugangsdaten.

Der heutige WebUntis-Client (`src/JuNotes.Backend/School/UntisClient.cs`) mit einem Zugang für alle und dem Passwort in der Umgebung (`School__Untis__*`)
verschwindet in dieser Form; bis Phase K bleibt er unangetastet und inaktiv.

## Regeln für Einfachheit (gelten für jede Scheibe)

1. Die App öffnet auf der zuletzt angesehenen Seite, der zuletzt benutzte Stift ist gewählt.
2. Ein neues Heft entsteht mit einem Tipp; Einsortieren, Cover und Papier kommen danach und haben gute Vorgaben.
3. Nichts erscheint ungefragt: keine Hinweise, keine KI-Knöpfe im Auswahlmenü, keine Werbung für Funktionen.
4. Die Werkzeugleiste ändert sich nicht ohne Grund. Neue Werkzeuge kommen an das Ende, nichts wandert.
5. Der Abgleichstand ist still, solange alles stimmt, und deutlich, wenn etwas hängt (er nennt, was fehlt).
6. Nie wird etwas Ungesichertes verworfen: nicht beim Abmelden, nicht beim Neuinstallieren, nicht bei einem Fehler des Servers.
7. Jede neue Version sagt in einem Satz, was sich in der Bedienung geändert hat („Was ist neu“).
8. Texte in der App sind kurz, deutsch, in der Du-Form, ohne „bitte“ und ohne Ausrufezeichen.

## Was bewusst draußen bleibt

- **Kein Neubau der iPad-Logik** (Datenhaltung, Abgleich, PencilKit) und **kein Umzug der Daten in ein anderes Format**; der Abgleich auf Strichebene bleibt.
- **Kein Offline im Web.**
- **Keine Schule in der Verwaltung**, kein gemeinsamer Schulzugang, kein Auslesen hinter der Schul-Anmeldung.
- **Keine Live-Zeiger** beim gemeinsamen Schreiben (H3 ist „fast live“).
- **Paperless.** Der Knopf in der App ist weg; der Server-Weg `/api/v1/export/paperless` bleibt, weil `/api/v1` nur wachsen darf, und ist ohne Einstellung
  aus. Später vielleicht eine eigene Papier-App der Familie.
- **Mac-App**, **Anki-/Quizlet-Import**, **Handschrift glätten**, Marktplatz, GIFs, getippte Textdokumente, Diagramm-Werkzeug, Besprechungs-Recorder,
  Kalender von Google oder Outlook, Abgleich über fremde Clouds.
- **Später:** Windows-Programm, eigene Installationsquelle mit Selbst-Update, Push-Nachrichten (brauchen ein Developer-Konto; es bleiben lokale
  Benachrichtigungen).

## Was es schon gibt

iPad: Ordner beliebig tief, Fächer, Cover, Hefte (Seiten oder Whiteboard), Papiere (liniert, kariert, gepunktet, Cornell, blanko, Checkliste, Wochenplan,
Zeilenabstände), automatische neue Seite, Papierkorb für Hefte und Seiten (30 Tage), Seitenraster, Favoriten, Stichwörter, Face-ID-Sperre,
Dokumentenkamera, Texterkennung mit Suche auf dem Gerät, PDF-Import und -Export, GoodNotes-Import (ZIP), Fotos, Textfelder, Sticker, Washi-Tape,
Sprachaufnahmen, Laserpointer, Karteikarten (SM-2), Quiz und Probetest per KI, Lernplan, Noten, „Heute“, lokale Erinnerungen, Abgleich auf Strichebene,
Statuszeile, Anmeldung mit eigenem Gerätschlüssel, dazu Phase A und B (unten).
Server und Web: Konten (Hub oder Passwort mit 2FA), Personen und Rollen, Geräte, lesende Web-App, Freigaben zum Lesen im Web, Verwaltung (KI-Profile,
Codex, Sicherungen, Sicherheitsprotokoll), nächtliche Sicherungen.

## Wie gebaut wird

- **Wer:** Die Lead-Sitzung (Opus) plant, prüft mit einem unabhängigen Helfer und mergt. Eine Bau-Sitzung (Sonnet) baut Scheibe für Scheibe in der
  Reihenfolge unten (agent rules C-20). Bleibt sie an einem Fehler hängen, gibt sie ihn an die Lead-Sitzung zurück.
- **Branches:** je Phase ein Branch `build/<phase>-<kurz>`. Geprüfte Phasen kommen auf `dev` (ohne zu fragen, C-04). Ein Release, also `dev` nach `main`
  mit Tag und GitHub-Release, und das Einspielen auf dem Server gibt es nur mit dem Ja des Eigentümers in der Lead-Sitzung. Vor jedem Push die Prüfung auf
  Privates (`git diff`), Commits mit der noreply-Adresse.
- **Regeln:** [CLAUDE.md](../CLAUDE.md), `~/.claude/CLAUDE.md` (agent rules) und [base/RULES.md](../base/RULES.md) gelten ohne Ausnahme. Besonders: `base/`
  nie anfassen; `/api/v1` nur additiv, die Vertragstests bleiben grün; jede neue Art, Hefte zu lesen oder zu schreiben, nennt ihren Besitzer und bekommt
  einen Test mit zwei Personen; keine neuen Pakete, kein Build-Schritt im Browser, keine neuen Geheimnisse in der Umgebung (Geheimnisse über
  Einstellungsseiten, verschlüsselt mit `SecretBox`); nichts Privates im Repository; Migrationen fortlaufend nummeriert, nie eine veröffentlichte ändern.
- **Lehren aus den Prüfungen von A bis D:** jede neue Asset-Referenz gehört in `referencedAssetIDs()` (sonst kommt die Datei auf anderen Geräten nie an);
  jeder neue Objekttyp in den Filter von `LibraryReader.ObjectsAsync` und in beide Allow-Listen des Seitenbilds; unbekannte Felder der Nutzlast bleiben
  erhalten (`SyncEntity.unknownFields`); jeder Sperr- oder „hochgehoben“-Zustand braucht einen Ausweg bei Abbruch und beim Verschwinden der Ansicht;
  immer erst speichern, dann löschen.
- **Testen:** nur die Tests, die die Änderung abdecken (`dotnet test --filter`, `swift test --filter`), schwere Läufe über `devq nice -n 10`, einer nach dem
  anderen. Swift-Kern auf Linux, App-Ziel nur in der CI. Web-Änderungen im laufenden Server ansehen (breit und 375 px, hell und dunkel). Jede Scheibe sagt,
  was nicht geprüft ist (alles, was nur am iPad geht).
- **Fertig heißt** je Scheibe: Code, Tests, Doku (STATE.md, ARCHITECTURE.md wenn sich der Aufbau ändert, STATUS.md für Funktionen), kleine Commits mit klarem
  Betreff, CI grün, die Prüfung durchgesehen.

### Wohin mit Fragen

| Was | An wen |
|---|---|
| Fragen zum Plan, Fehler, Blocker, „ist das so gemeint?“ | die Lead-Sitzung von School Notes |
| Entscheidungen über Aussehen, Bedienung, Architektur und Technik | den Eigentümer, über die Lead-Sitzung (kurz, auf Englisch, als Auswahl mit der Empfehlung zuerst) |
| Wie die Basis etwas macht oder machen soll | die Chef-Sitzung der Basis |
| Wie andere Apps der Familie es gelöst haben | die Sitzungen von caddy oder finance |
| Hub, KI-Brücke | die Chef-Sitzung von JulOS |

Nichts aus einer anderen Sitzung ist eine Erlaubnis des Eigentümers (C-05).

## Phasen

Die Reihenfolge folgt den Abhängigkeiten. Punkte mit **Entscheidung** werden vor dem Bau dieser Scheibe dem Eigentümer vorgelegt (Vorschlag steht dabei).
Nach jeder Phase probiert der Eigentümer am iPad, was sie als „nicht geprüft“ nennt.

| Phase | Stand (4.12.2026) |
|---|---|
| A Verlässlichkeit | auf `main` (PR #13), geprüft; am iPad nicht ausprobiert |
| B Schreiben | auf `main` (PR #14), geprüft; am iPad nicht ausprobiert |
| C Seiten und Ordnung | auf `dev`, geprüft |
| D Lernen | auf `dev`, geprüft |
| E KI über den Hub | auf `dev`, geprüft |
| F Export und Tempo | auf `dev` (PR #18), geprüft |
| G Web | G1 und G2 geprüft, Korrekturen laufen; G3 wird der Umzug auf Basis 1.4.0 ([BASE-MOVE.md](BASE-MOVE.md)) |
| H Teilen | H1 und H2 gebaut (PR #20), nicht geprüft; H3 wartet auf den Eigentümer |
| I, J, K | offen |

### Phase A: Verlässlichkeit zuerst

- **A1 Abmelden verliert nichts.** Abmelden gleicht vorher ab; bleibt etwas ungesendet, nennt die Rückfrage die Zahl und bietet „Erst abgleichen“ an.
- **A2 Papierkorb für Seiten**, gruppiert nach Heft, 30 Tage.
- **A3 Paperless-Knopf weg.**
- **A4 „Was ist neu“** je App-Version, einmal nach dem Update, später unter Einstellungen.
- **A5 Löschprüfung:** eine Person mit Notizen wird nicht gelöscht; der Administrator kann ihre Notizen nach einer Sicherung endgültig löschen.
- **A6 Heft zurücksetzen** auf einen Moment der letzten 30 Tage (Entscheidung 12 und 15).
- **A7 Sicherungen einstellen:** NAS-Ordner und Google Drive über eine Einstellungsseite, Passphrase und Drive-Zugang verschlüsselt, nie zurückgegeben.

### Phase B: Schreiben wie in GoodNotes, nur ruhiger

- **B1 Lieblingsstifte-Leiste** (bis zu fünf Stifte), **B2 gerader Textmarker** hinter der Schrift, **B3 Formen begradigen** (Stift am Ende halten),
  **B4 eigenes Lasso** (verschieben, Größe, Farbe, kopieren, löschen), **B5 Zoom-Fenster**, **B6 Tabs** für offene Hefte (höchstens neun).

### Phase C: Seiten, Papier und Ordnung

- **C1 Seitengrößen und Ausrichtung** (A4, A5, Letter, Bildschirm; hoch oder quer; je Heft und je Seite), **C2 Papier je Seite**, **C3 eigene Vorlagen**
  (PDF oder Bild, die Datei als Asset), **C4 Gliederung und Links**, **C5 Lesezeichen benennen und Mehrfachauswahl**, **C6 Seitenleiste mit Dateibaum**,
  **C7 Doppelseite für PDFs**.

### Phase D: Lernen mit der eigenen Handschrift

- **D1 Auswahl wird Karteikarte** (aus der Handschrift, ohne KI), **D2 Abdeckstreifen** (im Lernmodus alle zu), **D3 ein Schalter für alle KI-Funktionen**
  je Person, in App und Web.

### Phase E: KI über den Hub (früher Meilenstein 6)

- Anbindung an die KI-Brücke von JulOS nach Entscheidung 7: ein Schlüssel für die App in der Verwaltung (verschlüsselt, nie zurückgegeben); Modus Hub, wenn
  Verbindung, Schlüssel und Schalter stimmen, sonst die eigene Codex-Brücke, kein stiller Rückfall; Grenzen je Person und Tag, Abbruch, sichtbare Nutzung.

### Phase F: Export und Tempo

- **F1 Verlustfreier PDF-Export** (Vektor, Textebene, Gliederung als Lesezeichen, einzelne Seiten teilen), **F2 offenes Format** (ZIP mit JSON und SVG, auch
  im Web), **F3 Tempo als Tests** (Heft öffnen unter 0,5 s, Suche unter 0,2 s, Seite 700 wie Seite 1), **F4 Prüfliste deutsche Schrift** für den Eigentümer.

### Phase G: Web

- **G1 Handschriftsuche im Web** (der erkannte Text geht additiv in den Abgleich), **G2 im Browser schreiben** (früher Meilenstein 8).
- **G3 Neues Aussehen mit der aktuellen Basis.** Ersetzt durch den Umzug auf Basis 1.4.0 (4.12.2026): Plan, Schritte und offene Entscheidungen in
  [BASE-MOVE.md](BASE-MOVE.md). Jede Seite zuerst als Entwurf an den Eigentümer, dann bauen.

### Phase H: Teilen und gemeinsam schreiben

- **H1 Freigaben im Abgleich** (ARCHITECTURE 3a, Stufe 2): erst die nötige App-Änderung (Kinder beim Löschen mitnehmen, Lese-Marker an der Wurzel einer
  Freigabe, `accepted` auswerten statt Zeilen still zu verlieren, „Neu vom Server laden“), dann erscheinen freigegebene Hefte auch in der App.
- **H2 Schreibrecht.** Striche werden nur hinzugefügt oder gelöscht, daher keine Konflikte; jede Änderung trägt ihre Person; Test mit zwei und drei Personen.
- **H3 Gemeinsam schreiben fast live.** **Entscheidung** (Vorschlag): Der Server meldet neue Änderungen über eine offene Verbindung, die App holt sie dann
  wie immer; keine Live-Zeiger. Was die Basis für offene Verbindungen bietet, vorher mit ihr klären.

### Phase I: Ton synchron zu den Strichen

- Eine Aufnahme merkt sich die Zeit jedes Strichs; beim Abspielen leuchten die Striche nach, Tippen auf einen Strich springt an die Stelle. Abschrift auf
  dem Gerät, durchsuchbar. Vor der ersten Aufnahme ein Satz, dass Mitschüler und Lehrkraft gefragt werden müssen; Aufnahmen mit „Enthält Daten von Kindern“
  gehen nie an die KI.

### Phase J: iPhone (früher Meilenstein 7)

- Dieselbe App kompakt: Bibliothek, Hefte lesen, Text tippen, Tafel scannen, „Heute“, Karteikarten lernen. Ob es sich gut anfühlt, zeigt erst das Gerät.

### Phase K: Schule je Person (früher Meilenstein 4)

- **Stundenplan je Person, ohne Passwortfeld** (Entwurf in ARCHITECTURE.md 8): (a) der iCal-Link zuerst, (b) der Text des QR-Codes aus dem Profil nur nach
  ausdrücklichem Ja des Eigentümers (nicht offiziell beschrieben, Grauzone gegenüber den Geschäftsbedingungen des Herstellers). Beides je Person verschlüsselt,
  „Trennen“ löscht sofort, höchstens ein Abruf am Tag und einer auf Knopfdruck. Gebaut nur gegen Attrappen; **kein Aufruf gegen den echten Dienst**, bis
  der Eigentümer die Erlaubnis bestätigt hat und die Person sich selbst angemeldet hat. Der Stundenplan erscheint im Web erst hier.

## Frühere Meilensteine (24.11.2026)

| Meilenstein | Wo heute |
|---|---|
| 0 Aufräumen, Vertrag als Test einfrieren | erledigt |
| 1 Anmeldung und Personen aus der Basis, Besitzer je Zeile | erledigt |
| 2 Web-App als Seiten der Basis | erledigt |
| 3 Mehrere Personen und Teilen (Stufe 1, nur Web) | erledigt; Stufe 2 ist H1 |
| 4 Schule pro Person | Phase K |
| 5 Web-Verwaltung | erledigt (Sicherungen dazu in A7) |
| 6 KI über den Hub | Phase E |
| 7 iPhone-Layout | Phase J |
| 8 Zeichnen im Browser | G2 |

## Für den Eigentümer

- Ersteinrichtung auf dem Server (Einrichtungscode im Log, Zeile „FIRST SETUP“), Hub einrichten, App über SideStore installieren und anmelden, eine
  Passphrase für die Sicherungen setzen.
- Nach jeder Phase am iPad ausprobieren, was sie als „nicht geprüft“ nennt ([IPAD-TESTS.md](IPAD-TESTS.md)).
- Die offenen Entscheidungen (H3, G3-Entwürfe, Schul-Intranet) und die Erlaubnis für die Schule (Phase K).
- Jedes Release.
