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
service that may refuse with an error and runs inside the delete's transaction (so a replay under `/confirm` runs it too), and device tokens are revoked in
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
- **Tests:** `PersonDeleteTests` (database): refused with notes or files, also deleted rows only; refused under the `/confirm` replay; a person without notes is deleted
  and the device is revoked and refused at `/api/v1`; another person's device keeps working; the start check.

## Pages

18 own pages, each new or changed, built from the kit. No kit part exists for the page sheet, the writing canvas,
the notebook cover, the handwriting picture on cards and the iPad hand-back.

Library home, folder, notebook, page (own and shared), search, grades, cards, settings places (AI switch, export, devices), iPad sign-in window, share,
history and reset, writing in the browser, admin overview, admin AI, AI profiles, admin devices, backups.

## MCP tools

Read-only first, as thin tool services: `list_notebooks`, `read_notebook`, `read_page_text`, `search_notes`, `list_cards`, `list_folders`. Everything else
`[NoTool]` with its reason (grades, devices, shares, reset, delete, export, backups, AI settings, the AI switch itself, school import, AI learning tasks).
Each tool gets a two-person test (own, shared for reading, another person's is 404). When a person's AI is off, every tool answers `ai_off`.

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
