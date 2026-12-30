# School Notes: start here

Notes and learning for the iPad, with a web app and an own server: handwriting, notebooks, scans, search, school tasks and timetable. Formerly JuNotes; the technical names (`JuNotes.*`) stay.

Built on the shared framework.

`base/` is a copy and is never edited here; a fault or a missing part is mended in the base repository. How an app is built: [base/START.md](base/START.md). What runs and what is open: [docs/STATE.md](docs/STATE.md).

## Special here

- `/api/v1` is the frozen contract with the iPad app: only additive fields, contract tests stay green; `clients/ios` is not changed by server work.
- Notes are precious: every row and file has an owner; a new way to read or write notes names it and is tested with two people.
- Nothing school-specific by name (public repository): no school, no people; local facts stand only in `docs/LOCAL.md` (not checked in).
- School passwords are typed only by the person (rules for school data in `docs/PLAN-1.0.md`).
- `compose.yaml` still uses variables and `.env` (known deviation); `BACKUP_PASSPHRASE` stays in the environment on purpose.

## Where things are

| Path | What |
|---|---|
| `src/JuNotes.Frontend` | web pages, `Api/V1Door.cs` (the iPad contract), other doors |
| `src/JuNotes.Backend` | sync, files, library, backups, school import, AI |
| `database` | baseline `Schema.sql` and numbered migrations, never edited once released |
| `clients/ios` | the iPad app and its Swift package |
| `tests/JuNotes.Backend.Tests` | server tests and the contract tests |
| `store/install.json` | the store entry |

## Look up when needed

- [docs/PLAN-1.0.md](docs/PLAN-1.0.md): the plan, the owner's decisions, what stays out
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): design
- [docs/DECISIONS.md](docs/DECISIONS.md): why things are as they are
- [docs/STATUS.md](docs/STATUS.md): features and how they were checked
- [docs/IPAD-TESTS.md](docs/IPAD-TESTS.md): what to try on the iPad; handwriting list in `PRUEFLISTE-DEUTSCHE-SCHRIFT.md`
- [docs/BASE-MOVE.md](docs/BASE-MOVE.md), [docs/TESTS-OLD-WEB.md](docs/TESTS-OLD-WEB.md): the rest of the move to base; code points to them
- [docs/OPEN-FORMAT.md](docs/OPEN-FORMAT.md): the export format

## Run and check

- Run: see [README.md](README.md) (`compose.yaml` with `.env`).
- Test what you changed: `devq nice -n 10 dotnet test tests/JuNotes.Backend.Tests --filter "FullyQualifiedName~<Name>"` with `JUNOTES_TEST_DB` set (see README); the app's logic with `swift test` in `clients/ios/JuNotesCore`. All checks run on GitHub on every push to `dev`.
- Quick to the dev server, tests run beside it on GitHub; only what touches data, database, sign-in or rights, and a release, waits for green.
