# Decisions

Small decisions, one sentence each with its reason (agent rules C-11). The owner's own decisions stand in [PLAN-1.0.md](PLAN-1.0.md); a line here that he
overrules is changed here.

## 4 Dec 2026 (lead, for the move to the base and 1.0)

1. **Phases G and H go on `dev` before the move**, because their server, sync and iPad parts survive it and moving first would mean merging into code that
   no longer exists.
2. **School Notes moves onto base `dev`, not onto a release**, because there is no base 1.5 and the base releases once, as 2.0.0, after the apps are on it
   (base chief, 4 Dec).
3. **.NET 10 like the base**, because base 1.x targets it, every other app of the family runs on it, and staying on 11 would mean a second SDK and warnings
   in base code.
4. **No mockup round before the pages**: they are built from the kit in the family's style and the owner changes them when he sees them, because that is
   the owner's way of working from 4 Dec (via the JulOS chief); a design point that is truly open still goes to him.
5. **Google Drive backups use the base's outside accounts (Google)**, because base `dev` has them now and an own OAuth flow would be one more stopgap.
6. **The hub key is connected again** with the base's connect page after the move, because the old key is sealed under another owner and cannot be moved
   safely.
7. **The iPad sign-in window opens the new address** (`/app-login?…` instead of `/#/app-login?…`) in one iPad change; pairing with the code from the web
   stays for old builds, because the server never sees a `#` fragment.
8. **Notebook covers in the web use the nearest colour of a fixed palette**, because the base's HTML writer refuses `style=`; the iPad keeps its exact colours.
9. **The AI switch (D3) stays "on unless switched off"** and writes the base's `ai.enabled` for each person once, because that is how the owner decided D3 and
   the base's default would switch AI off for everybody.
