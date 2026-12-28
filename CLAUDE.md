# School Notes: start here

Notes and learning for the iPad, with a web app and an own server: handwriting, notebooks, scans, search, school tasks and timetable. Formerly JuNotes; the technical names (`JuNotes.*`) stay.

Built on the shared framework. base version: **2.0.1-dev.151** (the copy in `base/`, never edited here).

**Read first:** [base/START.md](base/START.md) (how an app is built; until this copy has it, [base/RULES-INDEX.md](base/RULES-INDEX.md)), then [docs/STATE.md](docs/STATE.md) (what runs, what is open).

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
