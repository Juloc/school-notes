# Übergabe: Stand und nächster Schritt

Stand: 24.11.2026. Diese Seite ist für jede Sitzung, die hier weitermacht. Sie enthält keine privaten Angaben; Adressen, Schulname und Servereinträge stehen in
`docs/LOCAL.md` (nicht eingecheckt). Ausführlicher Stand der Funktionen: [STATUS.md](STATUS.md). Plan des Umzugs: [PLAN-1.0.md](PLAN-1.0.md) und
[ARCHITECTURE.md](ARCHITECTURE.md).

## Umzug auf die Basis, Scheibe 5: Testhelfer (5.12.2026, Branch `migrate-1.0`)

Ziel: Die Datenbanktests richten Konten ein, melden an und verwalten Personen über die Basis 1.x; sie scheitern nur dort, wo ein Endpunkt noch nicht eingehängt ist (Scheibe 6).

- **Befund:** Die Helfer waren schon auf 1.x umgestellt (`AdminHost.SignedInPersonAsync` legt die Person mit `UserStore` und die Sitzung mit `SessionStore` an und setzt das Cookie `notes_sid`; `PersonDeleteTests` löscht über `/people/{id}/delete` und `/confirm` mit Formular-Token). Von den 104 Fehlern des GitHub-Laufs 47517939879 kamen fast alle von den **nicht eingehängten Web-Endpunkten** (404 statt 200/401/403), nicht von den Helfern.
- **Getan:** `SecurityFindingsTests.The_person_behind_the_token...` löscht zuerst die Hefte der Person (Veto `JN001 person.has_notes`, DECISIONS 18), dann die Person. `DoorsTests`: `/api/setup/status` gibt es nicht mehr, die Prüfung geht über `/sign-in` (leitet auf `/setup`); der Test ohne Kopfzeile nimmt die Seite `/sign-out` statt `/api/auth/logout`; die Prüfung "Token öffnet keine Seite der Basis" läuft jetzt auf echten 1.x-Seiten (`/people`, `/account`, `/settings/installation`, `/files/export`) als eigener Test, der Rest bleibt auf `/api/web/v1/...`.
- **Noch rot (erwartet, Scheibe 6):** alle Tests, die `/api/web/v1/...` (WebApi, WriteApi, SharesApi, DevicesApi/Koppeln, DevicesAdminApi, AdminApi, BackupSettingsApi, AiHubApi) aufrufen: `WebApiTests`, `WriteTests`, `SharesTests`, `DeviceTests`, `DevicesAdminTests`, `AdminApiTests`, `BackupSettingsTests`, `AiHubTests`, `AiSwitchTests`, `NotebookHistoryTests`, `HandwritingSearchTests`, `OwnerTests` (Web-Teile), `PersonDeleteTests` (Teile mit `/api/web/v1/admin/people/...`), `SecurityFindingsTests` (Anspruch über `/api/web/v1/folders`), `DoorsTests.The_instance_token_opens_nothing_outside_api_v1`. Sie bleiben rot und werden nicht übersprungen; sie werden grün, wenn Scheibe 6 die Dienste bringt.
- **Nicht geprüft:** Die Änderungen an `DoorsTests` (die genaue Antwort der Basis auf einen Post ohne Token an `/sign-out`, und die Seiten ohne Sitzung) laufen erst im GitHub-Lauf, hier gibt es keine Datenbank.

## Umzug auf die Basis, Scheibe 1 (5.12.2026, Branch `migrate-1.0`)

Scheibe 3 der Reihenfolge in [BASE-MOVE.md](BASE-MOVE.md). Nichts gemergt, nichts auf dem Server.

- **Getan:** `base/` ist eine Kopie von base `dev` (2.0.0-dev.1, Schicht-Layout 1.x), gemacht mit `scripts/migrate-1.0.sh --head --force` (`--force`, weil `autocrlf` die Zeilenenden der Kopie ändert; der Inhalt ist gleich geprüft). Bericht: [migration-1.0.md](migration-1.0.md). .NET 10 überall (`Directory.Build.props`, Testprojekt, Dockerfile; die Workflows lesen `global.json`). `/api/v1` (V1Door) ist wie zuvor eingehängt; dort und in `SharedToken.cs` gilt `ctx.ClientIp()`.
- **Nicht eingehängt und nicht kompiliert:** `WebApi`, `WriteApi`, `DevicesApi`, `SharesApi`, `DevicesAdminApi`, `AdminApi`, `BackupSettingsApi`, `AiHubApi` (`Api/*.cs`, per `Compile Remove` in `JuNotes.Frontend.csproj`; der Code bleibt auf der Platte und wird in Scheibe 6 zum Dienst). Sie brauchen `ApiGuard`, `RequireRole`, `ctx.Person()`, die es in 1.x nicht mehr gibt. In 1.x ist eine nicht eingehängte Tür sicher, eine eingehängte ohne Wächter nicht. Auch `PublicPaths` (Google-Rückweg) ist weg; `FreshSecondFactor.CheckAsync` nimmt die Personen-ID als Parameter (ersetzt in Scheibe 8).
- **Tests:** `ExportTests.cs` (per `Compile Remove`) und ein Test in `DoorsTests.cs` (`#if SLICE6_WEB_ENDPOINTS`) sind ausgeschlossen, weil sie die ausgehängten Web-Endpunkte oder `Base.Web.SecurityHeaders` brauchen. Weitere Datenbanktests, die `/api/web/v1` aufrufen, kompilieren, schlagen aber mit Datenbank fehl; sie sind nicht geprüft.
- **Offen / nächste Schritte:** Scheibe 6 ff. (Scheibe 3 ist getan: Rollen, Texte, `app.css`, altes Web gelöscht) (Person löschen und die Endpunktliste sind in Scheibe 2 getan, siehe unten) `dotnet test` läuft nicht: `global.json` verlangt Microsoft.Testing.Platform (xunit.v3), das Testprojekt nutzt noch xunit 2 (Umstellung ist ein Paketwechsel, braucht ein Ja); bis dahin `dotnet vstest <dll>`.
- **Fund für die Basis:** `migrate-1.0.sh` erwartet `..\..ase\...` mit Backslashes in der Projektdatei; mit Schrägstrichen bricht es ab (hier vorab umgestellt). Es lief rund 25 Minuten unter Windows.

## Umzug auf die Basis, Scheibe 2 (5.12.2026, Branch `migrate-1.0`)

Sicherheit zuerst, vor den Seiten. Nichts gemergt, nichts auf dem Server.

- **Getan:** (1) Person löschen: der alte Pfad-Wächter `PersonDeleteGuard` ist weg. Ersatz ist ein **Notbehelf** (Kommentar "STOPGAP for base BeforeDeletePerson (C-14)"): die Migration `0017_person_delete_veto.sql` legt einen `before delete`-Trigger auf `users` (`junotes_before_delete_person`). Hat die Person Zeilen in `entities` (auch gelöschte) oder Dateien in `assets`, schlägt das Löschen mit SQLSTATE `JN001` fehl und nichts ändert sich; sonst werden im selben Statement ihre Gerätetoken widerrufen und ihre Koppelcodes gelöscht. Der Trigger sitzt am Ende jedes Löschwegs der Basis, auch beim erneuten Lauf unter `/confirm` (dort sieht eine Pfadprüfung nichts). `PersonDeleteVeto.EnsureInstalledAsync` hält den Start an, wenn der Trigger fehlt; die Middleware `PersonDeleteVetoRefusal` macht aus der Ablehnung `409 person.has_notes`. Ein Gerät allein hindert das Löschen nicht mehr, es wird widerrufen. Wie es entscheidet und wo es greift: [BASE-MOVE.md](BASE-MOVE.md), "The person-delete veto as built". (2) `EndpointListTests`: jeder eingehängte Endpunkt muss eine Seite oder ein Dienst der Basis sein (Seiten und Teile aus den Klassen, `RawDoors`, `[ServiceEndpoint]`, Live-Streams, Dateien des Kits), die Tür `/api/v1` oder in einer benannten Liste mit Grund stehen (die alten Adressen als Weiterleitung, `/health/live`, `/health/ready`); eine Liste, die nicht mehr eingehängte Einträge enthält, ist auch rot. Der reine Teil (ein fremder Endpunkt wird gefunden; jeder Eintrag der Liste hat einen Grund) lief grün; die Prüfung am laufenden Host braucht die Datenbank.
- **Tests:** `PersonDeleteTests` neu für den Weg der Basis (Formular an `/people/{id}/delete` mit Form-Token, Wiederholung über `/confirm` mit `resume`): mit Heften oder Dateien abgelehnt, auch beim Wiederholen; ohne Hefte gelöscht, Gerät widerrufen und an `/api/v1` mit 401 abgelehnt; Gerät einer anderen Person arbeitet weiter; Startprüfung. Der Test, der alle Löschstellen im Quelltext der Basis zählte, ist entfernt (er prüfte den Pfad-Wächter).
- **Nicht geprüft:** Alle Datenbanktests dieser Scheibe sind geschrieben und kompiliert, aber **nicht gelaufen** (kein `JUNOTES_TEST_DB` hier): sie laufen auf GitHub oder in der Nacht. Das Formular-Token, die Wiederholung unter `/confirm` und der genaue Rückgabewert der Basis (303 auf `/people`) sind nach dem Vorbild der Tests der Basis geschrieben, nicht ausgeführt. Die Migration `0017` ist nicht gegen eine echte Datenbank gelaufen (ein Test mit `CreateCurrentAsync` hat keine Tabelle `users`; dort überspringt sie den Trigger). Keine Seite für die Ablehnung: die Antwort ist nur JSON `409`. Die Tests der Hefte-Löschen-Wege (`/api/web/v1/admin/...`) bleiben bis Scheibe 6 rot, weil die Endpunkte ausgehängt sind.
- **Für die Basis:** der Trigger geht weg, sobald die Basis `BeforeDeletePerson` in der Transaktion des Löschens anbietet (eine neue Migration löscht ihn).

## Umzug auf die Basis, Scheibe 3 (5.12.2026, Branch `migrate-1.0`)

Rollen, Texte, Stilblatt und das alte Web (Schritt 4 der Reihenfolge in [BASE-MOVE.md](BASE-MOVE.md)). Nichts gemergt, nichts auf dem Server.

- **Rollen** (`Program.cs`, Rechte in `Data/Perm.cs`): `notes.read`, `notes.write`, `notes.ai`, `notes.admin`. `admin` hält alle (und `base.people`, `base.settings`), `member` hat read, write, ai (gleiche Id, die Personen behalten ihre Rolle), neu `child` hat read und write, **ohne** `notes.ai` (Entscheidung 13: so begrenzt die Besitzerin die KI für ein Kind). Noch nichts prüft `notes.ai`: das kommen die Dienste und die Werkzeuge in Scheibe 6 und 9.
- **Menü** (`Places` in `Program.cs`): Bibliothek `/`, Suche `/search`, Karten `/cards`, Noten `/grades`, Verwaltung `/admin` (nur `notes.admin`), Einstellungen `/settings` (Seite der Basis, im Fuß). **Die Seiten `/`, `/search`, `/cards`, `/grades`, `/admin` gibt es noch nicht** (Scheibe 6); bis dahin führen die Plätze ins Leere. Die alten Adressen `/Notes`, `/Admin`, `/Admin/Profiles`, `/Admin/Backups`, `/Notes/{id}` leiten auf `/` und `/admin` (vorher auf `/#/...` der alten Web-App); `/Admin/Codex` entfiel mit der Codex-Brücke.
- **Texte:** 307 Schlüssel je Sprache (vorher 358). Weg: alles zur eigenen Codex-Brücke (Entscheidung 12), zu den Hub-Einstellungen (jetzt Seiten der Basis), die Code-Felder der alten Zweitfaktor-Abfrage (jetzt Step-up der Basis) und `err.ai.hub_url`/`person_limit`. `ai.*` heißt jetzt `app.ai.*` (`ai.title` gab es in der Basis auch; der Start bricht bei doppelten Schlüsseln ab). Kein Schlüssel kommt mehr in einer der Text-Dateien der Basis (Base.Ui, Base.Web) vor, geprüft mit einem Skript. Neu `nav.search`. Das deutsche „Bitte“ ist raus. Schlüssel für Seiten aus Scheibe 6 (Bibliothek, Heft, Seite, Karten, Noten, Teilen, Geräte, Verwaltung, Schreiben) sind erhalten; Seiten, die sie brauchen, ergänzen sie.
- **Stilblatt** (`Assets/app.css`, die eingebettete Datei; ein Farbwert: `--accent-hue`): `.sheet` heißt `.paper`, `.tile.notebook` heißt `.notebook-tile`, `.code` heißt `.pair-code`, `.pre` heißt `.plain`; `.chips`, `.cluster.between`, `.section-title` und `details.card` entfallen (die Kit hat sie). Cover, Papier, Tafel, Kartenseite, Treffer (`mark`) und das Schreiben im Browser bleiben für Scheibe 6.
- **Gelöscht:** `wwwroot/app.js`, `pages/` (admin, aiswitch, applogin, devices, draw, history, library, shares, study, util), `i18n/`, `index.html`, `sw.js` (der Service Worker der Basis übernimmt, sonst hätte der alte die alte Hülle ausgeliefert), das alte `wwwroot/app.css` und `manifest.webmanifest` (die Basis macht ihn aus der App-Definition). **Geblieben:** `icon.svg`, `icon-maskable.svg` (die eigene Grafik gewinnt gegen die der Basis; PNGs zeichnet die Basis nicht aus einer eigenen SVG, siehe GUIDE „Installable“).
- **Für Scheibe 6 aus der Git-Geschichte** (Stand `3712bf2`, `git show 3712bf2:src/JuNotes.Frontend/wwwroot/pages/<Datei>`): `draw.js` (Schreiben im Browser: Pointer Events, Striche, Rückgängig) lässt sich ohne Bauschritt als kleine Datei neben der Schreib-Seite weiterverwenden; `util.js` hatte eine zweite Kopie der SVG-Erlaubnisliste, die entfällt (die Seite schreibt das Bild vom Server, `SvgAllowList`).
- **Tests:** `WebPagesTests` (prüfte die gelöschten Skripte) und der Service-Worker-Test in `DoorsTests` entfallen; der Test der Seitenlisten in `SvgAllowListTests` und die Seitenprüfung in `SharesTests` auch (die Serverseite wird weiter geprüft). Neu: `EndpointListTests.The_texts_of_the_kit_the_base_and_the_app_load_together_without_a_clash` (ohne Datenbank: lädt die Texte aller drei Teile, so wie der Start). Die Liste der erlaubten Weiterleitungen folgt den neuen Zielen.
- **Nicht geprüft:** das laufende Menü im Browser (keine Seiten da), dass ein Kind die KI nicht erreicht (kein Dienst prüft `notes.ai` schon), Aussehen von `app.css` (keine Seite nutzt es).

## Umzug auf die Basis, Scheibe 4 (5.12.2026, Branch `migrate-1.0`)

Die Antwort mit Dateien (Schritt 7 der Reihenfolge in [BASE-MOVE.md](BASE-MOVE.md)). Nichts gemergt, nichts auf dem Server, keine Seiten (die kommen später).

- **Notbehelf** (`Service/Files/FileAnswer.cs`, eine Datei, im Kopf "STOPGAP for base file answer (C-14)"): ein eingeloggter Mensch bekommt Bytes über die Sitzung der Basis. Die Basis kennt nichts Vergleichbares (ihre Dienste antworten nur JSON, ein nicht gelisteter Pfad ist in 1.x ungeschützt). `MapFile(pattern, permission, reader)` bildet einen `GET` nach: `RequestScope`, Cookie der Sitzung, `ResolveCallerAsync` (erneuertes Cookie wird weitergegeben), kein Cookie `401`, `scope.Allows("notes.read")` sonst `403`, Lese-Verbindung zurück an den Pool, dann erst der Leser. **Die Besitzerprüfung macht der Leser** (er bekommt den Menschen; fremd, nicht geteilt und nicht da sind dieselbe `404`). Auf jeder Antwort (auch einer Ablehnung): `nosniff`, `Content-Security-Policy: default-src 'none'; …` (SVG: nur `data:`-Bilder, kein Skript, `sandbox`), `Cache-Control: private, no-store`, der Typ nur aus einer Liste von fünf, `Content-Disposition` mit einem Namen, den der Teil selbst aus `[A-Za-z0-9._-]` baut. Die genaue Gestalt für die Basis steht in BASE-MOVE.md, "The file answer as built".
- **Vier Verwendungen** (`Service/Files/FileEndpoints.cs`, `GET /files/...`, alle `notes.read`): `assets/{id}` (eigene Datei oder eine, die in einem mit mir geteilten Heft vorkommt **und** dem Teilenden gehört), `pages/{id}` (das Seitenbild als SVG; eigene Seite oder Seite eines geteilten Hefts), `notebooks/{id}/cover` (Bild des Covers, eigen oder geteilt; ein Cover nur aus Farben hat keins: `404`), `export` und `notebooks/{id}/export` (ZIP, nur eigene Hefte, ein Export je Person gleichzeitig `429 export.running`, 2 GB wie vorher `413 export.too_large`, Datei im Temp-Ordner, danach gelöscht).
- **Seitenbild** (`Service/Files/PagePicture.cs`): Ausgabe des Renderers durch `SvgAllowList` wie früher; dann kommt jedes Bild der Seite (Foto, Sticker) als `data:`-Adresse **in** das SVG (nur JPEG und PNG des Besitzers, höchstens 40 Bilder und 12 MB; sonst ein graues Kästchen), damit das SVG nie eine Adresse lädt. `PagePicture.LoadsNothing` ist die Prüfung dafür (kein Skript, kein `on…`, kein `href` außer einem `data:`-Bild, kein `url(…)`).
- **Eingehängt** in `Program.cs` (`app.MapFileAnswers()`); die fünf Adressen stehen mit Grund in der Liste `AllowedOutsideTheBase` von `EndpointListTests`, ein reiner Test hält Liste und `FileEndpoints.Routes` gleich.
- **Tests:** `FileAnswerTests` (rein, ohne Datenbank): Namen, genaue Kopfwerte je Typ, Typ außerhalb der Liste, der Wächter auf einem kleinen Host mit dem echten `RequestScope` und einem falschen Sitzungsleser (ohne Sitzung `401` und der Leser läuft nicht, ohne `notes.read` `403`, mit `200` und erneuertem Cookie, ein fremder Name erreicht den Kopf nicht), Seitenbild lädt nichts. `FileAnswerDatabaseTests` (Datenbank, zwei Menschen und ein dritter): eigene Datei 200 mit den Köpfen; geteilte Datei 200 für Bea, 404 nach dem Zurücknehmen; Adas private Datei und eine Datei, die ein geteiltes Heft nennt, die aber Cleo gehört, 404 für Bea; ohne Anmeldung 401; Seitenbild ohne Skript und ohne fremde Adresse, Bilder innen; Cover; Export (Bea bekommt nichts von Ada), ein Export zugleich.
- **Ergebnis:** `dotnet test --filter "FileAnswer|EndpointList|SvgAllowList"` mit `heavy.sh`: 88 grün, 0 rot, 10 Datenbanktests übersprungen (9 in `FileAnswerDatabaseTests`, 1 in `EndpointListTests`).
- **Nicht geprüft:** die Datenbanktests sind geschrieben und kompiliert, aber **nicht gelaufen** (kein `JUNOTES_TEST_DB` hier). Kein Browser: dass ein `<img src>` das SVG mit seinen `data:`-Bildern und die Cover-Datei in der echten Seite zeigt, ist ungeprüft (es gibt noch keine Seite). Die Grenze von 2 GB und der Abbruch mitten im Export sind nicht getestet (es braucht eine große Datei). Die Texte `err.export.running` und `err.export.too_large` fehlen noch (die Seite, die den Export anstößt, ergänzt sie). Fragen an die Basis: `no-store` und `frame-ancestors` (siehe BASE-MOVE.md).
## The move to the base (5 Dec 2026, parked at 92 % of the weekly limit)