10. **MCP: School Notes offers read tools first** (notebooks, page text, search, cards; own and shared, never another person's), reachable from the `ai`
    app through connect with the scope `tools`, because every app offers its tools there and reading carries no risk of loss; write tools follow later.
11. **Pages and endpoints move in the order of [BASE-MOVE.md](BASE-MOVE.md)**, security first: the person-delete veto and a test of every mapped endpoint
    come before any page, because 1.x leaves an unknown path unguarded.

## 4 Dec 2026, about 21:20 (the owner's answers in the big question round, passed on by the JulOS chief)

12. **No own Codex bridge.** AI goes only through the base's `HubAi`: by default over JulOS; without JulOS, the standalone `ai` app is connected to the app
    directly. The own Codex code goes (no AI-01 deviation); this replaces decision 7's "ohne Hub bleibt die eigene Brücke". The base makes `HubAi` accept the
    `ai` app directly.
13. **The AI may do everything through MCP tools**: read and write folders, notebooks, pages, cards and grades, check the timetable and the school intranet.
    Every AI change goes into a history with undo, a delete goes to a restorable archive, and the person gets a notice (the family rule; the base builds it
    as the shared "AI changes" part, until then a marked stopgap, C-14). A permission `notes.ai` by role (so a child's role can be limited) and the person's
    AI switch both gate the tools. This replaces decision 10's "read tools first".
14. **H3: the server tells open apps about new changes over the base's live connection**, the app then syncs as usual; no live cursors.
15. **The school intranet is part of 1.0**: School Notes reads it for the person, and the AI may use it. The person types the school login only herself,
    never a chat (C-07); it is stored as a sealed secret per person like the other outside accounts.
16. **Timetable: both ways in 1.0**, the iCal link and the text of the QR code; the owner says the school allows it.
17. **Rehearsal before 1.0: seed data only**, then a backup of the live database right before installing.
18. **Store image and install block (2026-12-11):** the store installs it from `ghcr.io/juloc/school-notes` with the install block in `store/install.json`; a GitHub workflow builds and pushes that image on every version tag, dev tags (`-dev.N`) included. Reason: the docker app's store runs the image by digest, and the owner decided on 2026-12-11 that GitHub builds public images.

## 5 Dec 2026 (lead, during the move)

19. **A person is refused deletion only when they own notes or files; their devices alone do not block it** and are revoked in the same step, because a
    device without notes protects nothing and a refused delete would keep a gone person's token alive.
20. **Tests stay on xunit 2 until the owner decides** (moving to xunit.v3 like the base is a package change); `global.json` has no test runner line.

## 11 Dec 2026 (lead, during the move)

21. **Microsoft.Bcl.Cryptography is pinned to the patched 10.0.16** (transitive pinning in `Directory.Packages.props`), because 10.0.2, which the token
    library brings, has a high advisory (GHSA-jhxf-6qff-p2jg) and breaks the build; the base pins it the same way, and no new package comes in.
22. **The image is called `school-notes`** (`ghcr.io/juloc/school-notes`), like the repository and the store service (C-18).
23. **Dev tags publish too:** a tag `vX.Y.Z-dev.N` must equal `<Version>` (`1.0.0-dev.1`) and builds and pushes like a release tag, so the store can be tried before 1.0.
24. **The store gives no shared sync token:** a fresh instance starts without `Sync__Token`; the iPad pairs with its own key.
25. **Covers get twelve templates as an additive style** (`style = "template"`, `template`, `title` in the cover JSON; the server draws the same SVG as the iPad in `CoverArt`), because the owner approved the mockup and the `/api/v1` contract only grows: an old app reads the unknown style as a gradient.

## 11 Dec 2026 (pairing pages, slice 6)

26. **The iPad's sign-in window is the server page `/app-login?state=&challenge=`**, not a fragment of the old web app: the base's own sign-in with return comes first, then one button; the path and query are the contract with `Pairing.signInURL`.
27. **The button is the confirmation of a pairing (base decisions 465/466)**: the services `MakeAppPairingCode` and `MakePairingCode` declare a step-up and their forms name the purpose, so the five-minute session rule and the fresh code of the second factor of 3a are gone; the PKCE challenge still binds the code to the app.
28. **The hand-back to `junotes://paired` is a stopgap (C-14)**: the kit refuses every address scheme but http, https and mailto, so the page builds the one fixed address itself (`AppHandBack`, shape-checked code and state) and answers with a `Refresh` header plus a link; the base chief is asked for a part.
29. **`/devices` lists only the person's own devices (name, last seen)**; removing one or all goes through a question page whose button is the confirmation, and another person's device is a 404 like an unknown one.
30. **The old rule "only a session of the last five minutes may connect an app" (`SignedInJustNowAsync`) was dropped on purpose and the method removed**: the press of the button is the confirmation (base decisions 465/466); the accepted risk is that an unattended, signed-in browser can pair a device, which the person sees under Devices and can remove.
31. **The library pages read through `LibraryAccess` and the old readers, as Execute services, not through the request's connection**, because the readers (own and shared, handwriting search) are tested and filter by owner; rewriting them as base SQL now would repeat that security work. Each page declares its `[Budget]` with that reason (PERF-02).
32. **A notebook's face is drawn on the server (`/files/notebooks/{id}/face`, an SVG) and shown as the tile picture**, because the kit's tile takes an image address and a cover of colours has no file; one function is `CoverArt.Svg`, the twelve templates.
33. **A notebook locked on the iPad (Face ID) shows on the web as a tile with a lock and its title, no cover picture; opening it or one of its pages or files gives a plain "locked on the iPad" page (200, no content) for the owner, title search leaves it out, and for anybody it is shared with it does not exist (404)**, because the lock means the notebook is not opened without the owner at the device (chief's decision, 12 Dec).
34. **Somebody who may write in a notebook shared with her may trash and delete its pages (a page that names no file), and delete strokes and objects; a file under a page or an object stays as the owner has it**: a page change keeps the `content` and `paper` subtrees of the stored page as they are (compared as values, not as a bag of ids), a non-deleting change of an object that names a file is refused, and nothing she writes names a file, because her files are not readable for the owner (13 Dec review, Y3).
35. **No library page grows with the number of notebooks: lists of notebooks are 24 a page with a cursor (`?after=<id of the last one shown>`, LIST-01, order title then id)**: `/` shows the first 24 loose and shared notebooks and a link "Show all (N)" to `/loose` and `/shared`; those and `/subjects/{id}` page like `/notebooks/{id}` with the kit `Pager`. The start page stays under its 100 kB budget with 3000 notebooks. The cut is made in memory after the old readers (`NotebookPaging`), as before (decision 31): it limits the page, not yet the rows read; a SQL cursor waits for the rewrite of the readers.

## 13 Dec 2026 (school outbound safety)

36. **One guarded outbound connection for the school feeds, WebUntis and the AI hub: `Infrastructure/OutboundGuard.cs`.** No redirect, no proxy from the environment, the resolved address checked at connect time; the school clients refuse loopback, private, link-local, CGNAT, multicast and IPv6 equivalents, the hub (which may sit in the own network) only link-local, unspecified and multicast. It was `HubHttp`'s own code; it moved here so both use it. **It belongs in the base (C-14): the base chief should take it** (the base's guarded part is internal to `Base.Web` and cannot be reached from the Backend project), then this file goes.
37. **The lock of decision 33 holds for the export and for the owner's own files by id**: the open-format export leaves a locked notebook out (a single export of it is a 404), and `/files/assets/{id}` refuses a file that only locked notebooks use (a file no notebook uses, or one that an unlocked notebook uses too, is served as before), because a locked notebook gives no content on the web, also not to its owner (chief's decision, 13 Dec).


38. **The cover looks the same on the iPad and on the web, with one deviation: an SF Symbol is not drawn on the web**, because the twelve templates were approved "same on iPad and web" (DECISIONS 25, 32) and the server now draws the pattern, the emoji, the title rule (a plain cover shows its name only with a mode other than none; an empty name leaves out the label box; at most 40 characters as she sees them) and the folder colour as the one fallback like the iPad; but SF Symbols are Apple's own font and cannot be put into an SVG for a browser, so a cover with only a symbol shows none on the web (`CoverInfo.Symbol` is read and kept). A cover with an emoji shows it on both.
39. **The install link of the store is moved into the base's folder at the start (`Logic/InstallLinkPlace.cs`)**: the Docker app of JulOS writes `install.json` into the root of the data volume (`/data`), the base reads it from `BASE_DATA`, and School Notes keeps the base's files in `/data/base` (every other app of the family has `BASE_DATA=/data`). Moving `BASE_DATA` would leave an installation's key file behind, so the app moves the link once before the base starts; without it the first start showed the set-up page instead of the sign-in with JulOS.
40. **School Notes may be shown in a JulOS desktop window (`Embeddable = true`)**: the base then allows only the connected, switched-on hub as frame ancestor and nobody else (SEC-01, SEC-02); without a hub the app keeps `frame-ancestors 'none'`. Files the app serves keep their own `frame-ancestors 'none'` (`FileAnswer`). Todo, Remote, Caddy and Files do the same (coordinator, 14 Dec).

## 22 Dec 2026 (school tasks)

41. **A task is a new kind `task` in `entities`** (migration 0018), not a table of its own, so it has an owner, a history and later the iPad; its subject is a folder id in the payload (`parent_id` stays empty, so a deleted folder leaves the task without a subject). `EntityKinds.All` does not contain it: `/api/v1` refuses a push of it and the pull leaves it out, because the iPad app of today does not know it. When the app learns it, the existing task rows need a new seq, or a device whose cursor passed them never gets them.
42. **"Next lesson" is the first day after today with a lesson of the subject that takes place** (within 60 days) in the person's own timetable (decision 46); else in a week.
43. **The undo of `update_task` puts back the state before the last change of the row** (from the history), because an undo takes only the id; a change the person made in between is taken back instead.

## 22 Dec 2026 (timetable per person from Untis)

44. **A person's timetable is read with the calls of the Untis Mobile app (`jsonrpc_intern.do`), own code, no library.** The request and answer shapes were read, not copied, from BetterUntis (SapuSeven/BetterUntis, GPL-3.0, its `api` module: the parameters of `getTimetable2017`, `getExams2017`, `getHomeWork2017`, `getMessagesOfDay2017`, `getUserData2017`, `Auth`, the error numbers, the QR text) and from the captured requests and answers in Lasslos/EigenPlan (GPL-3.0, `docs/api/captures`). The interface is not described by the maker; what only the real service can confirm stands in ARCHITECTURE.md 8. The old password client and `School__Untis__*` are gone.
45. **The number of fetches follows the owner's word of 22 Dec 2026 and replaces "at most once a day":** the evening before a school day (about 19:30) timetable, exams, homework and messages; a school morning (about 6:30) timetable and messages; without a school day in the coming week the timetable once a week. Three school days are 18 requests a week.
46. **The timetable is the person's own, also against administrators;** the installation's iCal feed stays and is the pinned person's (rows without an owner). `/api/v1/school/calendar` is therefore open to every person's device and answers with their own events only (before: 403 for a member's device); status and news stay as they were. The new fields `code`, `roomName`, `change` of an event are only written for Untis events.
47. **The key is sealed with the base's `RowSecret`, bound to the person's row; the Backend project references `Base.Accounts`** for it and for `Totp`/`Base32` (no own cryptography). The client is not from the `IHttpClientFactory`, because that one logs every address, and the address names the school.
48. **Deleting a person deletes their Untis rows in the same statement as the delete** (the stopgap trigger of 0017, extended in the migration `0019_untis`); the base's `IPersonDeleting` hook runs only after the delete and could not be fail-closed.

## 22 Dec 2026 (ink)

49. **A stroke keeps its ink and the nib of every point (additive fields, ARCHITECTURE 14.1), and the server draws with what PencilKit was measured to draw, not with the size as a width.** Measured on the iPad simulator of iPadOS 27 with single straight strokes (size `w`): pen and monoline a round nib of `2w - 4`; fountain pen an ellipse with its long axis along the azimuth, `2 min(w, h) - 4` long and a quarter as broad; marker an ellipse about `1.28 h` by `0.48 w`, see-through (0.75); pencil about `1.8 w - 0.5`; watercolour about `1.6 w` (times `secondaryScale`), not see-through unless the points are faint; crayon about `1.36 w`. Force, altitude and speed changed nothing. The server does not imitate the grain of pencil, crayon and watercolour. A future iPadOS may draw differently; the numbers stand in `InkPainter` and are measured again the same way.


50. **The Codex in the image is one checked version, and a question gives it nothing but its own folder (30 Dec).** The release archive is checked against a fixed SHA-256, as in the AI app. Every tool of the program that reads a file or runs a command is switched off; a question has a folder of its own with its schema, its answer and copies of its pictures, removed after it. The process still runs as the app's user in the app's container: the separate container of the AI app, or decision 12 (AI only through the base), is what would take that away too.
