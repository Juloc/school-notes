# Moving School Notes from base 0.3.4 to base 1.x

The plan for the move. State of 4 Dec 2026: written, **not started**. The move replaces phase G3 of [PLAN-1.0.md](PLAN-1.0.md). Model: the calendar
app's move plan. **The target is base `dev`** (1.4.0 plus outside accounts and the connect that keeps its key): there is no base 1.5, the base releases
once as 2.0.0. Pages are built from the kit without a mockup round ([DECISIONS.md](DECISIONS.md) 4).

## In one line

Not a sync but a rebuild of the web side: `sync-base.sh` refuses 0.x to 1.x; the move runs `scripts/migrate-1.0.sh` of the base on a `migrate-1.0*` branch.
In 1.x the JavaScript kit, `ApiGuard`, `RequireRole`, `PublicPaths` and `/api/auth/*` are gone; every page is a C# server page and every web JSON endpoint a
service (SVC-01). `/api/v1` keeps its paths and answers.

## What breaks

- **Framework:** base 1.4 targets net10 (SDK 10, xunit.v3, Mvc.Testing 10.0.15); we target net11. `migrate-1.0.sh` writes SDK 10 into `global.json`.
- **One assembly:** the base finds services, pages and `[Tool]` only in JuNotes.Frontend. The Backend keeps the SQL; readers take the service's `c.Sql` /
  `c.Tx`, or the page budgets (PERF-02) count them as foreign connections.
- **Compile breaks:** `RequestIdentity.ClientIp` in `V1Door.cs` (three calls; `ctx.ClientIp()` means the same), `PublicPaths` (`Program.cs`, the Google Drive
  return address), `RequireRole("admin")` (four admin APIs).
- **About 64 web endpoints** become services. Security trap: in 1.x a path outside every door is not guarded, so a test lists every mapped endpoint and
  fails on anything outside pages, services, the `/api/v1` door and a named allow list.
- **Person delete (high risk):** the old `PersonDeleteGuard` matched `DELETE /api/people/{id}`, which no longer exists (1.x: a post to `/people/{id}/delete` with a
  step-up, run again under `/confirm`). Replaced in slice 2 by a stopgap veto (below); the base has no `BeforeDeletePerson` hook yet.
- **Step-up:** `FreshSecondFactor` is replaced by the base's AUTH-15 step-up.
- **Look:** `tokens.css` + `kit.css`; renamed classes; our `.sheet`, `.chips`, `.pre`, `.cluster`, `.tile`, `.code` clash with the kit and are renamed.
  The HTML writer refuses `style=` and foreign link schemes: cover colours and the `junotes://paired` hand-back need a way.
- **Sign-in:** base pages. Invitations sent before the move stop working.
- **AI-01 (MUST):** AI only through `HubAi`. Our Codex bridge breaks it unless written down as a deviation.
- **iPad sign-in window:** `Pairing.swift` opens `/#/app-login?…`; the fragment does not survive the server sign-in, and the hand-back scheme is refused.
  Pairing by code keeps working.

## What the base now gives us

| Ours (stopgap) | Base 1.4 |
|---|---|
| `HubRunner`, `HubHttp` | `HubAi.AskAsync` (lacks a model, effort and timeout per call) |
| `AiHubSettings`, `AiHubApi` | `HubKeyStore`, `/settings/connections`, connect |
| hub error mapping | `AiCodes.FromHub` |
| `FreshSecondFactor` | step-up (AUTH-15) |
| own cards for security, sessions, people, installation | the base pages |
| H3 question (live connection) | `MapLiveStream` / `LiveHub` |

**New stopgaps** (C-14, tell the base chief): a file answer for sessions (assets, page SVG, ZIP export, covers), the `junotes://` hand-back, the
person-delete veto, `HubAi` with model, effort and timeout.

