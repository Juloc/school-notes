# Plan: the core of School Notes on base 2.0 (2026-12-11)

The owner's order of 2026-12-11: the core first (the iPad pairs and syncs from a store install, the library can be read in the browser and in a desk window, an image and a store entry on every version tag), the rest of the move (BASE-MOVE.md, Order 7 to 13) afterwards in slices. The old stack `notes` (0.4.0) is not used: no data move; the new version is installed fresh and the old volumes stay untouched. Opus plans and checks, Sonnet builds (agent rules C-20).

Starting point: branch `chief/base-68` = `migrate-1.0` + base 2.0.0-dev.68 (builds green). Each slice is a branch from it, built by one Sonnet agent, checked by the chief (diff, tests, pictures at 375 and 1440 px, light and dark), then merged into `chief/base-68`; the whole goes into `dev` once slices 1 to 4 are merged and checked.

## Slice 1: image and store (`build/store`)

- Files: `.github/workflows/container.yml` becomes a release workflow (tags `vX.Y.Z` and `vX.Y.Z-dev.N`, tag equals `<Version>`, tests against PostgreSQL 18, push `ghcr.io/juloc/school-notes:<version>`); `server.yml` builds, tests and builds the image without push on `dev`, `main` and PRs; `Directory.Build.props` version `1.0.0-dev.1`; `store/install.json` like the other apps (`BASE_DB`, own `postgres:18.7`, `data_user` = the image's user, no secret, no sync token); `docs/DECISIONS.md`.
- Done when: the workflows parse, `docker build` works, `install.json` matches docker-app's INSTALL-CONTRACT.md.

## Slice 2: pairing the iPad (`build/pairing`)

- Files: a page `/app-login?state=&challenge=` (one button; the press is the confirmation, base decisions 465/466; redirect only to `junotes://paired?code=&state=`), a page `/devices` (own devices, remove one or all, a one-time code to type in), `Pairing.swift` opens `/app-login?…` instead of `/#/app-login?…`, texts, STATE.md security section, DECISIONS.md.
- Tests: two people (lists and removal), code redeemed once with the right verifier only, signed out issues no code, the redirect target is fixed, endpoint list.
- Done when: those tests are green and the pages look right at 375/1440, light/dark.

## Slice 3: reading the library (`build/library`)

- Files: pages `/` (as `docs/mockup/bibliothek-*.jpg`), `/subjects/{id}`, `/notebooks/{id}`, `/pages/{id}`, `/search`; one `CoverTile` helper that draws a cover (slice 4 swaps its inside); menu places; texts; `app.css` (covers 3:4).
- Tests: two people (no foreign rows, foreign ids 404, shared notebook shown and gone after revoke), endpoint list, page budgets.
- Done when: tests green, the pages match the mockup at 375/1440, light/dark, with made-up notebooks.

## Slice 4: modern covers (`build/covers`)

The approved mockup: `docs/mockup/umschlaege.html` (twelve templates: mesh, waves, terrazzo, bauhaus, stripes, sunset, arcs, leaves, gingham, stars, confetti, kraft; plus own photo, own design, AI design; title as label, big, small or none; every template tinted by the cover's first colour).

- The model, additive only (the `/api/v1` contract stays; an old app reads an unknown style as a gradient): `Cover` (Swift, `JuNotesCore/Model/Cover.swift`) and the server's cover record get `style = "template"`, `template` (one of the twelve ids) and `title` (`label`, `big`, `small`, `none`).
- Server: `src/JuNotes.Backend/Library/CoverArt.cs`, one function that returns the SVG of a cover (template, colour, title, or the picture for `image`), colours only through `PageRenderer.SafeColor`, the title escaped; the cover file answer and the web's `CoverTile` use it.
- iPad: `CoverView` draws the twelve templates; `CoverEditor` shows them first ("Vorlagen"), then own photo, own design, AI, colour and title.
- Tests: pure logic only: every template gives well-formed SVG, a title with markup is escaped, a bad colour falls back, an unknown template gives the gradient; Swift: old JSON decodes unchanged, new JSON round-trips.
- Done when: those tests are green (Swift in the CI), the web covers match the mockup at 375/1440, light/dark.

## After the slices

Merge into `dev`, dev release `v1.0.0-dev.1` (the image is built on GitHub; the package is made public by the owner's standing decision of 2026-12-11 for ghcr images), deploy the `notes` stack fresh with the new image (old volumes untouched, a `.bak` of the compose file and a way-back line), check health, sign in through the hub in a desk window, pair the iPad (the owner or his wife does this on the device).