The move runs on branch `migrate-1.0` (draft PR #22, worktree `.claude/worktrees/migrate`); its own `docs/STATE.md` has the slices. Done there: slice 1
(migrate-1.0.sh, .NET 10, web JSON unmapped, `/api/v1` unchanged), 2 (person-delete veto, endpoint-list test), 3 (roles incl. "child", texts, app.css,
old web app deleted), 4 (file answer stopgap), 5 (tests on base 1.x). GitHub: the `/api/v1` contract tests are green; 101 tests fail, all of them web
endpoints that slice 6 maps again. **Next:** slice 6, the web endpoints as base services with their kit pages, one area at a time (library and search,
shares, devices and pairing, admin, writing in the browser), then step-up, AI on HubAi, the iPad sign-in window, Google Drive, MCP tools (BASE-MOVE.md).

## Handover for the move to the new PC (4 Dec 2026, evening)

Everything is pushed; nothing waits only on the old machine except `docs/LOCAL.md` (private, never in the repo: the owner copies it by hand).

- **`dev`:** phases A to F (F merged as PR #18). The move plan to the base: [BASE-MOVE.md](BASE-MOVE.md); the phase table in [PLAN-1.0.md](PLAN-1.0.md).
- **`build/g-web` (PR #19, against `dev`, tip `caff4a3`):** G1 search and G2 writing in the browser. Re-review done: the seven old findings fixed. The last
  two commits fix the re-review's new findings (palm after a pause, a repeated restore, a stuck pointer, "Fertig", one notebook by id, a read-only share
  test, the body-limit test); **they are not tested yet** (the helper was stopped). Also `91ce55f`: the claim test no longer races with the claim that signing in
  starts. Next: run `WriteTests`, `WebApiTests`, `ApiContractTests` and `node --check`, look at CI, then merge into `dev`.
- **`build/h-teilen` (PR #20, tip `0a63e82`):** H1 and H2 (shares in the sync, write shares). Not reviewed. H3 waits for the owner. Next after G: review
  (server, sync, iPad, security only; the web part is rebuilt in the move), then merge.
- **Then:** the move to the base (BASE-MOVE.md). News of 4 Dec: there is no base 1.5; apps build on base `dev`, a missing part is a marked stopgap sent to
  the base chief, base releases once as 2.0.0. The owner's new way: build straight to 1.0 on `dev`, UI from the kit without a mockup round, one big
  question round (collected by the JulOS chief), releases only with the owner's yes.
- **Open decisions** for the owner: the twelve at the end of BASE-MOVE.md, H3, and the school intranet (decision 8).
- Old worktrees `fix-a`, `fix-b` and `clever-austin-47c8e5` held only pushed branches; they can go (C-21).

## Aufräumen: To-do vom 29.11.2026 (noch nicht begonnen)

Vom Eigentümer über die Sitzung „base: Chef“ (Aufräumen aller Repositorys). **Erst bauen, wenn der Eigentümer es freigibt**; es bauen höchstens zwei
Sitzungen gleichzeitig. Der Bau bis 1.0 stand vom 29. bis 30.11. still („Alles anhalten“) und geht seit dem 30.11. auf `dev` weiter (Stand je Phase in
[PLAN-1.0.md](PLAN-1.0.md)).

Für jedes Projekt:
- README nach DOC-01 bis DOC-05 (`base/docs/RULES.md`): Produktseite auf Englisch in den Worten der Nutzer; Bildschirmfotos mit erfundenen Daten in
  `docs/screenshots/`, gemacht von einem Skript (Beispiel: `calendar/dev/screenshots.sh`); Arbeitsnotizen in `docs/`. Bei jedem Release die README neu
  lesen, Bildschirmfotos erneuern, wenn sich Sichtbares geändert hat, und ein GitHub-Release mit Hinweisen für Nutzer aus `CHANGELOG.md`.
- Commits nur als `Juloc <25334456+Juloc@users.noreply.github.com>`.
- Nirgends Privates (Beispiele: `example.com`, `192.0.2.x`).
- Actions per Commit-Hash festgemacht (OPS-06); Dependabot monatlich, ein gebündelter PR je Art.
- Neu seit Basis 0.4.12: Compose wirklich minimal (App ohne `environment`; Datenbank nur `POSTGRES_PASSWORD`; eine vorhandene Datenbank behält
  `BASE_DB`, `TZ` kann weg; die Datenbank bekommt nie einen Port). `base/LESSONS.md` lesen und `docs/LESSONS.md` führen. Namen in kebab-case. Fehlt ein
  gemeinsamer Teil: Notlösung, der Basis sagen, übergeben. Versionen live nachschlagen. Dem Eigentümer auf Englisch antworten, jede Runde endet mit
  „Other important / What you need to know / Open questions“.

Für School Notes:
- Noch nicht durchgegangen.
- 6 offene Dependabot-PRs: den PR auf Npgsql 11 schließen, nicht mergen (Entscheidung des Eigentümers für die Basis: Npgsql bleibt auf 10, .NET 10 LTS);
  das Update der JWT-Bibliothek und die Updates der Actions übernehmen.
- Actions sind nicht per Hash festgemacht (OPS-06), einige sind Hauptversionen zurück (`checkout` v4 statt v7, `download-artifact` v4 statt v8).
- Die README ist deutsch und beschreibt den Aufbau: nach DOC-01 bis DOC-05 neu schreiben, mit den Bildschirmfotos in `docs/screenshots/` (vorher auf
  echte Daten prüfen).
- Die Kopie der Basis ist 0.3.4, zwölf Releases zurück (Basis ist 0.4.12).
- Der lokale Ordner heißt noch `JuNotes`; nach der neuen Namensregel `school-notes` (umziehen, wenn in dem Ordner keine Sitzung läuft).

## Phase A des Plans bis 1.0 (28.11.2026, Branch `build/a-verlaesslichkeit`, PR gegen `main`)

Gebaut, pro Punkt in einem Commit. Entscheidungen des Eigentümers vom 28.11.2026: **A6** wie im Plan vorgeschlagen, Zeitpunkt nach **Tag und Uhrzeit**; **A7** Google Drive über **„Mit Google anmelden“** (nicht Werte eintippen).

- **A1** `AppModel.syncBeforeSignOut` gleicht ab und liefert die Zahl der ungesendeten Änderungen; `SignOutCheck` (Kern) formuliert die Rückfrage; Knöpfe „Erst abgleichen“ / „Trotzdem abmelden“. Nichts wird gelöscht. Test `SignOutTests` (ausstehende Änderungen überleben Abmelden und Anmelden mit demselben Konto).
- **A2** `SQLiteStore.trashedPages`, `Trash.pageGroups` (nach Heft, neueste zuerst, mit der Nummer der Seite), `TrashView` mit zwei Abschnitten, `purgeTrash` räumt auch Seiten nach 30 Tagen. Ein Heft, das endgültig weg ist, zeigt seine Seiten nicht mehr.
- **A3** Knopf, `sendToPaperless`, der Paperless-Client im Kern und seine Tests sind weg; `/api/v1/export/paperless` bleibt (additiv-Regel) und ist ohne Einstellung aus. `NotebookTitle` zog in eine eigene Datei um.
- **A4** `clients/ios/JuNotesCore/Sources/JuNotesCore/Resources/whats-new.json` (ein Satz je Version, neueste zuerst; **beim nächsten Release den Eintrag der Version anpassen**, heute steht `0.5.0`), `WhatsNew.toShow`, Blatt nach dem Update, Abschnitt unter Einstellungen. Der erste Start überhaupt zeigt nur den Eintrag der laufenden Version.
- **A5** `PersonDeleteGuard` (nach dem Wächter der Basis, erkennt den Weg `DELETE /api/people/{id:guid}` über den gewählten Endpunkt, nicht über die Schreibweise) antwortet 409 `person.has_notes`, solange die Person Zeilen, Dateien oder Gerätetoken hat. `PersonNotes` zählt und löscht (unter der Sperre des Abgleichs, mit Zahlen zur Bestätigung; ein Hochladen legt seine Datei unter derselben Sperre, geteilt, ab, damit kein Löschen dazwischen eine Datei ohne Zeile zurücklässt; eine Datei, die sich danach nicht löschen lässt, hält den Eintrag `person.notes_deleted` nicht auf); `GET/POST /api/web/v1/admin/people/{id}/notes[/purge]`, vorher eine Sicherung von Hand, nicht für die eigenen Hefte. Test `PersonDeleteTests` (Zwei-Personen-Tests, dazu liest ein Test alle Wege der Basis, die `users` löschen: genau zwei Stellen, davon eine die Reste einer nie fertigen Ersteinrichtung). Seite: Knopf „Hefte löschen“ je Person unter Verwaltung, Geräte, mit zwei Rückfragen.
- **A6** Migration `0013_history.sql`: `entities.changed_at`, Tabellen `entity_history` (frühere Fassungen, per Auslöser bei jeder inhaltlichen Änderung) und `notebook_resets`. `NotebookHistory` (Server) liest den Stand zu einem Zeitpunkt aus beiden Tabellen und schreibt das Zurücksetzen als **neue Änderungen** (Eltern vor Kindern, neue `seq`); ein gelöschter Strich kommt als **neuer Strich** zurück (Striche werden nur hinzugefügt oder gelöscht), Seiten und Objekte mit derselben id. Wege: Web `GET/POST /api/web/v1/notebooks/{id}/history|reset`, App (additiv) `GET/POST /api/v1/notebooks/{id}/history|reset`; nur das eigene Heft (sonst 404). Zeitpunkte: ein Zeitraum ohne Pause von fünf Minuten ist ein Zeitpunkt, ein Zurücksetzen steht für sich (damit es sich selbst zurücksetzen lässt); der älteste angebotene Zeitpunkt ist der Stand kurz vor der ersten Änderung im Fenster, wenn das Heft da schon stand (ohne Änderungen gezählt), damit ein ruhiges Heft mit einem einzigen Versehen von heute zurückkann; `HistoryWorker` räumt Fassungen über 30 Tage ab. Test `NotebookHistoryTests`. Web: Knopf „Früherer Stand“ am Heft; App: „Früherer Stand“ im Kontextmenü des Hefts. **Grenzen:** Ungesendetes auf dem iPad wird vor der Liste abgeglichen, was danach dort geschrieben wird, liegt über dem Stand; ein Zurücksetzen berührt nur, was **jetzt** zum Heft gehört: eine Seite, die nach dem Zeitpunkt aus einem anderen Heft hereinkam, bleibt mit allem, was darauf steht; eine Seite, die nach dem Zeitpunkt in ein anderes Heft ging, bleibt dort und wird nicht angefasst (auch ihre Striche nicht); Zeiten vor der Migration 0013 gelten als „schon immer da“.
- **A7** `BackupSettings` (NAS-Ordner, Passphrase, Drive; in den Instanz-Einstellungen der Basis unter eigenen Schlüsseln `notes.backup.*`, Geheimnisse mit `SecretBox`, nie zurückgegeben) und `IBackupMirrorSource`: der Server liest die Ziele bei jeder Sicherung neu; was die Seite nicht gesetzt hat, kommt weiter aus der Umgebung (Anzeige „kommt noch aus der Umgebung“). Die Seite schickt nur, was geändert wurde, und der Server nimmt einen Wert, der nur der angezeigte aus der Umgebung ist, nicht als Änderung: wer nur die Passphrase speichert, holt NAS und Drive nicht aus der Umgebung auf die Seite. **Ohne Passphrase keine Kopie nach außen** (Entscheidung vom 29.11.2026): ist keine gesetzt oder lässt sich die gespeicherte nicht entschlüsseln (etwa nach einem neuen `secret.key`), geht nichts an NAS oder Drive; das Protokoll warnt, das Sicherheitsprotokoll bekommt bei jeder Sicherung `backup.copies_held`, die Seite zeigt es rot, und die Sicherung auf dem Server läuft weiter. Die Passphrase lässt sich nur ersetzen, nicht löschen. Jede Änderung braucht einen frischen Code des zweiten Faktors (wie beim gemeinsamen Token), damit eine gestohlene Sitzung die Sicherungen nicht umleiten kann. „Mit Google verbinden“: Code-Fluss mit PKCE, Bereich `drive.file` (der Server sieht nur, was er selbst anlegt, und legt den Ordner `notes-Sicherungen` an), Rückkehradresse `/api/backup-drive/callback` (öffentlich, bewusst **außerhalb** von `/api/web/v1`, weil das Sitzungs-Cookie `SameSite=Strict` ist; sie tut nur etwas mit dem Zustand eines von einem Administrator gestarteten Ablaufs im selben Browser per Lax-Cookie, einmal, binnen 10 Minuten). Das Ergebnis des letzten Kopierens je Ziel mit Zeit bleibt über Neustarts. Test `BackupSettingsTests` mit Attrappe für Google; der Wiederherstellungstest (`pg_restore` in eine leere Datenbank) braucht `pg_dump` 18 und läuft deshalb nur in der CI.
- **Für den Eigentümer, Google Drive einrichten:** In der Google Cloud eine OAuth-App „Webanwendung“ anlegen, die auf der Seite gezeigte Weiterleitungsadresse eintragen, Client-ID und Geheimnis auf der Seite eintippen, speichern, „Mit Google verbinden“.
- **Nicht geprüft:** alles am iPad; Google gegen den echten Dienst; die echte `pg_restore`-Probe auf dieser Maschine (hier `pg_dump` 17, die CI hat 18); in der Seite „Geräte“ wird die Zeile einer Person bei 390 px abgeschnitten („0 Ger…“).

## Phase H des Plans bis 1.0: Teilen und gemeinsam schreiben (30.11.2026, Branch `build/h-teilen`, abgezweigt von `build/g-web`)

H1 und H2 sind gebaut; **H3 (fast live) wartet auf die Entscheidung des Eigentümers.** Migrationen `0015_share_write.sql` und `0016_page_departures.sql`. **Die App-Teile sind nur übersetzt (CI) und im Kern getestet, nie am iPad; die SQLite-Tests laufen nur im Mac-Lauf der CI.**

- **H1 Freigaben im Abgleich** (ARCHITECTURE 3a, Stufe 2, Weg „neu stempeln“): Beim Teilen bekommen das Heft, seine Seiten und was darauf liegt eine neue `seq` (unter der Sperre des Abgleichs), so findet der Pull der Empfängerin sie mit ihrem einen Merker. `SyncService.PullAsync` liefert ihr eigene Zeilen **und** Wurzel, Seiten, Striche und Objekte der mit ihr geteilten Hefte (Besitzerin aktiv, Freigabe gültig); die Wurzel kommt ohne Ordner (`parentId` leer) und mit `sharedBy` (Name) und `shareMode` (`read`/`write`) in der Nutzlast, für die Besitzerin bleibt alles wie es war. Entziehen schreibt `shares.revoked_seq`; der nächste Pull der Empfängerin bringt **eine** Löschung der Wurzel mit `{"sharedRevoked":true}`, die App entfernt dann Heft, Seiten, Striche, Objekte, Suchtext und Wartendes. Eine Seite, die in ein geteiltes Heft verschoben wird (oder hinaus), nimmt ihre Striche und Objekte in der Reihenfolge mit. Löscht die Verwaltung die Hefte einer Person, werden ihre Freigaben **entzogen** (nicht gelöscht), damit die Geräte der Empfängerinnen es erfahren. Dateien: `GET/HEAD /api/v1/assets/{id}` gibt auch eine Datei, die in einem mit ihr geteilten Heft vorkommt und der Besitzerin gehört (`ShareStore.OwnerOfSharedAssetAsync`). App (Kern): `Notebook.sharedBy`, `isShared`, `canWrite` (aus den erhaltenen unbekannten Schlüsseln), `SharedNotebooks.mayWrite`/`isRevocation`; `SQLiteStore.write` verwirft, was die Freigabe nicht erlaubt (nie die Wurzel, im Lese-Heft nichts), `apply` entfernt ein entzogenes Heft, ein geteiltes Heft im Papierkorb der Besitzerin steht nicht in ihrem; `SyncEngine.refused` zählt, was der Server nicht angenommen hat (`accepted`), die Statuszeile sagt es mit „Neu vom Server laden“ (Rückfrage, Abbrechen ist die Vorgabe, nennt die Zahl; danach ist das Gerät leer und lädt neu). App (Bildschirme): Kachel „von Name“ bzw. „von Name · nur lesen“, Kontextmenü ohne Name, Cover, Verschieben, früheren Stand und Papierkorb; im Heft ein Streifen, wem es gehört; im Lese-Heft zeichnet der Stift nicht, Einfügen, Objekte, Lasso, Zoom, neue Seite und Seitenmenü fehlen.
- **H2 Schreibrecht:** `shares.mode` ist `read` oder `write`; Web: im Dialog „Darf sie oder er … nur lesen / mitschreiben“, je Person „Mitschreiben erlauben“ bzw. „Nur lesen lassen“ (Protokoll `share.mode_changed`; die Wurzel bekommt eine neue `seq`, damit die App es erfährt). Push: eine Änderung an Zeilen der Besitzerin geht nur, wenn sie Seite, Strich oder Objekt **in** einem zum Schreiben geteilten Heft ist, nie die Wurzel, nie aus dem Heft hinaus, nie etwas, das eine Datei nennt (`assetID`; die Datei der Schreibenden könnte die Besitzerin nicht lesen); sie wird als Zeile der **Besitzerin** gespeichert. Eine neue Seite mit Strichen in einem Stapel geht zusammen. **Jede Änderung trägt ihre Person** (`entities.changed_by`, auch in `entity_history`). Web: „Schreiben“ auch auf einer zum Schreiben geteilten Seite (`WriteApi` fragt die Freigabe bei jeder Anfrage). App: im Schreib-Heft fehlen Foto, Sprachaufnahme und Scannen (Dateien). Tests: `ShareSyncTests` (drei Personen: Lesen, Weiterschreiben, Neu-Stempeln, Entziehen und Neuteilen, Grenzen des Schreibens, Wechsel des Modus, verschobene Seite, Dateien), `SharesTests` angepasst, `WriteTests` (Schreiben im Browser auf geteilter Seite), `PersonDeleteTests` angepasst; Kern `SharedNotebooksTests`, `SyncEngineTests` (nicht angenommen), `SQLiteStoreTests` (nur Mac). Im Browser angesehen: Dialog mit Modus (breit hell), Heft der Besitzerin und geteiltes Heft (375 px dunkel), ein Strich auf einer geteilten Seite gehört der Besitzerin mit der Schreibenden als `changed_by`.
- **Grenzen:** Eine neue Seite nach einer Seite mit eigenem Papier aus einer Datei (C3) nimmt das Papier mit und wird dann vom Server nicht angenommen (Zähler „nicht angenommen“); Dateien, die das iPad für ein entzogenes Heft geladen hat, bleiben im Speicher des Geräts, bis die App aufräumt; was eine gesperrte Besitzerin geteilt hat, kommt nicht mehr nach, wird aber nicht entfernt; die App merkt einen Wechsel des Modus erst nach dem nächsten Abgleich und beim nächsten Öffnen des Hefts.
- **Nach der Prüfung behoben:** (1) Eine Seite, die die Besitzerin aus einem geteilten Heft in ein anderes verschiebt, wird in `page_departures` (Migration 0016, eine Zeile je Weggang mit `seq`) vermerkt; der Pull der Empfängerin liefert dafür **eine** Löschung der Seite (Eltern: das geteilte Heft), die App blendet sie aus. Die Striche bleiben unsichtbar auf dem Gerät, bis sie neu laden; das neue Heft kommt nur an, wenn es auch mit ihr geteilt ist (Test mit zwei Personen). (2) Ins Heft, das die Besitzerin gelöscht oder in den Papierkorb gelegt hat, wird nicht mehr geschrieben (Abgleich und Web). (3) Eine Seite, die Dateien nennt (PDF, Scan), darf ein Mitschreibender nur mit **denselben** Dateien ändern; eine neue Seite von ihm nennt keine.
- **Alte App-Stände (bewusst so):** Ein iPad mit einem Stand vor H1 hält geteilte Hefte für eigene, kann Seitenänderungen schicken, die der Server überspringt (Zähler „nicht angenommen“), und löscht beim Entziehen nur die Wurzel; die geholten Seiten und Striche bleiben auf dem Gerät.
- **Später (Funde der Prüfung, gering):** Eine gesperrte Besitzerin schickt keine Löschung; die Empfängerin behält ihre Offline-Kopie, bis die Besitzerin entsperrt ist. Wechselt eine Freigabe von „mitschreiben“ auf „nur lesen“, behält das iPad lokale Striche und wartende Änderungen, bis der Push sie ablehnt (aufräumen oder markieren). Der Zähler „nicht angenommen“ in `AppModel` zählt jedes Überspringen und wird nur durch „Neu vom Server laden“ zurückgesetzt.
- **H3 fast live:** offen (Entscheidung des Eigentümers; vorher mit der Basis klären, was sie für offene Verbindungen bietet).

## Phase G des Plans bis 1.0: das Web (29.11.2026, Branch `build/g-web`, abgezweigt von `build/f-export`)

Keine Migration. G1 und G2 sind fertig und im Browser gesehen (breit und 390 px, hell und dunkel); **G3 (neues Aussehen) wartet** auf die Basis 0.4.0 und auf die Wahl des Eigentümers. **Die iPad-Änderung von G1 (Text im Abgleich) ist nur übersetzt (CI) und im Kern getestet, nie am iPad.**

- **G1 Handschrift im Abgleich und Suche im Web:** `Page.recognizedText` (neues, additives Feld der Seite im Abgleich, höchstens 30000 Zeichen; `SQLiteStore.syncRecognizedText`, die Texterkennung schreibt den Text in die Seite und meldet die Änderung, `PencilCanvas.scheduleIndexing`). Server: `HandwritingSearch` (ILIKE mit maskiertem Suchwort, **eigene Seiten und Seiten von Heften, die mit der Person geteilt sind**, nie gesperrte oder gelöschte Hefte, Fundstelle mit Worten davor und danach); `GET /api/web/v1/search` liefert zusätzlich `pages`. Web: Treffer mit `<mark>` in der Bibliothek, „geteilt“-Marke. Test `HandwritingSearchTests` (zwei Personen, Teilen und Zurücknehmen). **Fix nach der Prüfung:** die Suche geht von den eigenen Heften und den Freigaben aus (nicht mehr ILIKE über alle Seiten) und schließt gesperrte Besitzer aus (`users.state = 'active'`); höchstens 120 Fragen pro Minute und Person (`RateLimit` der Basis). **Grenze (Überschreiben):** der erkannte Text wird mit der ganzen Seite gepusht (letzter Schreiber gewinnt); die Seite wird dafür frisch aus dem lokalen Speicher gelesen und nur geschrieben, wenn der Text sich ändert, aber ein anderes Gerät, das dieselbe Seite zwischen dem letzten Abgleich und der Erkennung ändert, kann überschrieben werden (das Web ändert keine Seitenfelder). **Grenze:** Seiten, die das iPad noch nicht neu erkannt hat, haben noch keinen Text im Server; er kommt mit der nächsten Erkennung (nach dem nächsten Schreiben auf der Seite).
- **G2 Im Browser schreiben:** `WriteApi` (Besitzer: die Person der Sitzung, nie ein anderer): `GET /api/web/v1/pages/{id}/strokes`, `POST …/strokes` (höchstens 100 Striche, 2 bis 4000 Punkte, Werkzeug Stift, Textmarker, Bleistift, Farbe `#rrggbb`, Breite 0,5 bis 60, Koordinaten höchstens ±6000), `POST …/strokes/remove` (höchstens 500 Ids, nur Striche **dieser** Seite). Geschrieben wird über denselben Abgleich (`SyncService.PushAsync`, Gerät „Browser“), also kommt der Strich aufs iPad wie jeder andere. Web: `pages/draw.js`, Knopf „Schreiben“ über der Seite (nicht bei geteilten Heften und nicht auf Tafeln), Zeichenfläche mit Pointer Events (Maus, Finger, Stift), Farben, Stift, Textmarker, Radierer, Dicke, „Rückgängig“, „Fertig“. Test `WriteTests` (zwei Personen: weder lesen noch schreiben noch löschen auf fremden Seiten, ungültige Striche werden ganz abgelehnt, ein Strich einer anderen Seite wird nicht entfernt). **Fix nach der Prüfung:** der Strich enthält jetzt `id` (ohne sie verwarf ihn das iPad); der Browser rundet x, y, t auf zwei Stellen, `POST …/strokes` hat ein eigenes Limit von 512 KB (`WithMaxBody`) und höchstens 12000 Punkte je Anfrage; „Rückgängig“ nach dem Radieren schickt `restore` (Ids, höchstens 20 je Anfrage): der Server schreibt den gespeicherten Strich mit Druck, Neigung und Zeit unter neuer Id zurück, nur für gelöschte Striche **dieser** Seite und **dieser** Person (Einpunkt-Striche eingeschlossen); ein Fehlschlag bleibt nur dann im Rückgängig-Vorrat, wenn ein neuer Versuch klappen kann; „Fertig“ wartet auf laufende Speicherungen; nur der Zeiger, der den Strich begann, schreibt, und sobald auf der Seite ein Stift gesehen wurde, schreibt ein Finger nicht mehr (er scrollt noch; setzt der Stift auf, während ein Finger-Strich läuft, wird dieser verworfen); `pointercancel`/`lostpointercapture` und derselbe Zeiger noch einmal setzen den Zustand zurück; „Fertig“ zeigt „Speichert …“, nimmt keine neuen Striche mehr und meldet nur Speicherungen, die am Ende noch fehlgeschlagen sind; `restore` ist wiederholbar: die neue Id wird aus der alten abgeleitet (SHA-256), ein zweites Mal gibt denselben Strich; die Schreibwege suchen das eine Heft per SQL (Test `WriteTests`: auch eine schreibgeschützt geteilte Seite bleibt für die Empfängerin 404); Schreiben auf Tafeln lehnt der Server ab (400); höchstens 600 Schreibanfragen pro Minute und Person; `null` im Strich oder Punkt ist 400. Service Worker `notes-v7`. **Grenzen:** keine Seiten anlegen im Web, kein Druck und keine Neigung (nur Pointer Events ohne Druckkurve), geteilte Hefte nur lesen (das Schreiben in geteilten kommt mit H2).
- **G3 Neues Aussehen:** wartet (Basis 0.4.0, drei Entwürfe je Seite zur Wahl des Eigentümers, gebaut wird erst nach seiner Wahl).

## Phase F des Plans bis 1.0: Export und Tempo (29.11.2026, Branch `build/f-export`, abgezweigt von `build/e-hub`)

Keine neue Entscheidung nötig; keine Migration. **App-Teile nur übersetzt (CI) und im Kern getestet, am iPad nie benutzt; die Tempo-Tests konnte ich hier nicht laufen lassen (kein SQLite unter Linux), sie laufen im Mac-Lauf der CI.**

- **F1 PDF-Export (iPad):** `NotebookExporter`: Striche als **Vektorpfade** (geglättet, Dicke = Durchschnitt des Strichs, Textmarker durchscheinend; kein Rasterbild mehr), **unsichtbare Textebene** (`CTLineDraw` im Modus `invisible`) aus dem erkannten Text der Seite, die **Gliederung** (`NotebookOutline`, benannte Lesezeichen und Kapitel importierter PDFs) als **PDF-Lesezeichen** (`PDFOutline`, nach dem Zeichnen mit PDFKit gesetzt), jede Seite in ihrer Größe (C1), alles in einer Datei; **eine Seite oder mehrere teilen** (Kontextmenü der Seite „Seite als PDF teilen“, Seitenraster „Auswählen“, „Als PDF“). **Grenzen:** Die Textebene liegt zeilenweise oben auf der Seite, nicht an der Stelle der Schrift (durchsuchbar, nicht an der Stelle markierbar); die Strichdicke schwankt im PDF nicht mit dem Druck; ob PDFKit beim Setzen der Lesezeichen alles andere unverändert lässt, zeigt erst ein echtes PDF.
- **F2 Offenes Format:** [OPEN-FORMAT.md](OPEN-FORMAT.md). Web: `GET /api/web/v1/export` (alles) und `GET /api/web/v1/notebooks/{id}/export` (eins) über `OpenFormatExport` (nur die Hefte der Person, Dateien über ihren eigenen Weg: die Datei einer anderen Person, die ein Heft nennt, kommt nicht mit; ZIP erst in eine Temporärdatei, dann gesendet; Knöpfe „Alles mitnehmen“ in den Einstellungen und „Als ZIP herunterladen“ am Heft). iPad: `OpenFormat` im Kern (JSON, SVG, Dateinamen, 100 % Linux-getestet) und `AppModel+Export` (Ordner schreiben, mit ZIPFoundation packen; Menü „Teilen“ im Heft, Einstellungen „Mitnehmen“). Tests: `ExportTests` (zwei Personen), `OpenFormatTests`. **Grenzen:** Das Papier des iPads (Linien, Karos, Punkte, Rand) steht im SVG, Cornell, Checkliste und Wochenplan nicht; Karteikarten, Noten und Stundenplan sind nicht im Export.
- **Nach der Prüfung (30.11.):**
  - **SVG-Verweise im Web-Export:** `PageRenderer.Svg` nimmt einen Namensgeber (`fileName`), der Export gibt die Namen aus dem ZIP (`files/<id ohne Bindestriche>.<endung>`); ein Bild ohne Datei im ZIP ist ein graues Feld. Ein Scan oder ein Bild als Papier liegt unter den Strichen (`backdrop`); eine PDF-Seite kann kein `<image>` sein (siehe OPEN-FORMAT.md). Test `ExportTests` öffnet das ZIP und prüft, dass jeder `href` jedes SVG ein Eintrag im ZIP ist.
  - **PDF-Export zeichnet die Objekte der Seite** in der Reihenfolge der Seite (Fotos, Textfelder, Sticker, Klebeband unter der Schrift; Verweise, Streifen und Aufnahmen darüber). Ein Abdeckstreifen ist nur ein gestrichelter Rahmen (das PDF versteckt nichts), ein Verweis nur eine Marke mit Text, eine Aufnahme eine Marke „Aufnahme“. **Nicht geprüft:** am iPad, die App-Teile sind hier nicht übersetzbar.
  - **iPad-Export außerhalb des Hauptakteurs:** Lesen, Zeichnen (eigene `PDFDocument` je Export), Dateien kopieren und Packen laufen in einem losgelösten Task; das PDF geht mit `writePDF(to:)` in eine Datei, die Lesezeichen kommen in eine zweite Datei, die die erste ersetzt (nie zwei Kopien im Speicher); Dateien des ZIP werden kopiert, nicht geladen. Fortschritt in der Statuszeile (`AppModel.exportProgress`), nur ein Export zugleich. Ein Fehler der JSON-Dateien bricht den Export mit einem Hinweis ab.
  - **iPad `notebook.json`:** hat jetzt `cover` (mit `file`), Dateinamen ohne Bindestriche wie im Web; Zahlen und Maße der Objekte wie auf dem Server begrenzt, `num` fällt bei riesigen Werten nicht mehr.
  - **Web-Download:** eine Person ein Export zugleich (zweiter: 429 mit Satz), das ZIP höchstens 2 GB (`OpenFormatExport.MaxBytes`, danach 413); Steuerzeichen unter U+0020 (außer Zeilenumbruch und Tab) fallen aus dem Text beider SVG-Schreiber.

- **F3 Tempo:** `PerformanceBudgetTests` (Kern, nur wo SQLite da ist, also im Mac-Lauf der CI): ein Heft mit 800 Seiten öffnet (Seitenliste und Striche der ersten Seite) unter 0,5 s, die Suche (auch nach Wortanfang) antwortet unter 0,2 s, ein Strich auf Seite 700 kostet höchstens das Dreifache und unter 20 ms wie auf Seite 1, die Striche der Seite 700 lesen unter 0,1 s. **Nicht gemessen und nicht als Test gebaut:** das Blättern eines PDFs mit 800 Seiten und das Zeichnen einer Seite am Bildschirm (Gerät); dafür sorgen `LazyVStack` und das Zeichnen auf Bedarf (`PDFPages`), die Texterkennung läuft erst sechs Sekunden nach dem letzten Strich und nie im Weg des Strichs. Sind die Grenzen auf dem Runner zu knapp, bitte die Meldung der CI schicken, dann wird nachgestellt.
- **F4 Deutsche Schrift:** [PRUEFLISTE-DEUTSCHE-SCHRIFT.md](PRUEFLISTE-DEUTSCHE-SCHRIFT.md) für den Eigentümer; das Ergebnis kommt in STATUS.md (Abschnitt „Deutsche Schrift“, heute „Offen“).

## Phase E des Plans bis 1.0: KI über den Hub (29.11.2026, Branch `build/e-hub`, abgezweigt von `build/d-lernen`)

Keine neue Entscheidung nötig; die Schnittstelle des Hubs ist aus dem laufenden Code der Kalender-App gelesen (`calendar/src/Calendar/Ai/AiGateway.cs`: `POST {Hub}/api/ai/v1/chat` mit `Bearer` und Schlüssel der App, Körper `{model, effort, maxTokens, stream:false, messages}`, Antwort `{text}`, Fehler `{error:{code, resetsAt}}`), **nicht gegen den echten Hub geprüft**. Migration `0014_ai_person.sql`.

- **Weg:** `HubRunner` (Backend) schickt Anweisung samt JSON-Schema als Systemtext und das Material als Nutzertext, nimmt aus der Antwort das erste vollständige JSON-Objekt (auch in einem Codeblock) und gibt ein `CodexResult` zurück; das Prüfen der Form macht wie bisher `LearningTasks.Normalize`. `ModeRunner` ist der eine `ICodexRunner`: Er fragt bei **jedem** Aufruf `IHubSettings.ActiveAsync` und nimmt den Hub, wenn Adresse, Schlüssel und Schalter stimmen, sonst `CodexRunner`. **Kein stiller Rückfall** (Test: ein Fehler am Hub lässt Codex ungefragt); im Modus Hub wird der Codex-Prozess nie gestartet (Test: `args.txt` der Attrappe fehlt), die Verwaltung fragt Codex nicht (Überblick und Seite KI-Verbindung).
- **Fehler:** Hub aus oder nicht erreichbar → `CodexUnavailableException` (503, Satz), Budget der App im Hub aufgebraucht (`budget_exceeded`, 429 …) → `AiBudgetException` → 429 mit „Das Kontingent der KI ist im Moment aufgebraucht“ (und `resetsAt`, wenn der Hub es nennt), unbrauchbare Antwort → 502. Der Schlüssel steht in keiner Meldung.
- **Einstellungen:** `AiHubSettings` (Instanz-Einstellungen `notes.ai.hub_url|hub_key|hub_on`; der Schlüssel mit `SecretBox`, nie zurückgegeben; Adresse ohne `/api/ai/v1`, nur http oder https). Verwaltung, Seite KI-Verbindung: Modus (Hub oder eigene Brücke) mit Erklärung, Adresse (Vorschlag: die des Hubs der Anmeldung), Schlüssel, Schalter, Grenze je Person und Tag, Nutzung je Person; Ändern und Schlüssel entfernen verlangen einen **frischen Code des zweiten Faktors** (wie bei den Sicherungen), Protokollzeilen `ai.hub_changed`, `ai.hub_key_removed`.
- **Grenzen je Person und Tag:** `AiUsageStore.TryCountPersonAsync` (Tabelle `ai_usage_person`, vor dem Aufruf gezählt, Standard 15, 1 bis 200, `AiSettingsStore.PersonLimitAsync`); danach zählt wie bisher die Grenze der ganzen App; ist die zweite aufgebraucht, wird die erste zurückgenommen. Eine abgelehnte Anfrage erreicht den Hub nie.
- **Keine doppelten Anfragen:** `InFlight` fasst gleiche laufende Anfragen derselben Person (Aufgabe und Eingabe) zu einem Aufruf zusammen; der Aufruf wird abgebrochen, wenn **alle** Wartenden gegangen sind (der Abbruch des Besuchers geht bis in den Hub-Aufruf, `RequestAborted`). Beim Bauen gefunden: Ein Abbruch über einen Rückruf am Token kam nie an, weil das Warten vorher endet; jetzt im `finally`.
- **Keine Hintergrundanfragen:** Test, dass die Arbeiter bei laufendem Host weder den Hub noch Codex fragen.
- **Schlüssel nicht lesbar (Entscheidung 7):** Ist der Schlüssel des Hubs gespeichert, aber nicht zu entschlüsseln (z. B. Wiederherstellung auf einen Server mit anderer `secret.key`), bleibt der Modus „Hub“, aber „nicht verfügbar“: KI antwortet 503 mit dem Satz des Hubs, Codex wird nie gestartet, die Verwaltung zeigt „Ein Schlüssel ist gespeichert, aber nicht lesbar. Trag ihn neu ein.“, das Sicherheitsprotokoll `ai.hub_key_unreadable` höchstens einmal je Stunde (Test in `AiHubTests`).
- **Sichtbare Nutzung:** je Person im Web (`GET /api/web/v1/me/ai/usage`, in der Karte „KI-Funktionen“), je Person in der Verwaltung, dazu **zur Gegenprobe** die Antwort des Hubs von `GET /api/ai/v1/usage` (roh, höchstens 300 Zeichen; die Form ist die des Hubs und nicht ausgewertet).
- **Nach der Prüfung (30.11.):** Im Hub-Modus geht als Modell nur `default` oder `provider/model` hinaus (ein Codex-Modell wie `gpt-5.5` wird zu `default`); die Adresse wird auf Schema, Host und Port gekürzt (https überall, http nur für diese Maschine, private Netze und Namen ohne Punkt), der Client folgt keiner Weiterleitung, nutzt keinen Proxy aus der Umgebung und verbindet nie zu einer Link-Local-Adresse; die Fehlercodes `missing_key`, `invalid_key`, `app_disabled`, `scope_missing`, `model_not_allowed` und 401/403 gelten als „nicht verfügbar“ (503), nicht als Fehler; eine leere Adresse entfernt sie; der Code des zweiten Faktors wird nur für Adresse, Schlüssel und Schalter verlangt, nicht für das Limit allein; die Hub-Nutzung wird auch auf dem Server auf 300 Zeichen gekürzt (`GET /admin/ai-hub/usage` gibt `{text}`); die Uhrzeit „ab … Uhr“ nutzt die Zone der Schule (`School:TimeZone`, Standard Europe/Berlin), die es als einzige Anzeigezone der App gibt (kein Zonen-Setting je Person).
- **Zwischenlösung (C-14):** `HubRunner`, `HubHttp` und `AiHubSettings` sind eigene Teile dieser App, bis sie auf Basis v0.5.0 synchronisiert: dann auf `HubAi`, `HubKeyStore` und `AiCodes` der Basis umstellen und diese entfernen.
- **Für den Eigentümer:** Im Hub (JulOS) einen KI-Schlüssel für die App ausstellen, in der Verwaltung unter KI-Verbindung Adresse und Schlüssel eintragen, den Schalter anlegen, den Code des zweiten Faktors bestätigen.
- **Nicht gebaut / nicht geprüft:** Streaming (SSE) wird nicht benutzt; wie der Hub abgebrochene Anfragen zählt; Bilder-Cover über den Hub (die Cover laufen über den SVG-Entwurf, wie bisher); alles gegen den echten Hub. Die KI im Web (Quiz im Browser) gibt es weiter nicht.

## Phase D des Plans bis 1.0: Lernen mit der eigenen Handschrift (29.11.2026, Branch `build/d-lernen`, abgezweigt von `build/c-seiten`)

Keine neue Entscheidung nötig. **App-Teile nur übersetzt (CI) und im Kern getestet, am iPad nie benutzt.** Keine Migration.

- **D1 Auswahl wird Karteikarte:** Im Lasso („Auswahl“) ein Knopf: erst die Vorderseite wählen und tippen (merkt ein Bild), dann die Rückseite wählen und noch einmal tippen (legt die Karte an, im Fach des Hefts oder dem ersten Fach). `Flashcard.frontImageID/backImageID`: Bilder wie Scans (gehen als Dateien zum Server, `AppModel+HandwrittenCards`); die Lernansicht zeigt das Bild statt des Textes; keine KI. Web: die Kartenliste zeigt die Bilder (`CardInfo.FrontAssetId/BackAssetId`, additiv, nur die Dateien der eigenen Person). Test: Kern `HandwrittenCardTests`, `WebApiTests` (zweite Person sieht nichts).
- **D2 Abdeckstreifen:** neues Objekt `PageObject.Kind.cover` („Einfügen“, „Abdeckstreifen“); ein Tipp deckt auf (offen bleibt nur der Rand, Schreiben geht durch), „Alle Streifen zudecken“ im Einfügen-Menü, jedes Öffnen eines Hefts beginnt mit allen zu (`AppModel.revealedCovers`, nicht gespeichert). Der Streifen liegt über der Schrift. Web: nur der Platz als gestrichelter Rahmen. Test `LibraryTests` (sichere Farbe).
- **D3 KI-Ausschalter:** `AiSwitch` (Einstellung der Person `notes.ai_enabled` in den Einstellungen der Basis, an, solange nicht ausgeschaltet); Wege: App `GET/PUT /api/v1/me/ai` (additiv, die Person des Geräts), Web `GET/PUT /api/web/v1/me/ai`; **jeder Weg unter `/api/v1/ai/`** antwortet bei „aus“ mit 403 und einem Satz (die App zeigt ihn); Verwaltung, Geräte: je Person „KI aus“ (`aiEnabled` in `/admin/devices`, nur lesen). App: Schalter unter Einstellungen (gesetzt wird auf dem Server, gezeigt wird die Antwort des Servers), bei „aus“ verschwinden die KI-Einträge im Lernen-Menü (übrig bleibt der Abschreib-Modus) und das Cover-Entwerfen; Web: Karte „KI-Funktionen“ in den Einstellungen. Test `AiSwitchTests` (zwei Personen, beide Türen, Verwaltung sieht den Zustand). **Bekannt:** Die KI im Web gibt es noch nicht (kommt mit Phase E); der Schalter gilt dort ab dann.
- **Nicht geprüft:** alles an der Bedienung der App (Lasso-Knopf für Karten, Abdeckstreifen über der Schrift, Lernansicht mit Bildern).
- **Nach der Prüfung (29.11.2026):**
  - **Bilder der Karten auf jedem Gerät:** `referencedAssetIDs` kennt die Bilder der Seiten einer Karte (`Flashcard.assetIDs`), ein anderes iPad und eine Neuinstallation holen sie also.
  - **Ältere App und Handschrift-Karten:** Eine App vor dieser Version kennt `frontImageID/backImageID` nicht und löscht sie, wenn sie eine solche Karte bewertet (der Server ersetzt die ganze Nutzlast); übrig bleibt eine Karte ohne Text. Ab dieser Version bleiben unbekannte Felder erhalten (siehe Phase C, „Unbekannte Felder bleiben“). **Alle Geräte zusammen aktualisieren.**
  - **Web zeichnet Streifen und Verweise:** `LibraryReader.ObjectsAsync` ließ `cover` und `link` bisher fallen, das Web zeigte also weder den gestrichelten Platz eines Streifens noch die Marke eines Verweises (C4). Jetzt kommen beide durch (Test `WebApiTests.A_page_is_drawn…`, nur für die Eigentümerin, die andere Person bekommt 404; `SvgAllowListTests` mit beiden Arten).
  - **Lernmodus:** Jeder Lernmodus aus „Lernen“ (auch das Abschreiben) schließt zuerst alle Streifen (`AppModel.startLearning`).
  - **Halbe Karte:** Die gemerkte Vorderseite hat einen Knopf „Karteikarte abbrechen“ im Lasso und fällt weg, wenn sie die Seite oder das Heft wechselt oder sich ab- oder anmeldet; ihr Bild wird vom iPad gelöscht und nicht mehr gesendet (`SQLiteStore.forgetAsset`). Beim Löschen einer Karte (auch mit ihrem Fach) gehen ihre Bilder vom iPad. **Offen:** Der Server hat keinen Weg, eine Datei zu löschen; schon hochgeladene Bilder gelöschter Karten bleiben dort liegen (sie gehören der Person und werden nur ihr ausgeliefert), bis es eine Aufräumung gibt.
  - **KI-Schalter:** Die letzte Antwort des Servers liegt je Konto (`aiEnabled|Server|Person`), nicht für alle gleich; im Web springt der Schalter bei jedem Fehler (auch ohne Netz) zurück und sagt es.
  - **Halbe Karte, Nachtrag:** `finishHandwrittenCard` nimmt die gemerkte Vorderseite (setzt `cardFrontImageID` auf nil) vor dem Speichern der Rückseite; ein Abbrechen in dieser Zeit löscht das Bild nicht mehr, auf das die Karte zeigt. Misslingt das Speichern der Rückseite, wartet die Vorderseite wieder. Wird die Vorderseite verworfen, weil Seite, Heft oder Konto wechseln (nicht beim eigenen Abbrechen), sagt die App kurz „Die Vorderseite der Karteikarte ist verworfen.“ (`cancelCardFront(announce:)`, `notice`). Nicht am iPad geprüft.

## Phase C des Plans bis 1.0: Seiten, Papier und Ordnung (29.11.2026, Branch `build/c-seiten`, abgezweigt von `build/b-schreiben`)

Keine neue Entscheidung des Eigentümers nötig (der Plan legt alles fest). **Nur übersetzt (CI) und im Kern/Server getestet, am iPad nie benutzt.** Es gibt **keine neue Migration**: alle neuen Felder stehen in der Nutzlast der Zeilen (der Server reicht sie durch), alte Apps ignorieren sie.

- **C1 Seitengrößen:** `PageSizeKind` (A4 595×842, A5 420×595, Letter 612×792, Bildschirm 600×800), `Notebook.pageSize/landscape` (Vorgabe, beim Anlegen wählbar) und `Page.pageSize/landscape` (ändert die Seite; `nil` folgt dem Heft), `PageGeometry.size(for:page:)`. Die App zeichnet, rastert (Miniaturen), exportiert (PDF mit eigener Größe je Seite) und liniert (`PageBackground.logicalWidth`) danach. Server und Web: `PageRenderer.SizeOf/Svg` mit Größe und Ausrichtung, die Web-Antwort einer Seite trägt `width` und `height` (additiv), die Seite setzt das Seitenverhältnis. Test: `LibraryTests`, `WebApiTests.A_page_is_drawn_in_the_size…` (eine zweite Person sieht die Seite nicht), Kern `PageSizeTests`.
- **C2 Papier je Seite:** `Page.template` gab es schon; neu: „Papier und Größe“ im Kontextmenü einer Seite (`PageSetupSheet`) und `Page.following`, die ein neue Seite (auch die automatische, und „Neue Seite für jetzt“) Papier, Größe und Vorlage der vorigen übernehmen lässt. Test `NewPageTests`. **Grenze:** „Für das ganze Heft“ ist bewusst nicht gebaut (das offene `NotebookView` kennt sein Heft nur als Wert).
- **C3 Eigene Vorlagen:** `CustomPaper` (Datei, PDF oder Bild, Seite) in `Page.customPaper` (Schlüssel `paper`), `PaperTemplates` (bis 30, nur auf diesem iPad in `UserDefaults`, **nicht im Abgleich**; die Datei geht als Asset wie ein Scan, höchstens 20 MB wie der Server), Import aus Dateien in `PageSetupSheet`, `AppModel+Templates`. Das gedruckte Papier entfällt, wo eine Vorlage steht (App, PDF-Export, Web: Bilder erscheinen, ein PDF als Papier nicht). **Freigaben:** `ShareStore.AssetInNotebookAsync` kennt die Vorlage einer Seite als Datei des Hefts (Test `SharesTests.A_template_used_as_paper…`, die Datei einer dritten Person bleibt unerreichbar).
- **C4 Gliederung und Links:** `NotebookOutline.entries` (benannte Lesezeichen und Kapitel eines importierten PDFs, `PDFPages.outline`), Reiter „Inhalt“ im Seitenraster; Links in PDFs (`PDFPages.links`, Tippflächen über der Seite; Seitenlinks gehen zur Seite des Hefts, Adressen nur http und https), Verweise auf Seiten als neues Objekt `PageObject.Kind.link` mit `targetPageID` (Einfügen, „Verweis auf eine Seite“); die Web-Ansicht zeichnet den Verweis als Marke (`PageRenderer`). **Grenze:** Die Tippflächen eines PDF-Links nehmen an, dass die Seite das Seitenverhältnis des PDFs hat.
- **C5:** Lesezeichen benennen (`Page.bookmarkTitle`), im Seitenraster „Auswählen“ mit Duplizieren, In anderes Heft, Als PDF (`NotebookExporter.pdf(only:)`), Löschen.
- **C6 Seitenleiste:** `SidebarTree` (Ordner mit ihren Heften, Zweige klappen auf und bleiben es, `UserDefaults`/`AppStorage`), neues `SidebarItem.notebook`; neue Einstellung „Seitenleiste beim Schreiben ausblenden“ (Vorgabe an, wie bisher).
- **C7 Doppelseite:** Knopf „Doppelseite“ am Ende der Werkzeugleiste, zwei Seiten nebeneinander (1 und 2, 3 und 4 …) bei genug Breite, für jedes Heft.
- **Nicht geprüft:** alles an der Bedienung; die Übersetzung der App; PDF-Links mit echten PDFs; wie PencilKit und die zwei Seiten nebeneinander zusammenspielen.
- **Nach der Prüfung (29.11.2026):**
  - **Unbekannte Felder bleiben:** Der Server ersetzt beim Schreiben die ganze Nutzlast einer Zeile. Ab dieser Version behält die App beim Lesen die Felder, die sie nicht kennt (`SyncEntity.unknownFields`), und schreibt sie unverändert zurück; ein Feld, das sie kennt, schreibt sie immer selbst. **Geräte mit einer älteren Version können neue Felder weiter löschen**, sobald sie eine Zeile ändern (etwa die Größe oder die Vorlage einer Seite, die Bilder einer Karte beim Bewerten). Darum alle Geräte zusammen aktualisieren.
  - **Größe ändern versteckt keine Schrift mehr ungefragt:** Wird eine Seite in „Papier und Größe“ kleiner oder gedreht und läge dabei Schrift oder ein Objekt außerhalb, fragt die App einmal („Ein Teil der Schrift liegt dann außerhalb der Seite. Trotzdem ändern?“, `PageGeometry.hidesContent`); gelöscht wird nie etwas. Eine Seite, die in ein anderes Heft wandert, behält die Größe und Ausrichtung, die sie im alten Heft hatte (`Page.pinningSize(of:)`).
  - **Seite:** Eine andere Vorlage zeigt sich sofort (die Bilder laden auch, wenn sich `customPaper` ändert, nicht nur bei einer neuen Datei); die Zeichenfläche übernimmt eine neue Größe auch im laufenden Blatt (`contentSize` in `updateUIView`). **PDF-Links nehmen den Stift nicht mehr weg:** Ein Tippen mit dem Finger auf die Zeichenfläche (eigene Tipp-Geste nur für Finger, `allowedTouchTypes` direkt) öffnet den Link an dieser Stelle; der Stift schreibt darüber. Die Flächen über der Seite sind nur noch für VoiceOver da. **Am iPad prüfen:** auf einem PDF mit Links mit dem Stift über einen Link schreiben (es entsteht ein Strich) und mit dem Finger auf ihn tippen (er öffnet sich).
  - **Doppelseite:** Die aktuelle Seite ist die, auf der sie schreibt oder tippt (auch die rechte); Blättern macht die erste Seite der Zeile zur aktuellen, außer sie ist schon auf der anderen Seite dieser Zeile. Die Liste scrollt zu Zeilen (`scrolledRowID`), eine rechte Seite als Ziel (Seitenleiste, Raster, Link) führt zu ihrer Zeile; ob zwei Seiten nebeneinander stehen, entscheidet die Einstellung **und** die Breite.
  - **Kleines:** Die Hefte im Baum der Seitenleiste und die Zahlen je Ordner folgen jeder Änderung an Heften (`reloadNotebooks`), nicht nur dem vollen Neuladen; die Miniatur einer Seite mit Vorlage zeigt die Vorlage (bis sie da ist, ein leeres Blatt, nie die Linien, die sie ersetzt); jede Zeile des Inhaltsverzeichnisses hat eine eigene Kennung (`OutlineEntry.position`), auch zwei Kapitel gleichen Namens auf einer Seite.
  - **Zeichenfläche (Review C7):** Die Größe der Zeichenfläche (`contentSize`, in Punkten des Zooms) wird nur noch gesetzt, wenn sich die logische Seitengröße ändert (dann bei Zoom 1, danach wieder der Maßstab), nicht mehr bei jeder Aktualisierung. **Am iPad prüfen:** in der rechten unteren Ecke einer Seite schreiben, nachdem ihre Größe geändert wurde und nachdem sich die Werkzeugleiste geändert hat (Doppelseite, Auswahl an und aus): der Strich entsteht auch dort, die Fläche ist nicht beschnitten.

## Phase B des Plans bis 1.0: Schreiben wie in GoodNotes, nur ruhiger (28.11.2026, Branch `build/b-schreiben`, abgezweigt von `build/a-verlaesslichkeit`)

Entscheidungen des Eigentümers vom 28.11.2026: **B4** ein eigenes Lasso, zuerst als Versuch; **B1** die Leiste der Lieblingsstifte oben unter dem Titel. **Alles hier ist nur übersetzt (CI) und im Kern unter Linux getestet, am iPad nie benutzt;** die Bedienung ist ein Entwurf, der am Gerät nachgeschliffen werden muss.

- **Kern (testbar, `Drawing/`):** `ShapeRecognizer` (Linie, Pfeil, Rechteck, Ellipse, Dreieck aus einem Strich; `densePath`, damit PencilKit die Ecken nicht rundet), `HoldAtEnd` (Stift am Ende ruhig gehalten), `StraightHighlighter` (gerader Strich, rastet nahe waagerecht oder senkrecht ein; Textmarker hinter die Schrift), `Lasso` und `SelectionEdit` (Auswahl durch eine Schleife, Verschieben, Skalieren, Umfärben für Striche und Objekte), `FavoritePens` (bis fünf, Standardsatz, Speicherung als JSON), `ZoomWindow` und `ZoomMapping` (der Rahmen folgt dem Stift, springt in die nächste Zeile; Seite und Streifen ineinander umrechnen), `OpenTabs` (höchstens acht).
- **B1** `FavoritePensBar` unter dem Titel, Tippen wählt, langes Drücken öffnet `PenEditor` (Art, Farbe, Stärke, „Gerade ziehen“ beim Textmarker); gespeichert je Gerät in `UserDefaults` (`favoritePens`); der zuletzt gewählte Stift ist beim Öffnen eines Hefts in der Hand (`ToolPicker.use`). Der System-Werkzeugkasten bleibt (Squeeze, Doppeltipp), ist aber **ohne Apples Lasso** gebaut (`PKToolPicker(toolItems:)`, iOS 18), damit es nur ein Lasso gibt, und sein Radierer nimmt ganze Striche (so kennt sie der Abgleich; ob sie im Werkzeugkasten noch auf den Pixel-Radierer umstellen kann, zeigt nur das Gerät). Eine neue Seite (beim Weiterblättern) nimmt das Werkzeug, das gerade in der Hand ist, auch einen Radierer aus dem Werkzeugkasten, nicht den Stift der Leiste. **Grenze:** Wechselt sie den Stift im Werkzeugkasten des Systems, zieht die Leiste nicht nach.
- **B2** Ein Textmarker, der mit „Gerade ziehen“ gewählt ist, wird beim Absetzen zu einer geraden Linie; alle Textmarker-Striche liegen hinter der Schrift (`PKDrawing`-Reihenfolge, nur Darstellung). Ein frei gewählter Textmarker bleibt frei. Ob gerade gezogen wird, liest die App aus dem Werkzeug, das die Fläche wirklich in der Hand hat (Textmarker der Leiste, gleiche Farbe), und nur für den Strich, der eben gezeichnet wurde: Reste eines radierten Strichs und Striche, die ein Rückgängig zurückbringt, bleiben, wie sie sind. **Grenze:** Ein Textmarker aus dem System-Werkzeugkasten in derselben Farbe wie der gerade Textmarker der Leiste ist von ihm nicht zu unterscheiden und wird auch gerade.
- **B3** Formen: Hält der Stift am Ende eines Strichs mindestens 0,5 Sekunden, wird daraus die erkannte Form (`PencilCanvas.Coordinator.refined`). Abschaltbar unter Einstellungen, Schreiben, „Formen begradigen“ (an, Regel 3: es erscheint nichts ungefragt, was sie nicht ausschalten kann). **Nicht geprüft und der unsicherste Punkt:** ob PencilKit die ruhenden Punkte samt Zeit liefert. Als Rückfall gibt es im Lasso „Form begradigen“ für einen einzelnen gewählten Strich.
- **B4** `LassoLayer` über der Seite („Auswahl“ am Ende der Werkzeugleiste): Schleife zeichnen, Kasten mit Griff (Größe), Ziehen im Kasten verschiebt, Leiste mit Farben, Begradigen, Kopieren, Löschen, Fertig. Striche werden beim Ziehen von der Fläche genommen (`CanvasHandle.lift`) und danach **einmal** als neue Striche geschrieben (ein Strich wird im Abgleich nur hinzugefügt oder gelöscht, also ist ein bearbeiteter Strich ein neuer); Objekte werden an Ort und Stelle geändert. Abgehobene Striche kommen auf jedem Weg zurück: bricht das System die Geste ab (App in den Hintergrund, Systemgeste, die Seite scrollt), wird „Auswahl“ ausgeschaltet oder das Heft verlassen, oder ändert sich die Seite, solange sie abgehoben sind, werden sie zuerst zurückgelegt; nichts, was sie in der Zeit schreibt, geht verloren. Die Leiste der Aktionen steht unter der Auswahl (oder darüber, wenn unten kein Platz ist), im sichtbaren Teil der Seite. Nach „Löschen“ steht einige Sekunden „Rückgängig“ da (bringt Striche und Objekte als neue an derselben Stelle zurück). Ein Strich mit Maske (vom Pixel-Radierer teils radiert) bleibt aus dem Lasso heraus, weil das gespeicherte Format keine Maske kennt. **„Als Karteikarte“** aus dem Lasso (PLAN-1.0 B4) gehört zu D1 und ist **noch nicht gebaut**. **Grenzen des Versuchs:** Objekte springen erst beim Loslassen; solange die Auswahl an ist, schreibt der Stift nicht und die Seite lässt sich auf der Seite selbst nicht mit dem Finger blättern; ob sich das neben dem Systemwerkzeug sauber bedienen lässt, zeigt nur das Gerät.
- **B5** Zoom-Fenster („Zoom-Fenster“ am Ende der Werkzeugleiste): `ZoomStrip` mit eigener Fläche, 3,5-fach; was im Streifen geschrieben wird, geht klein auf die Seite (`ZoomMapping.toPage`, Stärke durch die Vergrößerung geteilt), der Rahmen auf der Seite folgt dem Stift und springt am Zeilenende; Knöpfe zurück und weiter. Ist die Fläche der Seite noch nicht bereit, bleibt, was im Streifen geschrieben wurde, im Streifen stehen und geht auf die Seite, sobald sie es ist (beim Schließen oder Seitenwechsel sonst direkt in die Datenbank). Der Rahmen hat von Anfang an die Größe, die der Streifen zeigt. **Grenzen:** Der Streifen zeigt nur Striche, keine Objekte und kein Papier; der Streifen benutzt die Stiftart und Farbe der Leiste (wechselt mit ihr), nicht ein Werkzeug aus dem System-Werkzeugkasten.
- **B6** `NotebookTabBar` über dem Detailbereich (`AppModel+Tabs`): offene Hefte als Tabs, Tippen wechselt, das Kreuz schließt (das offene Heft geht an den Nachbarn; ist der gesperrt und sie öffnet ihn nicht, geht die App in die Bibliothek), höchstens acht (beim neunten geht der Tab, der am längsten nicht benutzt wurde), in `UserDefaults` (`openTabs`); beim Start geht die App in das zuletzt benutzte Heft (nicht in ein gesperrtes) und auf die Seite, die sie zuletzt **angesehen** hat (`lastPages`, auch beim normalen Öffnen eines Hefts). Das ist so gewollt: Regel 1 sagt „zuletzt beschriebene Seite“, gemerkt wird die Seite, auf der sie zuletzt war, weil sie meist dort weiterschreibt, wo sie aufgehört hat zu blättern. Welches Heft offen ist, merkt sich das Modell (`openNotebookID`), damit beim Wechsel zwischen Tabs die Reihenfolge, in der SwiftUI die Hefte zeigt und schließt, egal ist.
- **Rückgängig:** Setzt die App die Zeichnung selbst (Textmarker hinter die Schrift, saubere Form, Lasso, Zoom-Fenster), passen die Schritte von PencilKits Rückgängig nicht mehr dazu und könnten den falschen Strich entfernen, der dann sofort abgeglichen wäre. Deshalb wird dort die Liste zum Rückgängigmachen geleert: Nach einem Textmarker-Strich (wenn es auf der Seite Schrift gibt), einer begradigten Form, einer Lasso-Änderung oder Schreiben im Zoom-Fenster lässt sich nichts zurücknehmen (der Radierer und „Rückgängig“ nach dem Löschen im Lasso helfen).
- **Tests:** `ShapeTests`, `DrawingToolsTests`, `TabsAndZoomTests` im Kern (alle Linux). Der Server ist unberührt.
- **Nicht geprüft:** alles an der Bedienung (PencilKit-Verhalten beim Ersetzen von Strichen in `drawingChanged`, Gesten im Lasso, Tempo bei großen Seiten), die Übersetzung der App selbst (nur die CI; die Werkzeugliste mit `PKToolPicker(toolItems:)` ist neu).
- **Am iPad ausprobieren (Phase B):** (1) **Text, dann Textmarker, dann Rückgängig:** der Knopf tut nichts oder ist aus, kein Strich verschwindet, nach dem Neuladen ist alles da. (2) Mit dem Lasso Striche greifen, beim Ziehen die App in den Hintergrund schicken, zurückkommen: die Striche sind da, danach Geschriebenes bleibt nach dem Neuladen. (3) Während des Ziehens „Auswahl“ ausschalten: wie (2). (4) Lasso, Löschen, Rückgängig. (5) Textmarker aus dem System-Werkzeugkasten in anderer Farbe: bleibt frei. (6) Radierer im Werkzeugkasten wählen, bis zur nächsten Seite schreiben, dort radieren: der Radierer ist noch in der Hand. (7) Zoom-Fenster öffnen: der Rahmen auf der Seite hat gleich die richtige Größe; in der Leiste den Stift wechseln: der Streifen schreibt mit dem neuen; was im Streifen geschrieben wird, findet die Suche nach ein paar Sekunden. (8) Neun Hefte öffnen: es geht der am längsten nicht benutzte Tab. (9) Werkzeugkasten: kein Lasso von Apple, „Formen begradigen“ aus: keine Form.

## Worum es geht

Ein Ersatz für GoodNotes für eine Schülerin der praxisintegrierten Erzieherausbildung: iPad-App (SwiftUI, PencilKit), eigener Server (.NET, PostgreSQL),
Web-Ansicht, KI-Hilfen über Codex, Noten, Stundenplan, Sicherungen. Der Eigentümer ist zugleich Admin. Das Projekt heißt seit dem 29.11.2026 **School Notes** (vorher JuNotes, geplant war `notes`; was umbenannt ist und was bleibt: PLAN-1.0.md) und zieht schrittweise
auf die gemeinsame Basis um (Entscheidungen vom 24.11.2026 in PLAN-1.0.md).

## Was fertig ist

- **Server** läuft auf der Docker-VM hinter dem Reverse-Proxy mit HTTPS. Datenbank, Sicherungen und Codex-Anmeldung sind eingerichtet. Echte Antworten von
  Codex wurden geprüft (Cover, Quiz).
- **Web-Ansicht** zeigt Bibliothek, Hefte, Objekte, Cover und Scans. Verwaltung: Übersicht, Codex (Gerätecode, Modell, Aufwand, Tageslimit, Nutzung),
  Profile, Sicherungen.
- **iPad-App** (Ordnerbaum, Cover, Noten, Heute, Objekte, Seitenraster, Erinnerungen): gebaut und in der CI übersetzt, unsignierte `.ipa` als Release
  `latest`.
- **Geschichte bereinigt:** Der Schulname und die Intranetadresse sind aus `main` und dem Tag `latest` entfernt (Umschreibung der Geschichte, Spitze
  `101d54a`, Baum unverändert). Rest: siehe „Offene Punkte“.

## Nächster Schritt

**Ab 28.11.2026 gilt der [Plan bis notes 1.0](PLAN-1.0.md)** (Entscheidungen des Eigentümers nach der Recherche über Notiz-Apps). Eine Bau-Sitzung (Sonnet 5.5)
baut ihn Phase für Phase auf eigenen Branches mit Pull Request; die Lead-Sitzung prüft, mergt, veröffentlicht und spielt ein, jeweils mit dem Ja des Eigentümers.
Paperless entfällt.

**Stand 28.11.2026: v0.4.0 (Anmeldung in der App) ist veröffentlicht und eingespielt.** Dieser Chat ist seit dem 27.11. selbst für JuNotes zuständig (Entscheidung des Eigentümers, über den
JulOS-Chat): eigenes Review mit einem unabhängigen Helfer, Push, Release und Einspielen nur mit dem Ja des Eigentümers. Was jetzt gilt:

- **Eingespielt (28.11.):** Stack `notes` im Deploy-Repository (Image `ghcr.io/juloc/notes:0.4.0`; in Dockhand „Sync from Git“ in der Zeile `notes`, der Dialog
  zieht und startet neu; Dockhand zieht nicht von selbst). Der alte Stack `junotes` ist gestoppt, seine Volumes nutzt `notes` weiter. `/api/health` meldet `0.4.0`,
  `/api/v1/status` sagt `pairing:true`. Vor dem Start entstand die Sicherung „BeforeMigration“ (sie entsteht nur, wenn eine Migration aussteht), danach startete
  der Server ohne Fehler: Migration 0012 ist eingespielt. Das Log nennt nur die Zahl der Migrationen der Basis (0), nicht unsere.
- **App:** Die CI hat die App mit der Anmeldung übersetzt (alle Läufe grün) und als `latest` für SideStore veröffentlicht. Auf einem iPad ist sie noch nicht
  ausprobiert.
- **Noch kein Konto:** Der Server wartet auf die Einrichtung (der Einrichtungscode steht im Log des Containers). Das macht der Eigentümer oder die Person selbst.
- **Kein gemeinsamer Token im Stack:** Der Stack `notes` setzt `SYNC_TOKEN` nicht. Die App meldet sich mit eigenem Schlüssel an (Adresse eintragen,
  „Anmelden“, oder Code/QR). Dafür braucht der Server zuerst ein Konto (Ersteinrichtung) und für den Weg über den Hub dessen Einrichtung.
- **Gebaut am 27.11., eingespielt mit v0.4.0 am 28.11.: die Anmeldung in der App** (ARCHITECTURE 11, Abschnitt oben). Server: `/#/app-login`,
  `POST /api/web/v1/devices/pairing/app` (nur Sitzungen bis 5 Minuten, nur mit PKCE-`challenge`), `DELETE /api/v1/device`, `pairing` in `/api/v1/status`, `personId` und `verifier` bei `/api/v1/pair` (additiv), Migration 0012. App: Adresse + „Anmelden“ im
  privaten Fenster, „Mit Code verbinden“ (tippen, einfügen, QR), „Abmelden“, Statuszeile „Abgemeldet“. Tests: `DeviceTests.The_sign_in_window_of_the_app_…`,
  `DeviceTests.A_device_signs_out_with_its_own_token_and_only_itself`, `ApiContractTests.Status_…` (Feld `pairing`), Swift `PairingTests` (9) und
  `SyncSnapshotTests.anUnknownKeyAsksToSignInAgain`; Gegenprobe: ohne die 5-Minuten-Regel wird der Test rot. Im Browser lokal durchgespielt (Anfrage merken,
  Anmeldung, „Verbunden“, Code einlösen, Abgleich, Abmelden, 401 danach; „Bitte neu anmelden“ bei alter Sitzung). **Nicht geprüft:** die App auf einem iPad (kein Mac;
  die CI übersetzt sie und macht Screenshots im Simulator), das Anmeldefenster auf dem iPad, die Rückkehr über den Hub, Scannen mit der Kamera, Aussehen der Seite bei 390 px und dunkel (der
  Browser-Bereich war verborgen; die Seite nutzt nur `emptyState` der Basis).
- **Für die Sicherheitsprüfung (App-Anmeldung):** (1) Die Seite öffnet nur die feste Adresse `junotes://paired`, nichts aus dem Link bestimmt das Ziel; `state` nur
  `[A-Za-z0-9_-]{16,128}`. (2) **PKCE** (Migration `0012_pairing_challenge.sql`, Fund des Reviews vom 27.11.): Die App schickt `challenge` = base64url(SHA-256 eines
  Geheimnisses), `pairing/app` gibt einen Code nur mit `challenge` (sonst 400 `pairing.no_challenge`) und speichert sie am Code; `POST /api/v1/pair` löst einen solchen
  Code nur mit dem passenden `verifier` ein, sonst wie ein falscher Code (401, Code bleibt unverbraucht). Wer den Code auf dem Weg zur App abfängt (eine fremde App,
  die `junotes://` annimmt, ein Link auf die Seite, während man frisch angemeldet ist), kann damit nichts anfangen. Codes aus „Gerät koppeln“ haben keine
  `challenge` und brauchen weiter den frischen 2FA-Code. (3) Frische: nur eine Sitzung bis 5 Minuten, geprüft mit der Uhr der Datenbank (`created_at` ändert sich
  beim Rotieren nicht). (4) Eine Anfrage der App, die nicht binnen 10 Minuten abgeschlossen wird, verfällt im `sessionStorage`. (5) Eine Rückfrage auf der Seite
  wurde bewusst weggelassen (Eigentümer: „Nein, direkt“); PKCE macht sie unnötig. (6) `DELETE /api/v1/device` entfernt nur das Gerät, dessen Schlüssel mitkommt.
  (7) **Ein iPad, ein Konto:** Die App merkt sich Server und `personId` (neu und additiv in der Antwort von `/pair`) der ersten Anmeldung; eine Anmeldung als
  andere Person oder bei einem anderen Server lehnt sie ab und gibt den neuen Schlüssel sofort zurück, weil Merker und noch nicht gesendete Änderungen dem ersten
  Konto gehören (Regel 6). (8) Ein QR-Code oder Link, dessen Server nicht der eingetragene ist (oder wenn keiner eingetragen ist), wird erst nach einer Rückfrage
  mit dem Namen des Servers benutzt. (9) Bekannt und hingenommen: Ein Code aus dem Anmeldefenster ersetzt einen gerade unter „Gerät koppeln“ gezeigten (eine Person hat höchstens einen lebenden Code).
- **Weitere Entscheidungen vom 27.11.:** Geräte bleiben angemeldet, bis man sie entfernt (Sperren wirkt sofort); Sicherungen auf ein NAS und verschlüsselt in eine
  Cloud (Ziel noch offen; Geheimnisse wie die Passphrase besser über eine Einstellungsseite als über die Umgebung); KI künftig über die Brücke von JulOS
  (ein Schlüssel pro App, in den Einstellungen eingetippt); die Oberfläche nach dem Weg von caddy neu entwerfen (base 0.4.0, je Seite drei Entwürfe, dann bauen).

*Der folgende Absatz ist der Stand vom 25.11. und durch den oben überholt:* **Scheibe 3a (Gerätetoken und Kopplung), 3c (Freigaben im Web) und 3d (Geräte in der Verwaltung, gemeinsamer Token abschaltbar) sind gebaut und lokal committet; siehe die Abschnitte „Meilenstein 3, Scheibe …“ und die Listen „Für die Sicherheitsprüfung (3a)“, „(3c)“ und „(3d)“. Als Nächstes laut Orchestrator: 3b klein (Löschprüfung); die Sicherheitsprüfung liest 3a und 3c zusammen; die App-Änderung (ARCHITECTURE 11) bleibt ungebaut, bis das Einspielen von 1 und 2 durch ist. Das Einspielen von Meilenstein 1 und 2 steht weiter aus (Sache des Orchestrators, Liste „Für das Einspielen“).** Zuvor gilt: **Meilenstein 1 und 2 sind fertig und von zwei Sicherheitsprüfungen gelesen; als Nächstes kommt das Einspielen, danach Meilenstein 3** (Entwurf in `docs/ARCHITECTURE.md` 10 und 11; Scheiben 3a, 3c, 3d, 3b klein; die Übergabe von Heften ist zurückgestellt). **Meilenstein 1 und 2 sind fertig** (1a, 1b, 1c; lokal committet, nichts gepusht, kein Release). Der Orchestrator prüft, die Sicherheitsprüfung (eigene Sitzung) liest 1a und 1b vor dem Einspielen
(Liste unten). **Meilenstein 2 ist gebaut** (siehe unten); Meilenstein 3 beginnt erst nach den Behebungen aus der zweiten Sicherheitsprüfung und dem Startzeichen des Orchestrators. Das Einspielen auf die laufende Installation ist seine Sache, mit Sicherung davor und dem Ja des Eigentümers.

- **1a Basis eingehängt** (`base/` jetzt **0.3.4**, byteweise wie im Manifest): Konten, Sitzungen, Einrichtungsassistent, Rollen `admin` und `member`, Hub-Anmeldung, `/api/about`, `/api/health`, Einstellungen.
  `/api/v1` ist eine **eigene Tür der Basis** (SEC-07, `BaseAppOptions.Doors`), die Prüfung ist der Instanz-Token. Die Tabelle der Basis heißt `base_migrations` (DATA-04), unsere bleibt
  `schema_migrations`. Die alten Razor-Seiten (`/Notes`, `/Admin`) stehen hinter der Sitzung der Basis, mit **einer** Prüfung (`BaseSessionHandler`); Anmelde- und Abmeldeseiten und die Passwörter
  `ADMIN_PASSWORD`/`WEB_PASSWORD` sind weg. Die Startseite `/` ist eine Seite im Baukasten (Anmeldung, Einrichtung, Einstellungen, Kacheln zu `/Notes` und `/Admin`).
- **1b Besitzer:** Migration `0008_owner.sql` (leeres `owner_id`, Tabelle `assets`), Zuweisung an den ersten Administrator beim ersten Zugriff nach dem ersten Konto, Schreibregeln, Pull nur Eigenes,
  Dateien, Sicherheitsprotokoll mit Drossel, Leser sieht nur Eigenes.
- **1c Nachweis:** siehe unten (Tests, Browser, Altstand).

**Abweichungen vom Entwurf, jede einzeln** (zur Kenntnis und, wo gewünscht, zur Änderung):

1. **Zwei gleichnamige Tabellen.** `schema_migrations` (hatte die Basis anders) ist durch `MigrationTable` der Basis 0.3.2 gelöst. `instance_settings` hat die Basis ebenfalls (Schlüssel und JSON-Wert) wie
   unsere ungenutzte Baseline-Tabelle (Schlüssel und Text-Wert), und dafür gibt es in der Basis keine Einstellung: **Unsere Tabelle wird beim Start einmal in `app_instance_settings` umbenannt**
   (`DatabaseUpgrade.RenameLegacyTableAsync`, nur der Name, die Zeilen bleiben; `database/Schema.sql` heißt sie für neue Datenbanken gleich). Das ist die einzige Änderung an einer vorhandenen Tabelle außer der neuen Spalte.
2. **`/api/v1` antwortet bei fehlendem oder falschem Token jetzt mit dem Fehlerkörper der Basis** (401), vorher mit leerem Körper; und mit 401 statt 503, wenn gar kein `Sync__Token` gesetzt ist. Die App
   prüft nur den Status. Die Vertragstests wurden an dieser einen Stelle geändert (`ApiContractTests.Every_other_route_…`), alle anderen laufen unverändert.
3. **Sicherheitsköpfe der Basis auch auf `/api/v1`:** Jede Antwort bekommt jetzt `Content-Security-Policy`, `X-Content-Type-Options` usw., unter `/api` zusätzlich `Cache-Control: no-store`. Die iPad-App liest keinen davon,
   aber die Antworten sind nicht mehr byteweise die alten Kopfzeilen.
4. **JSON mit Nullwerten bleibt auf `/api/v1`.** Die Basis stellt global ein, dass `null` in Antworten fehlt (`DefaultIgnoreCondition = WhenWritingNull`). Das würde die Antworten an die App verändern (`parentId`, `payload`,
   `lastSuccess` …). `/api/v1` schreibt darum mit den Optionen des Frameworks plus `Never` (`V1Door`). **Für die Basis:** diese globale Einstellung trifft jede App, die schon eigene Antworten hat.
5. **Content-Security-Policy der alten Seiten:** Die Basis erlaubt weder `<style>`, noch `style=`, noch Inline-Skript. Die alten Seiten brauchen das. Die `<style>`-Blöcke und das eine Skript sind in Dateien
   gewandert (`wwwroot/legacy-*.css|js`); nur für `/Notes` und `/Admin` wurde zusätzlich `style-src-attr 'unsafe-inline'` erlaubt (Farben von Covern). Skripte blieben auf `'self'`. **Mit den Razor-Seiten am Ende von Meilenstein 2 weggefallen**
   (jetzt gilt überall die Richtlinie der Basis; Test: `DoorsTests.What_the_web_api_gives_is_never_kept_…`).
6. **Zuweisung nicht im Augenblick der Kontoerstellung,** sondern beim ersten Zugriff danach (die Basis hat keinen Haken dafür): beim Start, bei jeder Anmeldung einer Person und bei jedem Zugriff mit dem App-Token, einmalig
   (`OwnerDirectory`). Bis dahin gehören die Zeilen niemandem und die App gleicht wie bisher ab.
7. **Kein Fremdschlüssel von `owner_id` auf die Personen der Basis.** Sonst würde das Löschen einer Person entweder blockieren oder ihre Hefte löschen. Was mit den Heften einer gelöschten Person passiert, ist offen
   (Meilenstein 3); bis dahin bleiben sie liegen und niemand sieht sie.
8. **Rollen:** `admin` und `member` (die frühere „reader“-Rolle des Passworts entfällt). Wer lesen darf, ist jede angemeldete Person; die Verwaltung nur `admin`.
9. **Titel und Name:** `Notes` (Seiten, Manifest, Titel). Version der App heute `1.0.0` (Standard), noch nicht gesetzt.
10. **`check-app.sh`** meldet für die Kopie „unchanged“ und „up to date“ (0.3.2), und weiter zwei Regeln für die App: `OPS-01` (Compose heißt `compose.yaml`, braucht Variablen) und `CODE-07` (keine `CLAUDE.md`).
    Beides ist nicht angefasst (Einspielen und Arbeitsanweisungen sind eigene Entscheidungen).

## Bekannte Abweichungen von den Regeln der Basis (`check-app.sh`)

„Clean“ heißt für dieses Repository (Orchestrator, 24.11.2026): die Kopie von `base/` ist unverändert und aktuell, und es bleibt **nur der benannte Regelbefund zur Compose-Datei** (OPS-01/OPS-02):

1. **OPS-01 / OPS-02** (`compose.yaml` mit Variablen und `.env`, statt einer Compose-Datei ohne Variablen): **bis zum Umzug der Installation**, den der Orchestrator plant. Nichts anfassen.
2. ~~**CODE-07** (keine `CLAUDE.md`)~~ **erledigt am 25.11.2026:** Der Eigentümer hat es in diesem Chat ausdrücklich bestätigt; `CLAUDE.md` liegt im Repository (Muster der Basis, angepasst).

**Zentrale Paketverwaltung:** Die Versionen stehen jetzt in einer gemeinsamen Datei (`Directory.Packages.props`), ein zweites Paketsystem gibt es nicht; unsere Projekte nennen die Pakete nur noch ohne Version.

## Meilenstein 2, Scheibe 2a: die lesenden Wege `/api/web/v1` (25.11.2026)

Gebaut und getestet (`WebApiTests`, 7 Tests mit zwei Personen, Stichprobe: ohne Besitzer-Filter rot): `folders`, `notebooks` (mit `folder=<id>` oder `root`), `notebooks/{id}`, `notebooks/{id}/pages`, `pages/{id}` (Seite als ein Bild, wie die alte
Web-Ansicht sie zeichnete, plus Angaben zur Seite), `assets/{id}` (nur eigene Dateien, `no-store`), `grades`, `cards`, `search` (`timetable` und `news` waren kurz dabei, siehe unten). Alle hängen an der Sitzung der Basis, liefern nur Eigenes (fremde Dinge sind ein 404 mit demselben
Körper wie nicht vorhandene) und Listen kommen seitenweise (`limit` 1 bis 200, `cursor` ist die id der letzten Zeile). Der App-Token öffnet keinen davon.

**Zuschnitt gegenüber „Noten, Karten, Stundenplan, Suche soweit sie heute geht“:** Im Web gab es davon bisher nichts. Noten und Karten sind **Listen** (ohne Durchschnitt: die Rechenregeln des Schuljahres stehen in der Swift-Logik); der Stundenplan **kam zunächst als Sonderfall dazu und ist auf Wunsch des Orchestrators wieder draußen** (er kommt mit Meilenstein 4); die Suche findet **Namen von Ordnern und Heften** (der erkannte Text liegt nur auf dem iPad).

### Scheibe 2b: die Leseseiten im Baukasten (25.11.2026)

`wwwroot/app.js` mit `shell()`, Seiten in `wwwroot/pages/` (`library.js`, `study.js`, `util.js`), Texte `i18n/de.js` und `en.js`. Bibliothek (Ordner und Hefte als Kacheln mit Cover), Ordner (mit Verweisen zu Noten und Karten), Heft (Seitenliste),
Seite (das Bild der Seite wie die alte Web-Ansicht; Scan, PDF-Verweis, Überschrift, gedruckter Text, Lösung, Ergänzungen, vor und zurück), Noten und Karten als Listen, Suche nach Namen, Einstellungen (der Stundenplan war kurz dabei und ist wieder draußen, siehe unten). Das Bild einer Seite kommt
als SVG vom Server und wird als **Knoten** eingesetzt (nie als Markup): Skripte, Ereignis-Attribute und fremde Verweise fallen weg, `style=`-Attribute (die die Richtlinie der Basis ignorieren würde) werden über das Objektmodell gesetzt. Die Farben eines Covers kommen aus den
Daten und werden ebenso über das Objektmodell gesetzt; `app.css` hat die eine Farbvariable (Akzent 75) und sonst nur Form. Der Service Worker nimmt `/pages/` in die statische Hülle auf (`notes-v3`).
Geprüft im Browser mit Testdaten: Bibliothek, Ordner, Heft, Seite (mit Strichen, Objekt, Lösung, Ergänzungen), Whiteboard, Scan, Noten, Karten, Suche, bei breit und 390 px, hell und dunkel (das Blatt bleibt hell). Tests: `WebPagesTests` (Texte vollständig und gleich in beiden Sprachen,
keine Markup-Erzeugung, keine eigene Farbe). **Fehlt dem Baukasten etwas, das auch andere Apps brauchen würden?** Zwei Kleinigkeiten, die ich hier gelöst habe und nenne: ein Kachelraster mit Titelbild (hier `.cover` und `.tile.notebook`) und ein Abschnittstitel (`.section-title`).

**Änderung nach dem Urteil des Orchestrators (25.11.2026):** Der **Stundenplan ist nicht in Meilenstein 2.** Die Wege `timetable` und `news`, die Seite, der Menüpunkt, die Texte, der Test und die Bilder dazu sind wieder entfernt; er kommt mit Meilenstein 4 (PLAN-1.0.md). Die Suchseite sagt in einem Satz, dass der Text in den Seiten noch nicht durchsucht wird.
Die Verwaltung zeigt, wenn die Zuweisung der alten Hefte gescheitert ist (`claimFailed` in der Übersicht, mit dem Hinweis auf Neustart nach Behebung); die Meldung im Protokoll sagt dasselbe. Test: `SecurityFindingsTests.A_claim_that_fails_…` (503 und Hinweis) und `…A_lock_hits_the_one_address_and_no_other`.

### Scheibe 2c und 2d: die Verwaltung im Baukasten, keine Razor-Seite mehr (25.11.2026)

- **Verwaltung als JSON** (`/api/web/v1/admin/...`, `RequireRole("admin")`, Wächter der Basis): `overview`, `school/import`, `codex` (Status, wartender Code, Einstellungen, Nutzung), `codex/login|cancel|logout`, `codex/settings`, `profiles` (lesen, ändern, zurücksetzen), `backups` (lesen, von Hand sichern). Test: `AdminApiTests` (ohne Sitzung 401, als `member` 403 an jedem Weg;
  Einstellungen und Profile speichern und ablehnen; die Anmeldung mit Gerätecode und Abbrechen; Sicherung von Hand mit einem Ersatz für `pg_dump`; Hinweis zum Schlüssel).
- **Seiten:** `pages/admin.js` (Überblick, KI-Verbindung mit Anmeldung per Gerätecode und Nachsehen alle 5 Sekunden, KI-Profile, Sicherungen), eine `capsule` als Unterleiste. Im Menü „Verwaltung“ nur für `admin`.
- **Razor ist weg:** `Pages/`, die Sitzungsprüfung für Razor, `AdminFormat`, die alten Stile und das alte Skript sind gelöscht, ebenso `AddRazorPages`, `UseAuthentication/Authorization` und die gelockerte Richtlinie (`style-src-attr 'unsafe-inline'`). **Überall gilt jetzt die Richtlinie der Basis unverändert** (Test:
  `DoorsTests.What_the_web_api_gives_is_never_kept_…`). Die alten Adressen leiten um: `/Notes` nach `/#/`, `/Notes/{id}` nach `/#/notebook/{id}`, `/Admin` nach `/#/admin`, `/Admin/Codex|Profiles|Backups` nach `/#/admin/…` (ohne Sitzung zeigt die Startseite die Anmeldung). `/Notes/Asset/{id}` gibt es nicht mehr.
- **Tests:** 326, davon **321 grün**; die 5 roten sind Backup-Tests, die das `pg_dump` der Version 18 brauchen (siehe oben). Weggefallen sind die Tests der Razor-Seiten (`AdminTests`, `WebReaderTests`); ihre Fälle stehen als `AdminApiTests`, `WebApiTests`, `OwnerTests`, `DoorsTests`. `AdminHost` steht jetzt in `AdminHost.cs`.
- **Bilder** in `docs/screenshots/` (`web-*.png`, headless Chromium gegen den Server mit Testdaten): breit (1280 × 800) Bibliothek, Ordner, Heft, Seite, Whiteboard, Noten, Karten, Suche, Verwaltung, KI-Verbindung, KI-Profile, Sicherungen; Telefon (390 × 844) Bibliothek, Seite, Noten, Verwaltung. Das dunkle Aussehen habe ich **im Browserfenster** gesehen (Telefon und breit, auch das Blatt bleibt hell), aber **nicht als Datei festgehalten**: Der Headless-Browser ignoriert hier die Einstellung für dunkel.
- **Nicht geprüft:** die Anmeldung über den Hub, der echte Abgleich mit dem iPad, HTTPS; „Jetzt abrufen“ der Schule und die echte Codex-Anmeldung (nur gegen Ersatzprogramme); die Sicherung mit dem echten `pg_dump`.
- **Was dem Baukasten fehlt und ich hier gelöst habe** (zur Prüfung, ob es in die Basis gehört): ein Kachelraster mit Titelbild (`.cover`, `.tile.notebook`), ein Abschnittstitel (`.section-title`), eine Seitenansicht (`.sheet`, nur `notes`), eine Codeanzeige (`.code`).

## Meilenstein 3, Scheibe 3a: Gerätetoken und Kopplung (25.11.2026, nur der Server und die Seite im Web; lokal committet, nichts gepusht)

Der Stand davor ist als lokaler Tag `m2-geprueft` markiert (letzter Commit vor 3a: `0859332`). Entwurf: ARCHITECTURE 10.1 (dort steht kursiv, wo der Bau vom Entwurf abweicht) und 11 (die App-Änderung, **nicht gebaut**).

**Was gebaut ist:**
- **Migration `0009_devices.sql`:** `device_tokens` (nur der SHA-256 des Tokens, `revoked_at`, `last_seen` höchstens einmal je Minute) und `pairing_codes` (SHA-256, `expires_at`, eindeutig je Person). Kein Fremdschlüssel zu den Personen (wie `owner_id`).
- **`DeviceStore`** (`Admin/DeviceStore.cs`): Code erzeugen (10 Zeichen Base32 = 50 Bit, zehn Minuten, ein gültiger Code je Person), Code einlösen (alle gültigen Codes werden in fester Zeit verglichen; der Treffer wird mit `delete … returning` verbraucht, zwei gleichzeitige Anfragen bekommen höchstens ein Token), Token suchen, auflisten, entfernen.
- **Die Tür `/api/v1`:** (1) `POST /api/v1/pair` ist die **einzige** Ausnahme außer `/status`: genau dieser Pfad (Ordinal, keine andere Schreibweise, kein Schrägstrich am Ende), nur `POST`; jede Ablehnung hat dieselbe Antwort (401, ein Körper), nur die Bremse antwortet 429; nur über https (nach den vertrauenswürdigen Proxys) oder `localhost` von der Maschine selbst; Körper höchstens 2 KB, selbst gelesen. (2) Ein Token mit `nt1_` wird zuerst unter den Gerätetoken gesucht (nicht entfernt, Person aktiv), sonst gilt die alte Prüfung mit dem Instanz-Token (unverändert). Das Gerät steht für **seine** Person, auch ein Mitglied; `SyncOwner.Device` ist der Gerätename, also nennt das Sicherheitsprotokoll das Gerät.
- **Bremse für die Kopplung:** drei falsche Codes von einer Adresse sperren die Adresse bis zum Ende der Minute, **auch für einen richtigen Code** (429); eine Zeile `api.pair_refused` je Adresse und Stunde.
- **Web `/api/web/v1/devices`** (Sitzung, nur eigene Geräte): `GET` (Name, gekoppelt am, zuletzt gesehen, Adresse gekürzt), `POST /pairing` (frischer Code des zweiten Faktors, wird verbraucht, falsche zählen mit der Bremse der Basis für das Konto; Hub-Personen ohne eigenen zweiten Faktor: 409 `pairing.needs_totp`), `DELETE /{id}` (fremde oder unbekannte id: 404). Protokollzeilen `pairing.code_made`, `device.paired`, `device.removed`.
- **Seite:** Karte „Gerät koppeln“ in den Einstellungen (`pages/devices.js`, Texte de/en): Liste der Geräte mit „Entfernen“ (Rückfrage), Eingabe des Codes, danach der Kopplungscode groß, als QR-Code (`<Adresse>/#pair=<CODE>`) und mit Rückwärtszähler; die Seite schaut alle 4 Sekunden in die Liste und beendet die Anzeige, sobald ein neues Gerät da ist. Bei `http` (außer `localhost`) steht ein Hinweis statt des Formulars. Im Browser angesehen: breit hell, 390 px dunkel; Kopplung mit `curl` gegen den lokalen Server, Entfernen mit Rückfrage; keine Fehler in der Konsole.

**Nicht gebaut in 3a (bewusst):** die App-Änderung (Abschnitt 11, auch das zusätzliche Feld `pairing` in `/api/v1/status`, das erst mit ihr kommt), das Abschalten des gemeinsamen Tokens und die Geräteübersicht des Administrators (3d), die Löschprüfung (3b); Freigaben (3c) kamen danach. **Der gemeinsame Token gilt unverändert weiter.**

**Tests:** `DeviceTests` (21, davon 2 ohne Datenbank; der Test des Zählers der Bremse gibt ihr eine unerreichbare Datenbank für die Protokollzeile); der Testhost kann mit `X-Test-Remote` als eine andere Adresse sprechen (`AdminHost`). **Gesamtlauf nach 3a: 400 von 405 grün; rot sind dieselben fünf Backup-Tests wie vorher (`pg_dump` 17 gegen Server 18, in der CI grün).** Geprüft, dass sie beißen: mit einer Schreibweise ohne Rücksicht auf Groß- und Kleinschreibung und ohne https-Prüfung schlagen zwei Tests fehl.

### Für die Sicherheitsprüfung (3a)

| Tür oder Regel | Was gilt | Wo der Code steht | Wo der Test steht |
|---|---|---|---|
| `POST /api/v1/pair` | ohne Token offen, aber **nur** dieser Pfad und nur `POST`; alles andere (`GET`, `PUT`, `HEAD`, `DELETE`, `PATCH`, `OPTIONS`; `/API/V1/PAIR`, `/api/v1/pair/`, `/pair/x`, `/pairs`, `//`, `%2F`) bleibt 401, und ein Code wird dabei nie berührt | `V1Door.IsPairRequest`, `PairAsync` | `DeviceTests.Only_exactly_POST_api_v1_pair_is_open_…` |
| Nur über https | über http (auch mit `X-Forwarded-Proto: https` von einer Adresse, der der Server nicht traut): abgelehnt, **Code bleibt unverbraucht**, zählt nicht für die Bremse; mit dem Kopf von einem vertrauenswürdigen Proxy oder von `localhost` (Loopback): geht | `V1Door.ArrivedSecurely` | `…Pairing_is_refused_over_http_…` |
| Antwort verrät nichts | nie gewesen, abgelaufen, benutzt, über http, leerer Körper: gleicher Status, gleicher Körper (bis auf die Anfragekennung), gleicher Inhaltstyp | `PairRefused` | `…The_answer_is_the_same_…` |
| Ein Code, einmal | zweite Einlösung 401; sechs gleichzeitige Einlösungen: ein Token; ein neuer Code ersetzt den alten | `DeviceStore.RedeemAsync`, Index `pairing_codes_person` | `…A_code_works_exactly_once_…`, `…Two_requests_with_the_same_code_at_once_…` |
| Zehn Minuten | bis zur letzten Sekunde, danach nicht; abgelaufene werden beim nächsten Erzeugen gelöscht | `DeviceStore` (Uhr: `TimeProvider`) | `…A_code_works_for_ten_minutes_…` (mit `ManualTime`) |
| Nur Hashes | in der Datenbank steht weder Code noch Token im Klartext; ein verbrauchter Code ist **gelöscht**; die Antwort hat genau vier Felder | `DeviceStore` | `…Only_the_hash_of_a_token_and_of_a_code_is_stored_…` |
| Bremse | drei falsche Codes sperren die Adresse für den Rest der Minute, auch für den richtigen Code (429, `Retry-After`); andere Adressen sind frei; eine Protokollzeile ohne Code | `TokenBrake.PairFailed`, `PairWait` | `…Three_wrong_codes_…`, `…The_pairing_brake_locks_on_the_third_…` (mit `ManualTime`) |
| Körper | über 2 KB, kein JSON, `null`, Feld mit falscher Art: wie ein falscher Code | `ReadPairRequestAsync` | `…A_body_that_is_too_large_or_not_ours_…` |
| Gerätetoken öffnet nur `/api/v1` | an `/api/web/v1/**`, `/api/people`, `/api/auth/**`, `/admin`: 401; eine Sitzung öffnet nichts unter `/api/v1` | `V1Door.CheckAsync` | `…A_device_token_opens_nothing_outside_api_v1_…` |
| Gerät und Person | jedes Gerät schreibt und liest nur für **seine** Person (Zeilen, Pull, Dateien); ein fremdes Gerät kann eine fremde Zeile nicht überschreiben (die Zeile bleibt, `accepted` 0), eine fremde Datei nicht finden; der alte Token steht weiter für den ersten Administrator | `OwnerDirectory.ForDeviceAsync`, `SyncOwner` | `…A_device_writes_and_reads_only_for_its_person_…` (zwei Personen, zwei Geräte, alter Token) |
| KI, Stundenplan-Feed, Paperless (je einmal für alle) | `/api/v1/ai/**`, `/school/**`, `/export/**` antworten dem Gerät eines gewöhnlichen Mitglieds mit 403; der gemeinsame Token, die festgeschriebene Person und Administratoren kommen durch; `sync` und `assets` sind für alle Geräte wie vorher | `V1Door.OnlyWhatIsHeldForEverybody`, `TokenOwner.Privileged` | `DevicesAdminTests.The_AI_the_school_feed_and_the_archive_are_not_for_the_device_of_an_ordinary_member_…` |
| Entfernen | ein entferntes Gerät bekommt sofort 401 (keine Zwischenspeicherung), das andere Gerät der Person geht weiter; eine Person kann nur eigene Geräte entfernen (fremd und unbekannt: gleiche 404); die Liste zeigt nur Eigenes, nie Token oder Hash | `DeviceStore.RemoveAsync`, `DevicesApi` | `…A_removed_device_gets_401_at_once_…` |
| Gesperrte Person | ihr Gerät bekommt 401, ein Code von ihr gibt kein Token (und ist verbraucht); die Geräte der anderen gehen weiter | `DeviceStore.FindAsync`, `RedeemAsync` | `…The_device_of_a_blocked_person_…`, `…A_code_of_a_person_who_has_been_blocked_…` |
| Falsche Gerätetoken | 401, zählen wie jedes falsche Token (Bremse je Adresse), ein richtiges geht von der gesperrten Adresse trotzdem durch | `V1Door.CheckAsync` | `…A_wrong_device_token_is_401_…` |
| Code erzeugen | nur mit Sitzung **und** frischem Code des zweiten Faktors (der verbraucht wird); falsch: 403 `totp.wrong`; fünf falsche sperren **das Koppeln** dieses Kontos (Schlüssel `acct:` der Basis, 30 Sekunden und länger; die Anmeldung nutzt `user:` und ist davon **nicht** gesperrt); die Fehlversuche zählen aber auch für den Schlüssel der **Adresse** (`ip:`, zehn je Minute), den auch die Anmeldung von dieser Adresse benutzt | `DevicesApi` (`/pairing`) | `…A_code_needs_a_fresh_code_of_the_second_factor_…`, `…Wrong_codes_of_the_second_factor_lock_…`, `…A_person_without_a_second_factor_here_…` |
| Anonym | jeder Weg unter `/api/web/v1` (auch die neuen) ohne Sitzung: 401 | Wächter der Basis | `AdminApiTests.Only_an_administrator_gets_in_at_any_path` (liest die Endpunkte des Servers) |
| Protokoll | Verstoß gegen die Schreibregeln nennt Person **und Gerätename**, nie `app-token`; Kopplung, Code, Entfernen als Zeilen; nie Token oder Code | `SecurityLog`, `V1Door.PairAsync`, `DevicesApi` | `…The_security_log_names_the_device_…` |
| Alter Vertrag | `/api/v1` unverändert für den alten Token; Vertragstests unverändert grün | – | `ApiContractTests`, `DoorsTests`, `OwnerTests` |

**Bekannte Lücken und Grenzen von 3a (ohne Beschönigung):**
- **Die Zeit der Antworten ist nicht gemessen.** Für nie gewesen, abgelaufen und benutzt macht der Server dieselben Abfragen (Liste der gültigen Codes, Suche der Person mit einer Kennung, die es nicht gibt), aber ein Zeittest fehlt. Ein Code einer **gesperrten** Person braucht eine Abfrage mehr als ein unbekannter (nur wer einen gültigen Code erraten hat, kann es sehen).
- **Ablehnung über http, zu großer Körper und Bremse** antworten schneller als die übrigen, weil sie die Datenbank nicht berühren; sie hängen nicht vom Code ab. Die Bremse antwortet 429 statt 401: das verrät nur, dass die Adresse gesperrt ist.
- **Der https-Test hängt an `ProxyTrust`.** Solange in der Installation keine Proxys eingetragen sind, glaubt der Server jedes private Netz (so ist die Basis): Ein Gerät im selben Netz, das den Port **direkt** erreicht, kann `X-Forwarded-Proto: https` setzen und die Prüfung umgehen. Das schützt nur die Vertraulichkeit des Codes auf dem Weg, nicht vor dem Erraten (die Bremse gilt unabhängig). Abhilfe: die Proxys eintragen und den Port nur dem Proxy zugänglich machen (steht in der Liste „Für das Einspielen“). Eine Verbindung ohne Adresse (Unix-Socket) gilt für die Ausnahme `localhost` als Loopback, aber nur, wenn der Kopf `Host` `localhost` heißt.
- **Die Ausnahme `localhost` der https-Prüfung** (der Name `localhost` im Kopf `Host` **und** eine Verbindung von der Maschine selbst): Steht ein Proxy **auf demselben Rechner**, dem der Server nicht traut (`ProxyTrust`) oder der `X-Forwarded-For` nicht schickt, und gibt er den Kopf `Host: localhost` weiter, dann sieht der Server jede Anfrage als „von der Maschine selbst“, und die Prüfung auf https entfiele (die Bremse nach Adresse zählte dann auch nur diese eine Adresse). Darum: Proxys eintragen (Einspiel-Liste) und den Proxy den Kopf `Host` nicht auf `localhost` umschreiben lassen.
- **Ein paralleler Schwall von einer Adresse bekommt mehr als drei Versuche** (die Bremse zählt Fehlversuche, nachdem sie ausgewertet sind; sechs gleichzeitige Anfragen können alle noch durch). Bei 50 Bit und zehn Minuten Gültigkeit ist das in Ordnung und hier festgehalten.
- **Gerätetoken überleben** „andere abmelden“, ein neues Passwort und das Zurücksetzen des zweiten Faktors: Sie sind ein eigener Schlüssel je Gerät und keine Sitzung. **Entscheidung** (nach dem Vorschlag der Prüfung): Die Karte „Gerät koppeln“ hat einen Knopf „Alle Geräte entfernen“ (`DELETE /api/web/v1/devices`, Protokollzeile `device.removed_all`, Test); die Kopplung ans Ende der Sitzungen zu binden wäre überraschend (das iPad müsste nach jedem Passwortwechsel neu gekoppelt werden). Test: `DeviceTests.Device_tokens_survive_…`.
- **Die Zeilen im Protokoll für gesperrte Adressen** haben ein Stundenbudget: höchstens drei Zeilen je Art und Stunde; was darüber liegt, wird gezählt und mit einer Zeile `…_summary` zu Beginn der nächsten Stunde nachgetragen (`HourlyLines`, für `api.pair_refused` und `api.token_refused`). Ein Schwall vieler Adressen kann die übrigen Einträge so nicht mehr verdrängen. Wird danach nie wieder eine Adresse gesperrt, bleibt die Sammelzeile aus.
- **Das Einlösen eines Codes ist atomar** (Löschen des Codes und Anlegen des Tokens in einer Transaktion; ein Fehler dazwischen lässt den Code, wie er war; Test mit einem Auslöser, der das Anlegen verweigert). Gerätenamen werden zwischen Textelementen gekürzt (60 Elemente, 240 Zeichen), ohne Steuer-, Bidi- und Formatzeichen (die Verbinder der Emoji bleiben).
- **Der Code ist ein Geheimnis mit 50 Bit und nur ein ungesalzener SHA-256 in der Datenbank:** Wer die Datenbank in den zehn Minuten liest, kann ihn offline durchprobieren (Größenordnung von Stunden auf einer starken Grafikkarte, also **nach** Ablauf des Codes); danach ist er wertlos. Der Gerätetoken hat 256 Bit und ist unproblematisch.
- **Keine Obergrenze für die Zahl der Geräte je Person** (jede Kopplung braucht aber einen frischen zweiten Faktor, also höchstens ein Gerät je 30 Sekunden). Entfernte Zeilen bleiben für das Protokoll in der Tabelle.
- **Hub-Personen** ohne eigenen zweiten Faktor können in 3a **nicht koppeln** (409 mit einem Satz); wie sie es dürfen (zum Beispiel eine frische Anmeldung am Hub), ist eine offene Entscheidung. Die einzige Person, die heute hier ist, meldet sich mit Passwort und zweitem Faktor an.
- **Die Fehlversuche beim zweiten Faktor (Kopplung und Schalter des gemeinsamen Tokens) zählen für das Konto im Schlüssel `acct:` und für die Adresse im Schlüssel `ip:`.** Fünf falsche sperren das Koppeln und die Schalter für dieses Konto; die Anmeldung zählt das Konto unter `user:` und bleibt davon frei. Der Zähler der Adresse ist derselbe wie bei der Anmeldung: wer von einer Adresse zehnmal in der Minute falsche Codes schickt, sperrt von dort auch die Anmeldung. (Berichtigt nach der Sicherheitsprüfung: Es stand dort, auch die Anmeldung des Kontos sei gesperrt; das ist falsch.)
- **Nicht geprüft:** die App (die Kopplung ist nur mit `curl` und in Tests gegangen), das **Scannen** des QR-Codes (nur das Bild im Browser gesehen, nicht mit einer Kamera gelesen), https und Proxy im echten Netz, hell im schmalen Fenster, Bedienung mit Bildschirmleser, die Seite im Safari. Das Feld `pairing` in `/api/v1/status` fehlt noch (kommt mit der App).
- Gerätenamen und Adressen sind Text der Person beziehungsweise des Netzes: Steuerzeichen werden entfernt, höchstens 60 Zeichen, die Seite setzt sie als Text (nie als HTML). Gespeichert wird die letzte Adresse des Geräts (Datenschutz: sie steht nur in der Liste der Person, gekürzt).

## Meilenstein 3, Scheibe 3c: Freigaben im Web (25.11.2026, lokal committet, nichts gepusht)

Entwurf: ARCHITECTURE 10.2 (kursiv, wo der Bau abweicht). **Ein Heft, nur lesen, nur im Web:** der Abgleich ändert sich nicht; das iPad der Empfängerin bekommt freigegebene Hefte erst mit Stufe 2.

**Was gebaut ist:**
- **Migration `0010_shares.sql`:** `shares(id, notebook_id, owner_id, recipient_id, mode, created_at, revoked_at)`; `mode` hat eine `check`-Bedingung auf `read` (die Tabelle kennt keinen anderen Modus); höchstens eine gültige Freigabe je Heft und Person (teilweise eindeutiger Index); Entziehen setzt `revoked_at`, Neuteilen macht eine neue Zeile.
- **`ShareStore`** (`Backend/Library/ShareStore.cs`): fragt bei **jeder** Anfrage die Tabelle, nichts wird behalten. `FindAsync` (Freigabe für Person und Heft; das Heft muss noch der Besitzerin gehören), `FindForPageAsync` (die Seite muss in einem freigegebenen Heft liegen **und** der Besitzerin gehören), `AssetInNotebookAsync` (Datei kommt als Cover, als Scan oder PDF einer Seite oder als Bild, Sticker oder Aufnahme auf einer Seite des Hefts vor; Zeilen im Papierkorb und gelöschte zählen nicht; alle Zeilen müssen der Besitzerin gehören).
- **Wege** (`Api/SharesApi.cs`, hinter der Sitzung): Empfängerin: `GET /shared`, `/shared/notebooks/{id}`, `…/pages`, `/shared/pages/{id}`, `/shared/assets/{id}`; Besitzerin: `GET`/`POST /notebooks/{id}/shares`, `DELETE /shares/{id}`; alle: `GET /people` (nur Name und id der anderen aktiven Personen, die sich anmelden können; Entscheidung des Orchestrators). Die Seite wird über den **Leser der Besitzerin** gelesen, also so wie sie sie selbst sieht, aber nur durch die Freigabe dieses einen Hefts. Das Bild einer Seite lädt Dateien vom Pfad `/shared/assets/…` (Erlaubnisliste in `SvgAllowList.cs` und `pages/util.js`: `(shared/)?assets`).
- **Teilen:** nur die Besitzerin; ein Heft, das es nicht gibt, nicht ihr gehört oder im Papierkorb liegt, ist 404 (auch für `{recipientId}` = sie selbst, wenn das Heft nicht ihr gehört: das Heft wird zuerst geprüft); an sich selbst: 400 `share.self`; Person unbekannt, gesperrt oder noch nicht eingerichtet: 404 `share.person`; zweimal an dieselbe Person: dieselbe Freigabe (200).
- **Protokollzeilen** `share.created` und `share.revoked`: Person, **Name des Gegenübers und Heft-id**, kein Titel, kein Inhalt.
- **Seite:** „Teilen“ am eigenen Heft (Dialog: wer hat es, „Entziehen“, Person wählen; er schließt sich beim Seitenwechsel), „Mit mir geteilt“ in der Bibliothek (Kacheln mit „von Name“), geteiltes Heft und geteilte Seite unter `#/shared/notebook/…` und `#/shared/page/…` mit dem Hinweis „Du kannst es nur lesen“ (kein „Teilen“, kein Weg zum Schreiben). Im Browser angesehen (als `viewer1`, mit einem von Hand angelegten Heft einer zweiten Person und einer Freigabe): breit hell und 390 px dunkel, Teilen, Entziehen, Lesen von Heft und Seite mit Strich; keine Konsolenfehler.

**Nicht gebaut in 3c (bewusst):** Freigabe von Ordnern; Suche in geteilten Heften (die Suche liest nur Eigenes); „Freigabe verlassen“ durch die Empfängerin; eine Übersicht aller Freigaben der Besitzerin und eine Meldung an die Empfängerin; das Löschen von Freigaben beim Löschen einer Person (3b).

**Tests:** `SharesTests` (17; drei Personen: Ada besitzt, Bea bekommt, Cleo ist Dritte). **Gesamtlauf nach 3c: 421 Tests, 415 grün; rot sind dieselben fünf Backup-Tests (`pg_dump` 17 gegen Server 18).** Ein Test von 3a (`DeviceTests`) schlug im ersten Gesamtlauf einmal fehl, weil ein Zeitschritt des zweiten Faktors mitten im Test wechselte; die Hilfsfunktion nimmt jetzt immer den ältesten noch gültigen, noch nicht benutzten Schritt (danach 37 von 37 grün in `DeviceTests` und `SharesTests`). Geprüft, dass sie beißen: ohne die Bedingung „Datei gehört der Besitzerin“ und ohne die Prüfung auf `revoked_at` schlagen drei Tests fehl.

### Für die Sicherheitsprüfung (3c; zusammen mit 3a)

| Tür oder Regel | Was gilt | Wo der Code steht | Wo der Test steht |
|---|---|---|---|
| Lesen durch eine Freigabe | `shared/**` öffnet nur Hefte, die mit der Person **jetzt** geteilt sind; jedes andere Heft derselben Besitzerin, ihre Seiten, Dateien, Ordner und fremde ids: 404; eine Dritte: überall 404; die Besitzerin selbst über die Wege der Empfängerin: 404 | `SharesApi`, `ShareStore.FindAsync`/`FindForPageAsync` | `SharesTests.Bea_reads_the_shared_notebook_…`, `…A_share_opens_one_notebook_and_not_another_…` |
| Dateien | nur wenn sie im geteilten Heft vorkommen **und** der Besitzerin gehören; weder lose Dateien noch Dateien nur eines anderen Hefts noch die Datei einer Dritten, die das Heft nennt | `ShareStore.AssetInNotebookAsync`, `AssetService.OpenAsync(id, besitzerin)` | `…A_share_opens_one_notebook_…`, `…A_file_that_the_shared_notebook_names_but_that_belongs_to_somebody_else_…` |
| Fremde Zeilen unter dem Heft | eine Zeile einer Dritten, die unter die id eines (damals noch nicht vorhandenen) Hefts geschrieben wurde, wird weder gelistet noch geöffnet, ihre Dateien werden nicht gegeben (alle Abfragen verlangen `owner_id` der Besitzerin) | `ShareStore`, `LibraryReader` mit Besitzerin | `…A_stray_row_of_somebody_else_under_the_shared_notebook_…` |
| Entzug | wirkt bei der nächsten Anfrage auf allen Wegen; Empfängerin und Dritte können nichts entziehen (404 wie für eine unbekannte id); Neuteilen geht | `ShareStore.RevokeAsync` (nur mit `owner_id`) | `…Taking_a_share_back_works_with_the_next_request_…` |
| Papierkorb und Löschen | ein Heft im Papierkorb oder gelöscht ist für die Empfängerin weg und nicht in ihrer Liste; aus dem Papierkorb geholt, ist die Freigabe wieder da (siehe Grenzen); eine Seite im Papierkorb samt einer Datei, die nur sie brauchte, ebenso weg | `LibraryReader` (Besitzerin), `ShareStore` | `…A_notebook_in_the_trash_or_deleted_…`, `…A_page_in_the_trash_…` |
| Wer teilen darf | nur die Besitzerin, nur ein Heft (nicht Ordner, Seite, Strich), nicht im Papierkorb, nicht mit sich selbst, nur mit einer aktiven Person; eine Nicht-Besitzerin bekommt immer 404, auch beim Teilen mit sich selbst | `ShareStore.CreateAsync` | `…Only_the_owner_shares_…`, `…The_owner_sees_who_has_the_notebook_…` |
| Weitergeben | eine Empfängerin kann das Heft weder weiterteilen noch die Freigaben ansehen | wie oben | `…With_three_people_each_reads_what_was_shared_with_them_…` |
| Abgleich unverändert | der Pull der Empfängerin liefert nichts Geteiltes; ihr Push kann das geteilte Heft nicht ändern; es gibt unter `shared/**` nur `GET`; die Tabelle kennt nur den Modus `read` | `SyncService` (unverändert), `0010_shares.sql` | `…The_sync_of_the_recipient_…`, `…A_share_can_only_read_…` |
| Tür | App-Token und ohne Sitzung: 401 für alle neuen Wege; jeder Weg unter `/api/web/v1` (auch die neuen) ohne Sitzung 401 | Wächter der Basis | `…The_app_token_and_a_device_token_open_nothing_of_the_shares_…`, `AdminApiTests.Only_an_administrator_gets_in_at_any_path` |
| Namensliste | nur `id` und `name`, nur aktive Personen, ohne die Fragende; nur mit Sitzung | `ShareStore.PeopleAsync` | `…The_names_list_gives_name_and_id_…` |
| Protokoll | `share.created`, `share.revoked`: Person, Gegenüber, Heft-id; nie ein Titel oder Inhalt | `SharesApi` | `…Sharing_and_taking_back_are_written_…` |
| SVG-Erlaubnisliste | `href` an `image` nur auf `/api/web/v1/assets/<guid>` oder `/api/web/v1/shared/assets/<guid>`; sonst fällt es weg | `SvgAllowList.cs`, `pages/util.js` | `…The_page_lets_the_shared_path_…`, `SvgAllowListTests` |

**Bekannte Lücken und Grenzen von 3c (ohne Beschönigung):**
- **Eine Freigabe lebt mit dem Heft:** Legt die Besitzerin das Heft in den Papierkorb und holt es zurück, haben die Empfängerinnen wieder Zugriff (die Zeile `shares` bleibt gültig). Das ist Absicht (Entziehen ist ein eigener Schritt). **Damit sie es weiß** (Entscheidung des Orchestrators): Die Seite des eigenen Hefts sagt immer „Dieses Heft ist geteilt mit …“ und den Satz, dass sie nach dem Zurückholen wieder dabei sind. Der Papierkorb und das Zurückholen gibt es nur auf dem iPad (die Web-App hat keinen Papierkorb, die iPad-App ändert sich nicht), also steht der Satz dort, wo sie das Heft im Web öffnet, **nicht im Augenblick des Zurückholens**.
- **Die Freigaben einer gesperrten Besitzerin sind zu** (Entscheidung des Orchestrators, umgesetzt: eine Bedingung `users.state = 'active'` in denselben drei Abfragen; Test `SharesTests.The_shares_of_a_blocked_owner_are_closed_…`): alle Wege unter `shared/**` für ihre Hefte antworten 404, die Freigaben bleiben als Zeilen bestehen und gelten nach dem Entsperren wieder.
- **Der Inhalt eines geteilten Hefts ist alles, was die Besitzerin sieht:** Überschriften, gedruckter Text, **Lösung und Ergänzungen** der Seiten, Zeichnungen, Dateien. Es gibt keine Auswahl; der Teilen-Dialog sagt es in einem Satz.
- **Die Namensliste zeigt jeder Person alle anderen Personen der Installation** (Entscheidung des Orchestrators, eine Familie). Bei einem größeren Kreis wäre es eine Einstellung.
- **Schreibt eine Dritte eine Zeile unter eine noch nicht vorhandene Eltern-id** (bekannte Lücke aus 1b), bleibt die Zeile bei ihr; die Freigabe zeigt sie nicht (getestet). Weiterhin ungeklärt ist, was die Besitzerin in ihrer App dann sieht.
- **Dateien werden über den JSON-Text der Zeilen gefunden** (`assetID`, ohne Rücksicht auf Groß- und Kleinschreibung). Eine Zeile mit anderer Schreibweise des Schlüssels würde nicht gefunden (die Datei bliebe dann unzugänglich, nie zu offen).
- **Nicht geprüft:** das Lesen als zweite angemeldete Person im Browser (ich habe als `viewer1` gelesen, mit Zeilen und Freigabe, die ich in der Wegwerfdatenbank von Hand angelegt habe; die Wege selbst sind mit Sitzungen von drei Personen getestet), Safari, Bedienung mit Bildschirmleser, hell im schmalen Fenster, große Bibliotheken (jede Anfrage nach einer geteilten Seite oder Datei geht alle Freigaben der Person durch und liest je Freigabe die Hefte des Eigentümers; die Kosten wachsen mit der ganzen Bibliothek des Eigentümers und der Zahl der Freigaben, nicht nur mit dem einen Heft).
- **Der zeitabhängige Test ist ersetzt:** `SecurityFindingsTests.The_claim_finishes_although_…` gab die Anfrage nach 250 ms auf und war unter Last rot. Jetzt wartet er, bis die Zuweisung auf dem Server läuft (`pg_stat_activity`), und bricht dann ab; die Uhr spielt keine Rolle mehr. Geprüft, dass er beißt: mit dem Abbruchzeichen der Anfrage statt dem des Programmendes schlägt er fehl.

## Meilenstein 3, Scheibe 3d: Geräte in der Verwaltung, der gemeinsame Token (25.11.2026, lokal committet, nichts gepusht)

Entwurf: ARCHITECTURE 10.1 („Ablösen des alten Tokens“, „Verwaltung der Geräte“).

**Was gebaut ist:**
- **Migration `0011_shared_token.sql`:** `shared_token_seen(address, first_seen, last_seen)`: Wer den gemeinsamen Token benutzt, wird nur als **Adresse** (wie der Server sie sieht, IPv6 auf das Netz gekürzt) mit erstem und letztem Mal festgehalten, höchstens einmal je Minute je Adresse, Zeilen älter als 30 Tage werden beim Schreiben gelöscht. Kein Token, kein Pfad, kein Inhalt.
- **`SharedToken`** (`Admin/SharedToken.cs`): der Schalter steht in der Datenbank (`app_instance_settings`, Schlüssel `shared_token_off`), nicht in der Umgebung, und wird bei **jeder** Anfrage mit dem gemeinsamen Token gelesen. Ist er aus, antwortet die Tür auch dem **richtigen** Token mit 401, **ohne** es als falsches Token zu zählen (es ist kein Angriff; die Bremse sperrt die Adresse nicht) und mit einer Protokollzeile `api.token_switched_off` je Adresse und Stunde, damit ein vergessenes Gerät auffällt. Geräte mit eigenem Token und `/api/v1/status` sind nicht betroffen.
- **`FreshSecondFactor`:** der frische, verbrauchte Code des zweiten Faktors, jetzt ein Teil, den die Kopplung (3a) und der Schalter gemeinsam benutzen (Fehlversuche zählen für `acct:` und `ip:`, siehe 3a).
- **Wege** (Rolle `admin`, `Api/DevicesAdminApi.cs`): `GET /admin/devices` (je Person **nur die Anzahl**, ohne Namen, Adressen, Token), `POST /admin/people/{id}/devices/revoke` (alle Geräte einer Person; Protokollzeile `device.revoked_by_admin` mit Anzahl und Name der Person), `GET /admin/shared-token` (`configured`, `enabled`, Zahl der Adressen der letzten 30 Tage, letzte Benutzung), `POST /admin/shared-token/off` und `/on` (frischer Code des zweiten Faktors des Administrators; Protokollzeilen `sharedtoken.off` mit der Zahl der Adressen und `sharedtoken.on`). **Einschalten geht nur, solange die Umgebung den Token noch trägt** (sonst 409 `sharedtoken.not_configured`, und der Code wird nicht verbraucht).
- **Seite:** Verwaltung › Reiter „Geräte“ (`devicesPage`): Karte „Gemeinsamer Token der App“ mit Zustand (an, aus, nicht gesetzt), **Zahl der Adressen der letzten 30 Tage vor dem Abschalten**, Hinweis „Eine Adresse ist nicht genau ein Gerät“, Dialog mit dem Satz, was danach geschieht, und dem Code; Karte „Geräte der Personen“ mit der Anzahl und „Alle widerrufen“ (mit Rückfrage). Im Browser gezeigt und bedient (hell, breit): Abschalten mit echtem Code, danach 401 mit dem richtigen Token und 200 für `/status`, Wiedereinschalten, Protokollzeilen.

**Abweichung vom Entwurf, mit Grund:** 10.1 sagt „der Administrator sieht je Person nur die **Anzahl** und kann **ein Gerät** widerrufen“. Ohne Namen lässt sich ein einzelnes Gerät nicht wählen, und der Orchestrator wollte „nur die Anzahl“; gebaut ist deshalb „**alle Geräte einer Person widerrufen**“ (ein verlorenes iPad: die Person koppelt die übrigen neu). Ein Widerruf einzelner Geräte durch den Administrator gibt es nicht; die Person selbst kann einzelne entfernen (3a).

**Tests:** `DevicesAdminTests` (9). **Gesamtlauf nach 3d: 429 Tests, 424 grün (nach den Behebungen der Prüfung und der Bedingung für das Abschalten: 435 Tests, 430 grün, rot dieselben fünf Backup-Tests); rot sind dieselben fünf Backup-Tests (`pg_dump` 17 gegen Server 18).** Der Testhost kann den gemeinsamen Token aus der Umgebung weglassen (`AdminHost.SharedToken`); `TestSecondFactor` liefert Codes des zweiten Faktors unabhängig vom Zeitschritt. Geprüft, dass sie beißen: ohne die Prüfung des Schalters in der Tür und ohne den frischen Code schlagen drei Tests fehl.

### Für die Sicherheitsprüfung (3d)

| Tür oder Regel | Was gilt | Wo der Code steht | Wo der Test steht |
|---|---|---|---|
| Rolle | alle neuen Wege unter `/admin`: ohne Sitzung 401, als `member` 403 | `DevicesAdminApi` (Gruppe `RequireRole("admin")`) | `DevicesAdminTests.*` (je ein Fall), `AdminApiTests.Only_an_administrator_gets_in_at_any_path` (liest die Endpunkte des Servers) |
| Anzahl, sonst nichts | die Antwort hat je Person genau `id`, `name`, `state`, `devices`; kein Gerätename, kein Token, keine Adresse | `DeviceStore.CountsAsync` | `…The_administrator_sees_how_many_devices_…` |
| Widerruf | alle Geräte der Person bekommen sofort 401, andere Personen nicht; unbekannte Person 404; Protokollzeile mit Anzahl und Name | `DeviceStore.RevokeAllAsync` | `…Revoking_all_devices_of_a_person_…` |
| Abschalten und Einschalten | Abschalten nur, wenn **die Person, für die der Token steht** (die festgeschriebene), ein Gerät mit eigenem Schlüssel in den letzten 30 Tagen benutzt hat; ein Gerät einer anderen Person zählt nicht (vor dem Festschreiben zählt jedes Gerät) (sonst 409, Code unverbraucht); beides nur mit frischem, verbrauchtem Code des zweiten Faktors des Administrators; falscher Code 403 `totp.wrong` ändert nichts; derselbe Code ein zweites Mal 403; Einschalten nur wenn die Umgebung den Token trägt (sonst 409, Code unverbraucht) | `FreshSecondFactor`, `DevicesAdminApi` | `…Switching_the_shared_token_off_needs_a_fresh_code_…`, `…Switching_it_on_again_…`, `…A_token_that_the_environment_does_not_carry_…` |
| Wirkung in der Tür | der richtige Token wird bei Abschalten auf allen Wegen mit 401 abgewiesen (`status` bleibt offen), Geräte laufen weiter, falsche Token zählen weiter für die Bremse | `V1Door.CheckAsync` | `…Switching_the_shared_token_off_needs_a_fresh_code_…`, `…A_right_token_that_is_switched_off_is_not_counted_…` |
| Nicht als Angriff gezählt | der abgeschaltete richtige Token sperrt die Adresse nicht und füllt das Protokoll nicht mit `api.token_refused`; eine Zeile `api.token_switched_off` je Adresse und Stunde, ohne Token | `SharedToken.Refused` | `…A_right_token_that_is_switched_off_is_not_counted_…` |
| Zählung der Adressen | nur Adresse und zwei Zeiten; nur der gemeinsame Token schreibt (nicht Geräte, nicht falsche Token); höchstens eine Zeile je Minute; über 30 Tage alte zählen nicht und werden gelöscht | `SharedToken.SeenAsync`, `StateAsync` | `…The_addresses_that_use_the_shared_token_are_counted_…` |
| Protokoll | `sharedtoken.off` (Zahl der Adressen), `sharedtoken.on`, `device.revoked_by_admin`; nie ein Token | `DevicesAdminApi` | `…Switching_it_on_again_…`, `…Revoking_all_devices_…` |

**Bekannte Lücken und Grenzen von 3d (ohne Beschönigung):**
- **„Adressen“ sind keine Geräte.** Der gemeinsame Token hat kein Gerät dahinter; gezählt wird, von wo er kommt (ein Gerät kann im Mobilnetz und im WLAN auftreten, mehrere Geräte hinter demselben Router teilen eine Adresse). Die Zahl ist also eine Näherung und steht auch so auf der Seite. Hinter einem Proxy, dem der Server nicht traut (`ProxyTrust`), wäre es die Adresse des Proxys: dann zählt die Seite „1 Adresse“, ganz gleich wie viele Geräte; die Einspiel-Liste verlangt deshalb, die Proxys einzutragen.
- **Abschalten sperrt ein Gerät aus, das noch nicht gekoppelt ist,** und die App kann sich **noch nicht koppeln** (die Swift-Änderung ist nicht gebaut). Darum (Entscheidung des Orchestrators): Die Seite sagt es ausdrücklich („Die iPad-App kann sich noch nicht koppeln. Wer den gemeinsamen Token jetzt abschaltet, sperrt das iPad aus.“), und der Schalter lässt sich **nur umlegen, wenn die Person, für die der Token steht, mindestens ein Gerät mit eigenem Schlüssel in den letzten 30 Tagen benutzt hat** (ein frisch gekoppeltes Gerät gilt als gesehen; ein entferntes nicht; ein Gerät einer anderen Person zählt nicht, denn es sagt nichts über das iPad dieser Person; Fund des Reviews vom 27.11.): sonst 409 `sharedtoken.no_device`, geprüft **vor** dem Code des zweiten Faktors, der Knopf ist dann nicht bedienbar. Test: `DevicesAdminTests.The_shared_token_cannot_be_switched_off_until_a_device_…`. **Mit der App-Änderung** (kann koppeln) ist der Satz auf der Seite zu streichen; die Bedingung bleibt sinnvoll.
- **Der Schalter wird bei jeder Anfrage mit dem gemeinsamen Token gelesen** (eine Abfrage mehr, keine Zwischenspeicherung): ein Abschalten wirkt sofort, kostet aber eine Abfrage je Anfrage der App.
- **Der Widerruf aller Geräte einer Person ist nicht rückgängig zu machen** (die Zeilen bleiben, `revoked_at` wird nie gelöscht); die Person koppelt neu.
- **Nicht geprüft:** Safari, schmales Fenster, dunkel und Bildschirmleser für die neue Seite; der Reiter „Geräte“ in einer Installation mit vielen Personen (keine Seitenteilung der Personenliste: sie ist kurz).
- **Review 27.11.2026** (unabhängiger Helfer über alle 19 Commits von 3a, 3c und 3d; keine Lücke zwischen Personen gefunden). Behoben: Der Schalter zählt nur noch Geräte der festgeschriebenen Person (siehe oben); eine Adresse zählt als „hat den Token benutzt“ erst, wenn die Tür sie hereingelassen hat (ein iPad, das für eine gesperrte Person klopft, zählt nicht); eine Freigabe, die zwischen Anlegen und Nachlesen widerrufen wird, gibt keine 500 mehr, sondern wird neu angelegt. Offen gelassen: Solange die alten Zeilen niemandem übergeben sind (Zustand „abgelehnt“ oder kein Administrator zum Festschreiben), fragt jede Anfrage eines Geräts 2 bis 4 Mal mehr die Datenbank (richtig, nur teurer); kein Test zeigt, dass das Gerät einer anderen Person (auch eines zweiten Administrators) die Zeilen ohne Eigentümer nicht übernimmt (der Fall entsteht nur im Zustand „abgelehnt“ mit einer noch nicht übergebenen Datenbank).

## Entscheidungen, die schon gefallen sind

- Frei verschachtelbare Ordner und Hefte, Fächer sind Ordner mit Eigenschaften (PHASE5.md).
- Öffentliches Repository ohne persönliche Angaben; Schulname und Adressen nur in `LOCAL.md`; Commits als `Juloc`.
- Kostenloses Apple-ID-Sideloading, kein Mac, die CI baut.
- Zugangsdaten tippt immer der Eigentümer selbst.
- Die Entscheidungen 1 bis 8 vom 24.11.2026 (PLAN-1.0.md).
- Orchestrator, 24.11.2026: `notes` bleibt auf net11 (wenn die Probe grün ist); `notes` zählt die KI pro Person selbst; Besitzer leer = „erster Administrator“;
  `/api/v1` ist eine eigene Tür; der Hub-Schlüssel wird in der Verwaltung eingetragen, nicht in der Umgebung; Web-App als Seiten der Basis, Razor fällt weg.
- Orchestrator, 24.11.2026: **`base/` wird mit dem Analyselevel der Basis (`latest`) übersetzt, unser Code bleibt bei `latest-recommended` mit Warnungen als Fehler** (Bedingung auf den Projektpfad in
  `Directory.Build.props`). Begründung: Die Kopie wird in der Basis mit eigenen Regeln und Tests geprüft und bleibt byteweise gleich dem `MANIFEST`, statt in jeder App noch einmal mit anderen Maßstäben.
  Die 49 Stellen bei unserem Level gehen als Liste an die Basis (ein strengerer Level dort ist eine spätere, eigene Entscheidung; CA5350 bei TOTP bliebe eine begründete Ausnahme).
- Das Schulische bleibt aus dem öffentlichen Repository (jetzt auch die Basis öffentlich): kein Name, keine Adresse, kein Passwort.
- Eigentümer, 25.11.2026 (über den Orchestrator): **Einspielen von Meilenstein 1 und 2: Ja** (mit dem Tag `m2-geprueft`). **Fall B1:** Die Hefte auf dem iPad gehören einer anderen Person der Familie; diese schließt die Einrichtung ab
  und wird die erste Person mit der Rolle Administrator, der Eigentümer lädt sich danach ein. „Person hinter dem alten Token ändern“ und die Übergabe von Heften werden **nicht** gebaut. **Stundenplan:** der derzeit beste Weg
  (Recherche beim Orchestrator); Erlaubnis klärt der Eigentümer; kein Aufruf gegen den echten Dienst, bevor er sie bestätigt hat und die betroffene Person sich selbst angemeldet hat, dann so wenige wie möglich.
- **Fragen vor dem Bauen:** Bei mehreren möglichen Entwürfen erst fragen (interaktiv, auf Deutsch), dann einmal bauen.

## Starten, testen, veröffentlichen

**Server testen** (.NET 11 SDK, PostgreSQL 18):

```bash
dotnet build JuNotes.slnx
export JUNOTES_TEST_DB='Host=127.0.0.1;Port=15434;Username=junotes_test;Password=isolated-test-password;Database=junotes_test_admin'
dotnet test tests/JuNotes.Backend.Tests
```

Ohne `JUNOTES_TEST_DB` werden die Datenbanktests übersprungen. Die Testdatenbank startet der Befehl in der README (Docker, Port 15434). Die Backup-Tests brauchen
`pg_dump` und `pg_restore` in Version 18. **Auf dieser Maschine liegt Version 17**; darum schlagen dort 6 Backup-Tests fehl (Stand 24.11.2026: 322 von 328
grün), alle mit „unpassende Serverversion“. Das ist die Umgebung, kein Fehler im Code. Das .NET-11-SDK liegt in `~/.dotnet` (nicht auf dem PATH).

**Was die Vertragstests festhalten** (`ApiContractTests`): `/api/v1/status` ist offen, alles andere antwortet ohne oder mit falschem Token mit 401 und leerem Körper;
`push` antwortet `{"accepted":N,"seq":M}` mit N = Anzahl der geschickten Zeilen (auch wenn nichts gespeichert wurde) und M = höchste Nummer; ein verformter Stapel ist 400 und
speichert nichts (auch nicht die guten Zeilen davor); `pull` antwortet `{"changes":[…],"cursor":…,"more":…}` in Nummernfolge, Begrenzung 1 bis 500; ein Strich wird nur
hinzugefügt oder gelöscht, alles andere gilt „letzter schreibt“; **die Nummern haben Lücken** (jede geschickte Zeile verbraucht eine, eine Änderung zwei); Dateien:
204/200/206/404/415/413/400; Schule, KI-Profile und Export haben feste Formen. Ändert sich eine dieser Antworten, ändert sich der Test im selben Commit. Stichprobe: Eine
absichtlich falsche Antwortzahl und ein ausgeschalteter Token-Test ließen genau die zuständigen Tests rot werden (danach zurückgenommen).

**Swift-Kern testen:**

```bash
cd clients/ios/JuNotesCore && swift test
```

**Server lokal starten:** `dotnet run --project src/JuNotes.Frontend` (Umgebungsvariablen: `.env.example`).

**App bauen und verteilen:** Die CI (Runner `xcode-27`) übersetzt, macht Bildschirmfotos im Demomodus (`-JuNotesDemo -JuNotesScreen <name>`) und
veröffentlicht `SchoolNotes.ipa` plus `source.json` als Release `latest` (bis zum ersten Lauf nach der Umbenennung heißt die Datei noch `JuNotes.ipa`).
Installiert wird die `.ipa` per Sideloading; herunterladen mit `gh release download latest --repo Juloc/school-notes -p SchoolNotes.ipa`.

**Server aktualisieren:** Ein Versions-Tag (`v0.3.0`) baut in der CI das Image `ghcr.io/juloc/school-notes:<version>` (bis 0.4.0 hieß es `ghcr.io/juloc/notes`; beim ersten Einspielen
unter dem neuen Namen vorher prüfen, ob das neue Paket öffentlich ist, sonst kann der Server es nicht ziehen, und in der Compose-Datei den Namen ändern). Die Version steht in `Directory.Build.props`;
der Tag muss ihr gleichen (die CI bricht sonst ab), und `/api/health` zeigt sie samt Commit. Bis `v0.2.0` stand dort immer `1.0.0`, weil die Version nicht ins Image
kam; am Health-Endpunkt lässt sich darum nicht ablesen, ob 0.2.0 läuft, nur am Image im Stack. Das Aktualisieren geschieht auf der Docker-VM nach dem Eintrag in
`docs/LOCAL.md` (Tag im Compose-File setzen, Container neu starten). Vor jeder Migration entsteht automatisch eine Sicherung.

**Nicht pushen**, bevor der Orchestrator es sagt: Der Entwurf des Umzugs ist lokal committet.

## Einstellungen aus der Umgebung und wann sie wegfallen

Heute kommen sie aus `.env` über `compose.yaml`. Die Basis verlangt eine Compose-Datei ohne Variablen und ohne `.env`; Geheimnisse liegen verschlüsselt in der
Datenbank. Es kommen keine neuen Geheimnisse in die Umgebung.

| Variable (Umgebungswert) | Wofür | Fällt weg in |
|---|---|---|
| `POSTGRES_PASSWORD` (`ConnectionStrings__JuNotes`) | Datenbank (die Basis nimmt sie als `BASE_DB`, wenn nur `ConnectionStrings__JuNotes` gesetzt ist) | nicht in 0 bis 2; erst beim Umzug der Installation (siehe „Betriebspunkt“ unten) |
| `SYNC_TOKEN` (`Sync__Token`) | gemeinsamer Token der iPad-App | 3, wenn die App Gerätetoken je Person schickt; **abschaltbar in der Verwaltung seit 3d** (Reiter Geräte, mit frischem zweitem Faktor), danach kann er aus der Umgebung verschwinden; einschalten geht nur, solange die Umgebung ihn trägt |
| `ADMIN_PASSWORD` (`Admin__Password`) | Verwaltung im Web | **weg in 1** (aus `compose.yaml`, `.env.example` und README entfernt; in einer laufenden Installation harmlos, wird ignoriert) |
| `WEB_PASSWORD` (`Web__Password`) | Lesen im Web | **weg in 1** (wie oben) |
| `UNTIS_SERVER`, `UNTIS_SCHOOL`, `UNTIS_USER`, `UNTIS_PASSWORD` (`School__Untis__*`) | WebUntis-Client | 0, **wenn der Eigentümer das Entfernen entscheidet** |
| `SCHOOL_TIMETABLE_ICS_URL`, `SCHOOL_NEWS_FEED_URL` (`School__TimetableIcsUrl`, `School__NewsFeedUrl`) | Kalender-Abo und Feed, heute einer für alle | 4, dann je Person in der Datenbank |
| `PAPERLESS_BASE_URL`, `PAPERLESS_TOKEN` (`Paperless__*`) | Export | entfällt (Plan 1.0: Paperless ist aus der App; der Weg `/api/v1/export/paperless` bleibt, ohne Einstellung aus) |
| `BACKUP_COPY_TO` (`Backup__CopyTo`) | zweiter Ort für Sicherungen | **A7: auf der Seite Sicherungen der Verwaltung**; die Umgebung gilt nur noch als Rückfall, bis dort etwas gespeichert ist |
| `BACKUP_PASSPHRASE` (`Backup__Passphrase`) | Schlüssel der verschlüsselten Sicherungen | **A7: auf der Seite** (verschlüsselt mit `SecretBox`, der Eigentümer hebt sie außerhalb auf); Umgebung nur Rückfall |
| Codex-Anmeldung (Volume `CODEX_HOME`, kein Umgebungswert) | eigene Brücke | 6, im Modus Hub ist sie aus |

**Benannte Ausnahme `BACKUP_PASSPHRASE`:** Sie darf nicht nur in der Datenbank liegen, die sie sichert; sonst wäre eine Sicherung bei verlorener Datenbank
nicht lesbar. Die Basis hat noch kein Sicherungs-Modul, deshalb bleibt sie vorerst eine Umgebungsvariable. Die richtige Lösung (ein Wiederherstellungsschlüssel,
den der Eigentümer einmal sieht und außerhalb aufbewahrt, während der Server nur das zum Verschlüsseln Nötige hält) kommt mit dem Sicherungs-Modul der Basis.
**Dafür wird hier nichts Eigenes gebaut.**

## Nachweis Meilenstein 1 (1c)

- **Tests:** 316 Tests, **310 grün**, die 6 Backup-Tests sind die oben genannten (pg_dump 17 gegen Server 18). Neu: `DoorsTests` (6), `OwnerTests` (8). Alle 15 Vertragstests aus Meilenstein 0 laufen
  **unverändert**, bis auf die eine Abweichung 2 (Fehlerkörper bei 401). Geändert wurden außerdem Tests, die zum alten Passwort-Anmeldeweg gehörten (entfallen: Anmeldeseiten, Sperre nach fünf Versuchen, Rückkehr-Adresse;
  die Anmeldung der Basis prüft die Basis) und `DatabaseUpgradeTests` (Tabellenname). Der Migrationstest läuft über die neuen Migrationen (Altstand nach Migration 5, `instance_settings` wieder unter dem alten Namen).
  Stichproben: Ein ausgeschalteter Eltern-Test und ein abgeschalteter Besitzer-Filter ließen genau die zuständigen Tests rot werden.
- **Browser (lokal, Wegwerfdaten auf der Testdatenbank, nichts echtes):** frischer Start mit Einrichtungscode aus dem Log, Konto mit zweitem Faktor (aus dem angezeigten Schlüssel berechnet), Wiederherstellungscodes, Abmelden und
  Anmelden, `/Notes` und `/Admin` hinter der neuen Anmeldung (ohne Sitzung zur Startseite), bei 1024 px und bei 390 px, hell und dunkel. Gesehen: Start, Hefte (leer), Verwaltung, KI-Verbindung. Die alten Seiten haben ihr
  altes Aussehen (blau, Blattstil) und werden mit Meilenstein 2 ersetzt; bei 390 px sind sie lesbar, aber nicht schön.
- **Altstand:** Eine Datenbank im Zustand vor der Basis (Schema des Servers von vor Meilenstein 1, Migrationen 0 bis 7 in der alten Tabelle, 8 Zeilen jeder Art, eine Datei; Testdaten) wurde von einem frisch gestarteten Server
  hochgezogen. Vorher und nach dem ersten Konto liefert der Pull mit dem alten Token alle 8 Zeilen mit denselben `seq` (1 bis 8) und demselben `cursor`; die Datei ist lesbar; ein Push danach zählt bei 9 weiter; nach dem
  Konto gehört alles dem Administrator (0 ohne Besitzer, 8 mit) und die Datei hat ihren Besitzer; `/Notes` mit der Sitzung zeigt das Heft. Der Rückweg (Umkehr-SQL unten) brachte das Schema auf den Altstand zurück.
- **Nicht gezeigt:** Anmeldung über den Hub, HTTPS, ein echter iPad-Abgleich (die App wurde nicht angefasst und nicht gestartet).

## Sicherheitsprüfung Meilenstein 1: Befunde und Behebung (25.11.2026)

Die unabhängige Prüfung von 1a und 1b fand keinen Weg, auf dem jemand ohne Zugang oder eine zweite angemeldete Person an Hefte, Dateien oder Verwaltung kommt, und zwei Befunde, mit denen nicht eingespielt wird. Alle sind behoben,
je Punkt ein Commit (Zeitfolge `eec8b5a`, `5ff1e62`, danach Sicherungen und Sync der Basis) und ein Test. Die Basis liegt jetzt auf **0.3.4** (0.3.3 bringt SEC-08 und die zwei Basis-Punkte).

| Nr. | Befund | Behebung | Test |
|---|---|---|---|
| 1 | Der Service Worker hob private Seiten auf | `sw.js` nach dem Muster der Basis: nur die statische Hülle, `notes-v2`; `Cache-Control: no-store` auf `/Notes`, `/Admin` und Scans; beim Abmelden werden die Zwischenspeicher geleert | `DoorsTests.The_service_worker_names_only_the_static_shell_…`, `…Private_pages_and_scans_are_never_kept_…` |
| 2 | Person hinter dem Token wurde bei jeder Anfrage neu bestimmt | Beim ersten Zuweisen einmal festgeschrieben (`app_instance_settings`, Schlüssel `token_owner`); ist die Person nicht aktiv, antwortet `/api/v1` mit 401, nie wird jemand anderes gewählt | `SecurityFindingsTests.The_person_behind_the_token_is_written_down_once_…` (herabgestuft: weiter dieselbe Person; gesperrt oder gelöscht: 401, zweite Person bekommt nichts) |
| 3 | `ForeignAsync` prüfte Art und id, `ForeignParentsAsync` nur die id | Beide prüfen die id allein: niemand legt eine Zeile unter einer id an, die jemand anderes benutzt | `SecurityFindingsTests.Nobody_puts_a_row_of_any_kind_under_an_id_…` |
| 4 | „Kein Besitzer“-Modus, wann immer kein Administrator gefunden wurde | Nur solange **kein** Konto existiert, das sich anmelden kann; sonst 401 | `SecurityFindingsTests.The_token_works_without_an_owner_only_while_no_account_exists` |
| 5 | Zuweisung und Migration unter der 5-Sekunden-Grenze | Eigene Verbindung ohne Zeitgrenze (`MaintenanceData`) für die Zuweisung und für die Migration unserer Folge; eine gescheiterte Zuweisung wird protokolliert, nicht neu versucht (bis zum nächsten Start) und lässt **keine** Anfrage mit 500 scheitern: `/api/v1` antwortet 503 mit einem Satz, es wird nichts auf besitzerlosen Zeilen geschrieben | `SecurityFindingsTests.A_claim_that_fails_is_a_503_…` |
| 6 | Umbenennen vor der Sicherung | `PendingAsync` ist nur lesend, die Umbenennung kommt nach der Sicherung | `DatabaseUpgradeTests.Looking_at_what_is_pending_changes_nothing_…` |
| 7 | Dateien: Besitz nach der Datei geschrieben | Erst der Körper wird geprüft (gleiche Antwort für alle), dann wird die id in `assets` beansprucht, dann die Datei an ihren Platz gelegt; zwei gleichzeitige PUTs können Besitz und Inhalt nicht vertauschen | `SecurityFindingsTests.A_file_for_an_id_of_somebody_else_gets_the_same_answers_…` |
| 8 | Falsche Token ohne Bremse, Protokoll, Mindestlänge | Start verweigert bei einem Token unter **32 Zeichen** (klare Meldung); mehr als 10 falsche Token je Adresse und Minute sperren die Adresse bis zum Ende der Minute (auch für das richtige Token) mit dem `RateLimit` der Basis und einer eigenen Sperrliste; eine Zeile `api.token_refused` im Sicherheitsprotokoll, nie das Token | `SyncAccessTests` (Länge), `SecurityFindingsTests.Too_many_wrong_tokens_lock_the_address_…` |
| – | `on conflict … do update` ohne Besitzbedingung | Beide Anweisungen tragen `owner_id is not distinct from excluded.owner_id` | durch die Zwei-Personen-Tests in `OwnerTests` mit abgedeckt (die Vorprüfung fängt zuerst; der Wächter in der Anweisung selbst ist **nicht einzeln getestet**, weil er nur bei einem Wettlauf greift) |
| – | `/status` war ein Präfix | exakter Pfad | `SecurityFindingsTests.Only_the_exact_status_path_is_open` |
| – | Anmelde-Middleware las das Cookie auch unter `/api` | `NoResult()` für alles unter `/api` | durch `DoorsTests.A_session_opens_nothing_under_api_v1` und die Tests der Basis-Pfade mit abgedeckt |
| – | Razor-Fangnetz | `AuthorizeFolder("/")` | **entfallen mit den Razor-Seiten** (die Wege prüft jetzt der Wächter der Basis; Tests: `DoorsTests`, `AdminApiTests`, `WebApiTests`) |
| – | Sicherungen ohne `secret.key` | Mit Passphrase geht der Schlüssel verschlüsselt (`….key.enc`) zu jeder Kopie, wird zusammen mit seiner Sicherung gelöscht und liegt nie im Klartext neben einem Dump; ohne Passphrase geht seit dem 29.11.2026 gar keine Kopie nach außen, und die Sicherungsseite sagt es rot | `BackupKeyTests` (4; mit einem Ersatz für `pg_dump`, laufen deshalb auch hier) |

**Nicht gefolgt / anders gelöst:** Bei Punkt 8 zählt die Bremse **falsche Versuche** mit dem `RateLimit` der Basis (es kann nur zählen, nicht nachsehen) und führt die Sperre selbst. Bei Punkt 5 wird die Migration **unserer** Folge über die Verbindung ohne Zeitgrenze
gefahren; die Skripte der Basis laufen über die normale Verbindung (kleine neue Tabellen).

**Offene Frage des Orchestrators an den Eigentümer** (nichts gebaut): Die Zuweisung gibt alle heutigen Hefte der Person, die die Einrichtung abschließt; der Besitzer ändert sich später nicht mehr.

## Sicherheitsprüfung 2: Behebungen von Meilenstein 1 und Meilenstein 2 (Befunde vom 25.11.2026, **behoben**)

Ergebnis der Prüfung: kein kritischer oder hoher Befund, kein Weg, auf dem ein Mitglied oder jemand ohne Zugang an Hefte, Seiten, Striche, Scans, Noten, Karten oder die Verwaltung kommt; die Behebungen aus der ersten Prüfung halten.
Alle Punkte sind nach dem Startzeichen des Orchestrators behoben, je Punkt ein Commit und, wo möglich, ein Test. Stand: 384 Tests, 379 grün (die 5 roten sind die Backup-Tests, die `pg_dump` 18 brauchen).

| Nr. | Befund | Behebung | Commit | Test |
|---|---|---|---|---|
| 1 | Falsche Token spülen das Sicherheitsprotokoll leer | höchstens eine Zeile je Adresse und Stunde (`TokenBrake`), Sperren und Zeilen werden stündlich vergessen | `ad4d6c1` | `SecurityFindingsTests.The_brake_writes_at_most_one_line_an_hour_…` |
| 2 | Die Sperre wies auch das richtige Token ab | **erst das Token prüfen, ein richtiges geht immer durch**; gezählt werden nur falsche; die Sperre ist nur noch eine Bremse für falsche | `ad4d6c1` | `…A_right_token_gets_through_from_an_address_that_sent_many_wrong_ones_…`, `…A_lock_hits_the_one_address_and_no_other` |
| 3 | Das Einsetzen des SVG war eine Verbotsliste | **Erlaubnisliste** auf dem Server (`SvgAllowList`: Elemente, Attribute, Muster je Wert, `href` nur an `image` auf `/api/web/v1/assets/<guid>`, vier CSS-Eigenschaften) und dieselbe Liste in der Seite (`pages/util.js`, neu aufgebaut aus neuen Knoten) | `bc2e3f0` | `SvgAllowListTests` (alles, was der Renderer schreibt, bleibt für alle 11 Papiere; jedes genannte Gefährliche fällt weg; die Listen der Seite sind die des Servers) |
| 4 | Zeilen während der ersten Zuweisung blieben ohne Besitzer | Ein Push der Person hinter dem App-Token übernimmt besitzerlose Zeilen seines Stapels (und der genannten Eltern), unter der Sperre des Push; kein anderer darf das | `ef96e63` | `SecurityFindingsTests.A_push_of_a_row_that_nobody_owns_yet_…` |
| 5 | Die Schlüsseldatei lag beim Sichern kurz im Klartext in `/tmp` | direkt aus der Schlüsseldatei verschlüsseln; die verschlüsselte Zwischendatei liegt im temporären Ordner und wird nach dem Senden gelöscht | `3692a0c` | `BackupKeyTests.The_key_is_encrypted_straight_from_its_file_…` (kein Klartext in `/tmp` und im Schlüsselordner während des Sendens) |
| 6 | Ein Inhalt, der kein Objekt ist, machte alle Listen kaputt | beim Prüfen abgelehnt (400), beim Lesen übersprungen | `6174ca4` | `WebApiTests.A_payload_that_is_not_an_object_is_refused_…` |
| 7 | Die Zuweisung hing an der Anfrage | läuft mit dem Token des Programmendes | `ef96e63` | `SecurityFindingsTests.The_claim_finishes_although_the_request_…` |
| 8 | Abmelden über den Hub ließ Inhalt im Vor-und-zurück-Speicher | Inhalt vor dem Weggehen leeren, Adresse auf die Seite ohne Suchbegriff, bei `pageshow` mit `persisted` neu laden | `e706d7f` | `WebPagesTests.Signing_out_empties_the_page_…` (als Text; im Browser nicht nachgestellt: unbestätigt wie der Befund) |
| 9 | Der Codex-Prozess erbte die ganze Umgebung | Umgebung leeren, nur `PATH`, `HOME`, `CODEX_HOME` | `dc4ba33` | `CodexSafetyTests.The_environment_of_codex_is_…`, `…The_running_program_really_does_not_see_…` |
| 10 | Codex-Anmeldeprozesse blieben stehen; die KI-Seite fragte alle 5 s | nach 20 s ohne Code, bei zwei gleichzeitigen Anmeldungen und nach einer Zeitüberschreitung wird beendet; die Seite fragt alle 15 s und nur, solange sie vorne ist | `dc4ba33` | `CodexSafetyTests.A_login_that_shows_no_code_in_time_is_ended`, `…Two_logins_at_once_…`, `…A_command_that_runs_past_its_time_…` |
| 11 | Der ungefilterte `LibraryReader` stand im DI | nur `Libraries.Of(person)` im DI, der Konstruktor von `LibraryReader` ist intern | `70eeedb` | `WebApiTests.There_is_no_reader_of_everybodys_notes_to_ask_for` |
| 11 | Der Test für die Admin-Rolle benutzte eine handgeschriebene Wegliste | nimmt die Endpunkte des Servers selbst (und prüft zusätzlich, dass jeder Weg der Web-Schnittstelle ohne Sitzung 401 gibt) | `70eeedb` | `AdminApiTests.Only_an_administrator_gets_in_at_any_path` |
| 11 | Seitenweises Lesen: unbekannter Cursor von vorn, gelöschte Zeile wiederholt Zeilen | ein unbekannter oder veralteter Cursor ist ein Fehler (`cursor.stale`), die Seite fragt einmal von vorn und entdoppelt | `70eeedb` | `WebApiTests.Lists_come_page_by_page_…` |
| 11 | STATE.md und ARCHITECTURE.md nannten gelöschte Tests und Überholtes | berichtigt | `4d07e35` | – |
| 11 | Bilder zeigten den Menüpunkt „Stundenplan“ | neu aufgenommen (`docs/screenshots/web-*.png`: 12 breit, 4 Telefon) | siehe Verlauf | – |

**Offen aus dieser Prüfung (nicht behoben, benannt):**
- Ob die Sandbox von Codex das Lesen der Schlüsseldatei, der Sicherungen und der Dateien verhindert, ist **unbelegt** (Befund 9); die Umgebung ist jetzt leer, der Prozess läuft aber weiter als derselbe Benutzer. **Vor dem Zugang der Mitglieder zur KI zu klären**, am besten mit einem eigenen Benutzer oder einer Prüfung der Sandbox.
- Der Wächter `owner_id is not distinct from excluded.owner_id` im `ON CONFLICT` ist weiter nicht einzeln getestet.
- Die Bilder sind nur hell (der Headless-Browser ignoriert hier die Einstellung für dunkel).

## Für das Einspielen (Meilenstein 1 und 2 auf die laufende Installation)

Stand 25.11.2026, nach beiden Sicherheitsprüfungen. **Nichts davon ist an der laufenden Installation ausgeführt.** Einspielen ist Sache des Orchestrators, mit dem Ja des Eigentümers. Adresse, Ordner und Host der Installation stehen in `docs/LOCAL.md`
(nicht im Repository); hier stehen `<ordner>` (der Ordner mit `docker-compose.yml` und `.env`) und `<adresse>` (die öffentliche Adresse). Die Dienste der Compose-Datei heißen `junotes` und `postgres`, Datenbank und Benutzer `junotes`.

**Ohne Änderung der Compose-Datei und der Volumes:** Der Schlüssel der Basis liegt im Volume unter `/data/base` (das Image setzt `BASE_DATA`), die Datenbankverbindung bleibt `ConnectionStrings__JuNotes`, die Werte `Admin__Password`/`Web__Password`/`UNTIS_*` werden nicht mehr gelesen (harmlos).

### Schritt 0: zwei Antworten des Eigentümers (**beantwortet am 25.11.2026: Fall B1 und Ja**, siehe PLAN-1.0.md 9 und 10)
1. **Wem gehören die Hefte auf dem iPad?** (Fall A: der Person, die die Einrichtung abschließt: weiter. Fall B1: einer anderen Person: **diese** schließt die Einrichtung ab und wird erste Administratorin, der Eigentümer lädt sich danach ein. Fall B2: der Eigentümer schließt ab und gibt später ab: braucht die zurückgestellte Übergabe, **dann nicht einspielen**.) Die Zuweisung der alten Hefte gibt **alle** an die Person, die die Einrichtung abschließt, und ändert sich später nicht.
2. **Sein Ja** zum Einspielen (Sicherung davor, Wartezeit der App, Rückweg bekannt).

### Schritt 1: vorher prüfen
| Prüfung | Befehl oder Ort | Soll |
|---|---|---|
| Stand der Installation | `cd <ordner> && docker compose ps` und `curl -fsS <adresse>/api/v1/status` | beide Dienste laufen, Antwort mit `"api":1` und der alten Version |
| **Länge des App-Tokens** | `awk -F= '/^SYNC_TOKEN=/{print length($2)}' <ordner>/.env` (gibt nur die Länge aus) | **mindestens 32**, sonst startet der Server nicht. Ist es kürzer: neues Token (`openssl rand -base64 32`), in `.env` und **gleichzeitig** in der App eintragen |
| Besitzer des Volumes | `docker compose exec junotes ls -ld /data` | gehört `app` (sonst kann der Schlüssel nicht angelegt werden und der Start bricht ab) |
| Anzahl der Zeilen merken | `docker compose exec -T postgres psql -U junotes -d junotes -Atc "select count(*) from entities; select max(number) from schema_migrations"` | Zahlen aufschreiben (Vergleich nachher); Migration steht auf **7** |
| **Vertrauenswürdige Proxys** | Der Reverse-Proxy schickt `X-Forwarded-For` und `X-Forwarded-Proto` (die Voreinstellung von Caddy). Nach dem Start in der App unter Einstellungen › Installation die Adresse des Proxys eintragen | Im Sicherheitsprotokoll und im Verlauf der Anmeldungen steht die **Adresse des Geräts**, nicht die des Proxys (sonst zählen alle Geräte unter der Adresse des Proxys, und die Protokollzeilen und die Bremse je Adresse sagen nichts; ein richtiges Token wird davon nie abgewiesen) |
| Der Stand, der gebaut wird | `git ls-remote <repository> refs/heads/main` stimmt mit dem getesteten Commit überein; der Build-Kontext der Compose-Datei zeigt auf **dieses** Repository (nach der Umbenennung zu `notes` prüfen, ob die Adresse noch stimmt) | derselbe Commit; Tests auf ihm: 379 von 384 grün, die 5 roten brauchen `pg_dump` 18 (in der CI und im Image vorhanden) |
| Platz | `df -h` auf dem Host und `docker system df` | genug für Image, Sicherung, Volume-Kopie |

### Schritt 2: Sicherung (vor dem ersten Start des neuen Images)
Zusätzlich zur automatischen Sicherung, die der Server vor der ersten Migration selbst macht (schlägt sie fehl, startet er nicht):
1. Datenbank von Hand: `cd <ordner> && docker compose exec -T postgres pg_dump -U junotes -Fc junotes > ~/vor-der-basis-$(date +%F).dump` (die Datei ist **nicht** verschlüsselt; auf dem Host im Ordner des Benutzers lassen, nicht kopieren).
2. Dateien (Scans): `docker volume ls | grep junotes` zeigt den Namen des Volumes mit `/data`; dann `docker run --rm -v <volumename>:/data -v "$PWD":/out alpine tar czf /out/vor-der-basis-daten.tgz -C /data .`
3. `.env` und `docker-compose.yml` kopieren (`cp .env .env.vor-der-basis`, `cp docker-compose.yml docker-compose.yml.vor-der-basis`).
4. **Das alte Image behalten:** `docker image ls` zeigt das Image der Installation; `docker tag <image-id> junotes-vor-der-basis` (ohne das ist der Rückweg ein neuer Bau des alten Commits).

### Schritt 3: einspielen
```
cd <ordner>
docker compose build --pull
docker compose up -d
docker compose logs -f junotes
```
**Erfolg im Protokoll:** `Notes … (base 0.3.4)`, `Database ready, N migration(s) applied`, dann `FIRST SETUP: there is no account yet … setup code: XXXX-XXXX-XXXX` (der Code steht **nur** dort). Fehlermeldungen: `Sync__Token has N characters` (zu kurz, siehe Schritt 1), `The data folder … cannot be written` (Besitzer des Volumes), `Backup … failed` (die Sicherung vor der Migration schlug fehl; es wurde **nichts** geändert; Ursache beheben).

### Schritt 4: Erfolg erkennen (Der Eigentümer hat noch nichts getan)
| Was | Befehl | Soll |
|---|---|---|
| Gesundheit | `curl -fsS <adresse>/api/health` | `ok`, neue Version, Version der Basis |
| Tür der App offen | `curl -fsS <adresse>/api/v1/status` | `"api":1` |
| Alter Token geht | `read -rs T; curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer $T" "<adresse>/api/v1/sync/pull?limit=1"` (das Token erscheint weder im Verlauf noch auf dem Bildschirm) | **200** |
| Nichts verloren | dieselbe Abfrage wie in Schritt 1 | **dieselbe** Zeilenzahl; `schema_migrations` zeigt **8**; `select count(*) filter (where owner_id is null) from entities` = Zeilenzahl (noch niemandem zugewiesen) |
| Neue Tabellen | `\dt` in `psql` | `users`, `sessions`, `base_migrations`, `assets`, `app_instance_settings` sind da |
| iPad | Die App öffnen | Statuszeile „synchronisiert“ (**nur am Gerät prüfbar**; hier nie ausprobiert) |

### Schritt 5: der Eigentümer, einmal (oder die Person aus Fall B1)
1. `<adresse>` im Browser öffnen. Den **Einrichtungscode** aus dem Protokoll eingeben (`docker compose logs junotes | grep "setup code"`), Name und Passwort wählen (mindestens 12 Zeichen), den zweiten Faktor einrichten (Authenticator-App), die **Wiederherstellungscodes sichern** (nicht auf diesem Gerät allein). Das erste Konto ist der Administrator.
2. **Prüfen:** `select count(*) filter (where owner_id is null) from entities` ist jetzt **0** (alles gehört dem Konto), und der Verlauf unter Einstellungen zeigt die Anmeldung. In der Verwaltung › Sicherungen steht, ob der Schlüssel in einer Sicherung liegt (ohne `Backup__Passphrase` und zweiten Ort **nicht**: die Datei `/data/base/secret.key` getrennt aufheben).
3. Einstellungen › Installation: **vertrauenswürdige Proxys** setzen (Schritt 1).
4. Verwaltung › KI-Verbindung: der Status von Codex bleibt (die Anmeldung liegt im Volume); sonst neu anmelden.
5. Weitere Personen einladen (Einstellungen › Personen).
6. Später, mit dem Umzug der Compose-Datei: die Zeilen `ADMIN_PASSWORD`, `WEB_PASSWORD`, `UNTIS_*` aus `.env` und Compose entfernen.

### Was passiert, solange das nicht geschehen ist
Die iPad-App gleicht **weiter ab**, mit demselben Token und denselben Antworten (Vertragstests; Altstand-Probe). Die Zeilen, die dabei neu entstehen, gehören niemandem und gehen beim ersten Konto mit an den Administrator. **Nicht erreichbar:** die Web-App und die Verwaltung (sie brauchen ein Konto; die Startseite zeigt die Einrichtung), also auch die Codex-Anmeldung im Browser. **Wer die Adresse und den Einrichtungscode aus dem Protokoll hat, kann das erste Konto anlegen: die Einrichtung nicht liegen lassen**, möglichst im selben Zug einspielen und einrichten.
**Der App-Token steht danach für eine festgeschriebene Person** (`token_owner` in `app_instance_settings`): Wird sie gesperrt oder gelöscht, antwortet `/api/v1` mit 401 und es wird nie jemand anderes gewählt. Scheitert die Zuweisung der alten Hefte (steht im Protokoll, die Übersicht der Verwaltung zeigt es), antwortet `/api/v1` mit **503**, bis die Ursache behoben und der Server **neu gestartet** ist.

### Was nach dem Einspielen gilt, bis die App sich koppeln kann (Sicherheitsprüfung 3a/3c, mittel)
- **Der gemeinsame App-Token handelt als die festgeschriebene Person** (die erste Person mit der Rolle Administrator). Solange die App-Änderung (ARCHITECTURE 11) fehlt, **darf er keiner zweiten Person gegeben werden**: Wer ihn hat, liest und schreibt die Hefte der festgeschriebenen Person und darf die KI, den Stundenplan-Feed und Paperless benutzen.
- **Die KI, der Stundenplan-Feed und Paperless (je einmal für die ganze Installation vorhanden) sind für Geräte gewöhnlicher Mitglieder gesperrt** (403): nur der gemeinsame Token, die festgeschriebene Person und Administratoren dürfen sie benutzen. Das gilt, bis KI, Stundenplan und Archiv je Person gelöst sind und die Frage der Codex-Sandbox (Lesen von Schlüssel und Sicherungen) geklärt ist.
- Gekoppelte Geräte behalten ihren Schlüssel auch nach einem neuen Passwort oder zweiten Faktor (Entscheidung, siehe 3a); wer das beenden will, drückt in den Einstellungen „Alle Geräte entfernen“.

### Rückweg
**Weg 1 (der sichere, mit den Dateien von Schritt 2):**
1. `cd <ordner> && docker compose down` (**nicht** `-v`: das Volume bleibt).
2. In `docker-compose.yml` das Image des Dienstes `junotes` vorübergehend auf `junotes-vor-der-basis` stellen (die Zeile `build:` für den Dienst auskommentieren, `image: junotes-vor-der-basis` einfügen), oder den alten Commit bauen.
3. Datenbank zurück: `docker compose up -d postgres`, dann
   `docker compose exec -T postgres psql -U junotes -d postgres -c "drop database junotes with (force)" -c "create database junotes owner junotes"` und
   `docker compose exec -T postgres pg_restore -U junotes -d junotes --no-owner < ~/vor-der-basis-<datum>.dump`.
4. Dateien nur, wenn sie beschädigt sind: `docker run --rm -v <volumename>:/data -v "$PWD":/in alpine sh -c 'cd /data && tar xzf /in/vor-der-basis-daten.tgz'`.
5. `docker compose up -d`. **Erfolg:** `/api/v1/status` antwortet, der alte Token geht (Schritt 4), `/Admin` fragt wieder nach dem alten Passwort aus `.env`, das iPad gleicht ab.
Dabei gehen Konten, Sitzungen und der zweite Faktor verloren **und** alles, was seit der Sicherung geschrieben wurde (das iPad schickt es beim nächsten Abgleich erneut, soweit es bei ihm noch im Postausgang steht).

**Weg 2 (nur das Schema zurück, die Zeilen bleiben, auch die neuen; an einer Kopie mit Testdaten geprüft, nicht an echten Daten):** das alte Image starten (Schritt 2 des Weges 1) und
**zuerst, nur wenn die Migrationen 0009 bis 0011 (Meilenstein 3) schon eingespielt sind** (das Einspielen von Meilenstein 1 und 2 bringt sie nicht mit; sie stehen erst auf `main` hinter dem Tag; die Anweisungen sind gelesen und gegen die Namen der Migrationen geprüft, **nicht** an einer Kopie mit Daten ausgeführt):
```sql
begin;
drop table shared_token_seen;            -- 0011
drop table shares;                       -- 0010
drop table pairing_codes, device_tokens; -- 0009 (und 0012, die Spalte challenge, geht mit)
delete from schema_migrations where number in (9, 10, 11, 12);
delete from app_instance_settings where key = 'shared_token_off';
commit;
```
Dabei sind alle gekoppelten Geräte und Freigaben weg (die Schlüssel der Geräte gelten nicht mehr; das iPad mit dem gemeinsamen Token ist davon nicht betroffen). Dann die Umkehr von Meilenstein 1 und 2:
```sql
begin;
drop table recovery_codes, sessions, account_audit, user_settings, invites, hub_flows, hub_logout_tokens, users cascade;
drop table instance_settings;
drop table base_migrations;
alter table app_instance_settings rename to instance_settings;
alter index app_instance_settings_pkey rename to instance_settings_pkey;
delete from schema_migrations where number = 8;
drop table assets;
drop index entities_owner_seq, entities_unowned;
alter table entities drop column owner_id;
commit;
```
Dabei gehen die Konten, Sitzungen und der zweite Faktor der Basis verloren (nicht die Hefte). Danach wie in Weg 1, Punkte 5 ff.

### Was bewusst nicht Teil des Einspielens ist
Kein neues Compose (der Umzug auf die Compose-Datei der Basis ohne Variablen plant der Orchestrator getrennt), keine Änderung der Volumes, kein Abschalten des gemeinsamen Tokens (das gibt es erst mit Meilenstein 3), keine Schule (Meilenstein 4), keine KI-Zugang für Mitglieder (zuerst die Sandbox von Codex klären, siehe „Sicherheitsprüfung 2“).

## Für die Sicherheitsprüfung (1a und 1b)

**Jede neue Tür:**

| Tür | Wer kommt hinein | Wo der Code steht | Wo der Test steht |
|---|---|---|---|
| `/api/v1/*` (Prefix, ohne Rücksicht auf Groß- und Kleinschreibung) | nur mit `Authorization: Bearer <Sync__Token>`; kein Cookie, kein `X-Base`, kein Origin; nur `/status` offen | `Api/V1Door.cs` (`CheckAsync`), Deklaration in `Program.cs` (`Doors`) | `ApiContractTests.Every_other_route_answers_401_…` (14 Wege × 3 Köpfe), `DoorsTests.A_session_opens_nothing_under_api_v1`, `…The_instance_token_opens_nothing_outside_api_v1`, `…The_token_door_needs_no_header…`, `…The_door_is_the_same_door_in_any_spelling_of_its_path` |
| `/api/**` der Basis (Anmeldung, Einrichtung, Personen, Einstellungen, Konto) | Sitzung der Basis, `X-Base: 1` und Origin bei Änderungen | `base/` (unverändert, Tests der Basis) | `DoorsTests.The_base_answers_health_about_…` |
| `/api/web/v1/**` (Bibliothek, Hefte, Seiten, Dateien, Noten, Karten, Suche) | Sitzung der Basis (Wächter der Basis), nur eigene Zeilen und Dateien; der App-Token öffnet nichts davon | `Api/WebApi.cs`, `LibraryReader.Of(person)`, `AssetService.OpenAsync(id, person)` | `WebApiTests.*`, `OwnerTests.The_notebooks_of_the_web_…`, `DoorsTests.The_instance_token_opens_nothing_outside_api_v1` |
| `/api/web/v1/admin/**` | Sitzung der Basis und Rolle `admin` (`RequireRole`, geprüft im Wächter der Basis) | `Api/AdminApi.cs` | `AdminApiTests.Only_an_administrator_gets_in_at_any_path` (ohne Sitzung 401, als `member` 403) |
| `/Notes`, `/Notes/{id}`, `/Admin`, `/Admin/Codex|Profiles|Backups` | nur noch Weiterleitungen auf die neuen Adressen, ohne Inhalt | `Program.cs` | `DoorsTests.What_the_web_api_gives_is_never_kept_…` |
| `/health/live`, `/health/ready`, `/api/health`, `/api/about`, Dateien in `wwwroot/` | offen | `Program.cs`, `base/` | `/api/health` und `/api/about`: `DoorsTests.The_base_answers_health_about_…`; **`/health/live` und `/health/ready` haben seit dem Wegfall der Razor-Tests keinen benannten Test mehr** (kommt mit dem nächsten Bauen) |

**Jede neue Regel:**

| Regel | Test |
|---|---|
| Eine vorhandene Zeile einer anderen Person wird nicht überschrieben (Zeile bleibt byteweise gleich), der Rest des Stapels wird angenommen, `accepted` nennt nur die angenommenen | `OwnerTests.A_batch_with_one_forbidden_and_two_allowed_rows_…` |
| Eine Zeile darf nicht unter ein fremdes `parent_id`-Ziel (beliebige Art) | `OwnerTests.A_row_may_not_be_hung_under_a_parent_…` |
| Fremde Zeilen löschen oder einen fremden Strich wiederbeleben geht nicht | `OwnerTests.Another_person_can_neither_delete_…` |
| Pull liefert nur Eigenes; die `seq` in der Push-Antwort ist die höchste der eigenen Zeilen | `OwnerTests.A_pull_gives_only_the_persons_own_rows_…` |
| Dateien: fremde nicht ersetzen, nicht lesen, nicht finden (gleiche Antwort wie „nicht vorhanden“) | `OwnerTests.A_file_of_somebody_else_…` |
| Zeilen und Dateien ohne Besitzer gehen genau einmal an den ersten Administrator, an niemanden sonst; der Token steht danach für ihn, auch wenn weitere Administratoren kommen | `OwnerTests.Rows_and_files_that_nobody_owned_…` |
| Ein Verstoß über die Tür der App ist still ausgelassen, die Antwort verrät nichts, das Sicherheitsprotokoll nennt Person, Gerät, Art, **keine Inhalte**, höchstens eine Zeile je Minute | `OwnerTests.A_broken_rule_through_the_door_of_the_app_…` |
| Überall gilt die Richtlinie der Basis unverändert (die Lockerung der alten Seiten ist mit ihnen verschwunden) | `DoorsTests.What_the_web_api_gives_is_never_kept_…` |
| Ein verformter Stapel bleibt 400 und speichert nichts | `ApiContractTests.Push_refuses_a_malformed_batch_…` |

**Bekannte Lücken und Grenzen (ohne Beschönigung):**
- Der App-Token ist weiter **ein gemeinsamer Schlüssel** für das Konto des ersten Administrators. Wer ihn hat, liest und schreibt dessen Hefte. Das war vorher nicht anders; Token je Gerät und Person sind seit 3a gebaut (Kopplung), der gemeinsame Token gilt aber weiter, bis die App sich koppeln kann und der Administrator ihn abschaltet (3d).
- `owner_id` hat keinen Fremdschlüssel; Zeilen einer gelöschten Person bleiben liegen.
- Ein `parent_id`, das **noch nicht existiert**, wird angenommen. Legt später eine andere Person eine Zeile mit dieser id an, bleiben beide Zeilen in ihrer Hand, die Filter nach Besitzer verhindern das Mitlesen.
  Geprüft sind die Regeln nur gegen **vorhandene** fremde Zeilen.
- Die Drossel des Sicherheitsprotokolls steht im Speicher (ein Neustart setzt sie zurück); das Schreiben ist „abschicken und weitermachen“ (ein Fehler wird nur ins Log geschrieben).
- Die Zuweisung geschieht beim ersten Zugriff nach dem ersten Konto (Abweichung 6), die Ermittlung des ersten Administrators liest die Tabelle `users` der Basis mit eigenem SQL (Kopplung an deren Schema).
- Die Einrichtungsseite ist offen, bis das erste Konto existiert (Entwurf der Basis); der Code steht im Log.
- Das gezeichnete Bild einer Seite kommt als SVG vom Server und wird im Browser als Knoten eingesetzt (kein `innerHTML`); `<foreignObject>` mit dem Text eines Textfelds bleibt erhalten (der Text ist dort HTML-kodiert, `PageRenderer`).
- Nicht geprüft: Anmeldung über den **Hub** (kein Hub in dieser Umgebung), echte Proxys und HTTPS (das `__Host-`-Cookie gilt nur unter HTTPS), Lasttest.

## Betriebspunkt: die laufende Installation

Die Basis löst das Datenbank-Passwort so (laut Orchestrator, gelesen in ihrem Beispiel `samples/StartApp/docker-compose.yml`): Ein einmaliger Dienst `init`
legt im einen Volume die Ordner an und erzeugt beim allerersten Start ein zufälliges Passwort als Datei (Rechte 400); PostgreSQL liest sie über
`POSTGRES_PASSWORD_FILE`, die App liest dieselbe Datei. In der Compose-Datei steht kein Geheimnis.

**Für die laufende Installation heißt das:** Das heutige Passwort und die heutige Aufteilung der Volumes bleiben, bis der Orchestrator den Umzug der Installation
plant, mit Sicherung davor und dem Ja des Eigentümers. **In den Meilensteinen 0 bis 2 werden Compose-Datei und Volumes der laufenden Installation nicht
angefasst.** Das ist ein offener Betriebspunkt, kein Auftrag an diese Sitzung.

## Offene Punkte

- **Nie auf einem iPad gestartet.** Weder Pencil-Gefühl noch Oberfläche sind am Gerät geprüft; die App ist nur übersetzt.
- **Sideloading:** Die Anmeldung in SideStore 0.6.x scheitert (503, ADI −45063); die Alpha 0.7.0 ist geladen, das Ergebnis offen.
- **Stundenplan:** Es gibt keine Quelle. Kein Kalender-Link hinterlegt; der WebUntis-Client ist ungeprüft gegen die echte Schule und widerspricht den
  Schulregeln (PLAN-1.0.md).
- **Sicherungsziel** (`BACKUP_COPY_TO`) ist nicht gesetzt: Sicherungen liegen nur im Volume des Servers.
- **Alte Geschichte bei GitHub:** Der alte Commit ist über seine Prüfsumme weiter lesbar, und `refs/pull/1…6/head` zeigen auf alte Stände. Das entfernt nur
  der GitHub-Support. Ein Spiegel der alten Geschichte liegt im Arbeitsordner der Sitzung (Zwischenspeicher) und ist zu löschen, sobald der Eigentümer
  bestätigt.
- **Fehler** in `Profiles.OnPostResetAsync` (doppelter Aufruf), laut Basis-Plan bekannt, nicht behoben.
- **Cookie** der Verwaltung ohne dauerhaften Schlüsselring: Sitzungen enden beim Neustart. Erledigt sich mit der Basis.

## Hier nicht prüfbar

- **Sechs Backup-Tests** (`BackupServiceTests`, `BackupMirrorIntegrationTests`; der frühere `AdminTests.A_manual_backup_…` ist mit den Razor-Seiten entfallen, `AdminApiTests.A_backup_is_made_by_hand_…` läuft mit einem Ersatz für `pg_dump`): Auf dieser Maschine liegt `pg_dump` in Version 17, der Testserver ist 18
  („unpassende Serverversion“). Das ist die Umgebung. Sie bleiben, wie sie sind; in der CI (mit Version 18) laufen sie.

## Nicht geprüft (ehrlich)

| Was | Stand |
|---|---|
| iPad-App auf dem Gerät | nie gestartet |
| Texterkennung, Dokumentenkamera, Pencil, Hintergrundabfrage | nur übersetzt, nicht erprobt |
| Google Drive, Paperless, WebUntis | gegen Attrappen oder gar nicht, nicht gegen die echten Dienste |
| Bildererzeugung durch Codex | Cover laufen über SVG-Fallback; echte Bilder nicht erprobt |
| Basis-Code unter .NET 11 | nicht übersetzt |
| Hub-KI (`/api/ai/v1`) | nur die Beschreibung gelesen, nie aufgerufen |
| Abgleich mit mehreren Personen | auf dem Server gebaut und mit Zwei-Personen-Tests geprüft (Gerätetoken, 3a); die App kann sich noch nicht koppeln, also nie mit einem Gerät probiert |