The base chief's answer (4 Dec): all four come into base `dev` later; build them now as marked stopgaps and send each one when it works (its shape is
the base's starting point). Their shape: the file answer checks the owner, sends `nosniff`, a strict CSP and a download name; the delete veto is an app
service that may refuse with an error and runs inside the delete's transaction (so a replay under `/confirm` runs it too; since base 2.0.1-dev.67 there is no `/confirm` replay, the trigger still covers every path), and device tokens are revoked in
that same transaction; the app-scheme hand-back goes only to schemes and hosts the app declares (`junotes`), matched exactly, never an open redirect;
`HubAi` takes model, effort and timeout as optional arguments, the timeout capped by a base maximum. The base stays on .NET 10, also for 2.0.0.

### The person-delete veto as built (slice 2), for the base chief

Marked in the code as "STOPGAP for base BeforeDeletePerson (C-14)". What the base's delete offers as a place to hook: nothing. `DeletePerson` and `PeopleService` are
sealed, `PersonDeletePage` takes `DeletePerson` by its type, `DeletePerson` is an `Op.Execute` service (so `WriteHooks.Before` of `RequestScope.NextWrite`, which only
a write service run by the tool door uses, does not apply), `UserStore.DeleteAsync` is one plain `delete from users where id = $1` without a transaction around it,
and the post that meets a missing step-up is run again inside `POST /confirm` with the request's path and route values replaced (`PageRunner.RunPostAsync`), where
no middleware that looks at the path of the first post sees it. So the check sits where every one of those paths ends: the delete of the row.

- **Where:** migration `0017_person_delete_veto.sql`: a `before delete` row trigger `junotes_before_delete_person` on `users` (the base's table, made by the base's
  own migrations, which run first). The start (`PersonDeleteVeto.EnsureInstalledAsync`) stops when the trigger is missing, so a server never runs without it.
- **How it decides:** the person owns notes when any row of `entities` (deleted ones too) or any row of `assets` has `owner_id = old.id`. Then the trigger raises
  SQLSTATE `JN001` (`person.has_notes`), the delete statement fails, nothing changes, and no `person.deleted` entry is written. Shares and devices do not block: a person
  who owns notes owns them in `entities`.
- **What it revokes:** for any other person, in the same statement (so the same transaction as the delete, also on a `/confirm` replay): `device_tokens` of the person get
  `revoked_at = now()`, and their `pairing_codes` are deleted. The door of the iPad app (`/api/v1`) already joined `users`, so a deleted person's token was refused
  anyway; the revoke makes it explicit and does not depend on that join.
- **What the person sees:** the refusal is an exception inside the page's post. The middleware `PersonDeleteVetoRefusal` (after `UseBase()`, so inside the base's
  error boundary) turns it into `409` with `{"error":"person.has_notes"}`, not the base's 500 page. No page text yet (no UI in slice 2).
- **What the base should offer instead:** `BeforeDeletePerson(Guid person, SqlTx tx, ...) -> Error?` run inside the delete's transaction, which also covers the
  replay. Then this trigger, its function, `PersonDeleteVeto` and the middleware go (a new migration drops the trigger).
- **Since base 2.0.1-dev.67:** the base no longer keeps a post and leads to `/confirm` (decision 762): a post without the purpose of the button (`_confirms=people.delete`) is answered with "Really?" on the same page (200) and deletes nobody; the form of the page carries the purpose. The trigger is unchanged and still the veto on every path. The base now has `IPersonDeleting` hooks (decision 588) that may veto; moving the veto there is a later step (not done: the trigger also covers a delete from outside the page).
- **Tests:** `PersonDeleteTests` (database): refused with notes or files, also deleted rows only; a post without the press deletes nobody and the press meets the same refusal; a person without notes is deleted
  and the device is revoked and refused at `/api/v1`; another person's device keeps working; the start check.

### The file answer as built (slice 4), for the base chief

