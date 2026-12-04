# Moving School Notes from base 0.3.4 to base 1.4.0

The plan for the move. State of 4 Dec 2026: written, **not started**; the owner's decisions are open (the end of this page). The move replaces phase G3 of
[PLAN-1.0.md](PLAN-1.0.md). Model: the calendar app's move plan.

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
- **Person delete (high risk):** `PersonDeleteGuard` matches `DELETE /api/people/{id}`, which no longer exists (1.x: a post to `/people/{id}/delete` with a
  step-up, run again under `/confirm`). Without a replacement, notes lose their owner and device tokens of a deleted person keep working. The base has no
  veto hook yet.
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

## Pages

18 own pages, each new or changed, each a mockup for the owner first (made in the base kit). No kit part exists for the page sheet, the writing canvas,
the notebook cover, the handwriting picture on cards and the iPad hand-back. The base's own pages need no mockup.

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
2. Mockups (alongside 3 to 9).
3. `migrate-1.0` branch: the script, the framework choice, the compile breaks.
4. Roles with permissions, texts, `app.css` renamed, the old web app deleted (including `sw.js`).
5. Security first: the person-delete veto and the test of every mapped endpoint.
6. Endpoints become services: library and search, shares, devices and pairing, admin, writing in the browser.
7. The file answer stopgap.
8. Step-up.
9. AI on `HubAi`.
10. Pages one by one, each after its mockup's yes.
11. iPad sign-in window.
12. Google Drive.
13. MCP tools.
14. README, LESSONS, DECISIONS, STATE, ARCHITECTURE.
15. Rehearsal on a copy, then the release (only with the owner's yes).

## Open decisions for the owner

1. AI path: keep Codex as a written AI-01 deviation and move the hub half to `HubAi` / hub only / keep ours.
2. AI switch: ours writes the base's `ai.enabled` (on for everyone who has not switched off) / base default off / keep ours.
3. Hub key: connect again / move the key in code.
4. Google Drive: wait for base 1.5 outside accounts / a 1.4 stopgap.
5. iPad sign-in window: one iPad change plus pairing by code / a base change / pairing by code only.
6. Who may use MCP tools: a permission by role plus the AI switch / the AI switch only / an admin setting per person.
7. Framework: net10 like the base / stay on net11.
8. First tools: read-only without grades / with grades / reads plus adding a card.
9. Reach from the AI app: connect for hub sign-ins / access tokens only.
10. Mockups: one per page / three drafts per page.
11. Cover colours: SVG from the file answer / a fixed palette.
12. Rehearsal data: a copy of the live database, deleted after / seed data only.