Marked in the code as "STOPGAP for base file answer (C-14)": `src/JuNotes.Frontend/Service/Files/FileAnswer.cs` is the whole part (one file); `FileEndpoints.cs` and `PagePicture.cs` are the app's use of it.
What the base offers for a non-HTML answer behind a session: nothing. `[ServiceEndpoint]` answers JSON only (`ServiceEndpoints.Handler` writes `application/json`), a path that is no page, service or door is not guarded in 1.x, and
the base's own file maps (`/a/{id}/{**path}`, the icons) are public files. So the part maps a plain `GET` itself and does what the service endpoint does for a GET, in the same order, with the base's own pieces.

- **Guard, in this order, before any reader runs:** `RequestScope` from the request's services, `Enter()` and `SetClient()`; the session cookie by `Cookies.SessionName(AppId, https)` through `ResolveCallerAsync` (the renewed cookie is
  sent on, AUTH-12 stays inside the base); no session is `401` (JSON, never a redirect); `scope.Allows(permission)` (the app's table; today `notes.read`) is `403`; then `scope.Sql.ReleaseAsync()` (a ZIP takes minutes, PERF-02); then the reader.
  The `Origin` / `X-Base` checks of a changing request do not apply to a GET; the cookie is `SameSite=Strict`, so a foreign page cannot make the browser send it, and `Cross-Origin-Resource-Policy: same-origin` (the base's) keeps the answer off other sites.
- **The owner check is the reader's**, not the part's: the reader is given the `Caller` and answers `Error.NotFound` for a file that is another person's, not shared to them, or not there; the part never looks at an id.
  Same answer for all three, so a person cannot tell them apart (DATA-03). The app's readers are the existing `Libraries.Of(person)`, `ShareStore` and `AssetService.OpenAsync(id, owner)`.
- **What leaves, for every answer (a refusal too):** `X-Content-Type-Options: nosniff`; `Content-Security-Policy: default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'` (SVG:
  `default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; sandbox`; the inline style is the one the SVG allow list lets a text box have);
  `Cache-Control: private, no-store`; the `Content-Type` only from an allow list of five (`image/jpeg`, `image/png`, `application/pdf`, `image/svg+xml`, `application/zip`; anything else is a `404`, nothing is sniffed);
  `Content-Disposition: inline; filename="..."` (the ZIP `attachment`) with a name the part makes itself from `[A-Za-z0-9._-]`, at most 80 characters, the extension of the type, no leading dot (a caller's name never reaches the header as it is).
  `Range` is answered only when the reader says so (a PDF viewer).
- **The page picture** (not part of the stopgap, but what an SVG answer needs): the renderer's output goes through the SVG allow list as before, then each picture on the page is put INTO the SVG as a `data:` address (a JPEG or PNG of the
  page owner's, at most 40 pictures and 12 MB together; anything else is a grey box), so the SVG loads no address at all. `PagePicture.LoadsNothing` is the check the tests hold it to.
- **What the base should offer instead:** a `[FileEndpoint("GET", "/files/...")]` on a service whose output is a `FileAnswer` (stream, type from the allow list, name, `Attachment`, `Ranges`, an optional `Policy`), guarded like `[ServiceEndpoint]`
  (session, permission, the caller in `Call<T>`, the owner check in the service as a `Result`), writing those headers itself, mapped under `/api` or its own prefix, and listed in `ServiceEndpoints.Declared` so the endpoint test needs no allow list.
  Then `FileAnswer.cs`, the five allow-list entries of `EndpointListTests` and `MapFileAnswers` go; the readers stay as services.
- **Asked of the base chief:** whether `no-store` is the final word (a scan of a page is fetched again on every view; an `ETag` bound to the session would allow a revalidation), and whether `frame-ancestors 'none'` should become `'self'` for the page picture
  (an `<object>` or `<iframe>` of the app's own page would need it; an `<img>` does not).

## Pages

18 own pages, each new or changed, built from the kit. No kit part exists for the page sheet, the writing canvas,
the notebook cover, the handwriting picture on cards and the iPad hand-back.

Library home, folder, notebook, page (own and shared), search, grades, cards, settings places (AI switch, export, devices), iPad sign-in window, share,
history and reset, writing in the browser, admin overview, admin AI, AI profiles, admin devices, backups.

## MCP tools

**Built (branch `build/mcp-read`): the six read tools** of the tool door (`POST /api/mcp/v1`), in `src/JuNotes.Frontend/Service/Tools/`, descriptions in `Texts/tools.en.txt`:
`list_folders`, `list_notebooks` (folder, subject, tag, favourite, shared; 24 a page, cursor), `read_notebook`, `read_page_text`, `search_notes`, `export_notebook_text`
(at most 20 pages and 20000 characters an answer, cursor to go on; the door cuts an answer at 32000 characters). They are thin services beside the page services of the library
(which stay `[NoTool]`: a page must not answer `ai_off`), and all go through `LibraryAccess` (`VisibleAsync`, `NotebookAsync`, `PageAsync`): the person's own notebooks and the ones shared
with them now; anything else is `not_found`. Rules for all of them:

- **`ai_off`** when the person's `AiSwitch` is off (checked first, before any row is read; the other person is not touched).
- **Children's data:** a notebook marked `sensitive`, or lying in a folder (or below one) marked `sensitive`, shows id, title and `childrenData: true` and never text, outline, tags,
  pages or hits (the mark is read from the synced row of the owner, also for a shared notebook: the owner's mark counts). The search leaves those pages out in its statement
  (before the limit); a tag or favourite filter never matches them. A notebook locked on the iPad is treated the same way (`locked: true`).
- Read services with their own connection underneath, declared `Op.Read` (an `Execute` tool would be refused as a write by the door).

**Tasks (build/school-tasks):** `list_tasks`, `read_task` (reads); `create_task`, `update_task`, `tick_task`, `tick_step` (routine, each with an undo tool: `undo_create_task`, `undo_update_task`, `undo_tick_task`, `undo_tick_step`); `delete_task` (dangerous, kept in the base's archive, restorable by the person). All answer `ai_off`; a task under a folder of children's data gives id, title and `childrenData` only and matches no filter by its content.

Still `[NoTool]` with its reason: grades, devices, shares, reset, delete, backups, AI settings, the AI switch itself, school import, AI learning tasks. Not built yet: `list_cards`,
the other read tools of the plan, and every write tool. Each tool has a two-person test (`McpReadToolsTests`: own, shared, a third person's is `not_found`, `ai_off`, children's data, cursor, export cap).

## Order

G and H are merged into `dev` first (their server, sync and iPad parts survive the move; their web parts are rebuilt anyway). Then, one builder at a time,
fast unit tests by day and the database tests at night:

1. The owner's decisions; questions to the base chief.
2. (No mockup round: DECISIONS.md 4.)
3. `migrate-1.0` branch: the script, the framework choice, the compile breaks.
4. Roles with permissions, texts, `app.css` renamed, the old web app deleted (including `sw.js`).
5. Security first: the person-delete veto and the test of every mapped endpoint.
6. Endpoints become services: library and search, shares, devices and pairing, admin, writing in the browser.
7. The file answer stopgap.
8. Step-up.
9. AI on `HubAi`.
10. Pages one by one, from the kit.
11. iPad sign-in window.
12. Google Drive on the base's outside accounts.
13. MCP tools.
14. README, LESSONS, DECISIONS, STATE, ARCHITECTURE.
15. Rehearsal on a copy, then the release (only with the owner's yes).

## Decisions

Decided by the lead on 4 Dec: [DECISIONS.md](DECISIONS.md) 1 to 11 (framework, Google Drive, hub key, iPad sign-in window, covers, AI switch, first
tools, no mockup round). Open for the owner: the AI path (Codex against AI-01), who may use MCP tools and whether grades are among them, H3, the school
intranet, the timetable's second way, and the data for the rehearsal.
