# Tests that still wait for the rewrite of the old web API

The old `/api/web/v1` JSON routes are gone. The tests that call them are **skipped** (`[RequiresDatabaseFact(Skip = ...)]`, reason: this page) until their area is rewritten against pages and services.

43 tests are skipped (counted in the source on 22 Dec 2026):

| Test class | Skipped |
|---|---|
| WriteTests | 10 |
| WebApiTests | 9 |
| BackupSettingsTests | 8 |
| AiHubTests | 7 |
| AdminApiTests | 5 |
| HandwritingSearchTests | 4 |

DeviceTests, DevicesAdminTests, OwnerTests, PersonDeleteTests, SecurityFindingsTests, AiSwitchTests, NotebookHistoryTests and SharesTests run again.

## Carry over when the pages are built

These rules lived only in the removed routes, so no test holds them now. The stores behind them are there and tested.

- Devices of everybody: only the administrator sees the counts, revokes a person's devices (logged) and sees who has the AI off.
- Shared token: switching off needs a fresh second factor and a device of the pinned person seen in the last 30 days; switching on needs the token in the environment; both are logged.
- Deleting a person's notes: a backup first, never one's own, only the administrator, logged.
- Sharing: a page to share and take back (none today), both logged.
- A failed claim of the old rows is shown to the administrator.

## Failing for another reason (not old-route)

- BackupServiceTests (3) and BackupMirrorIntegrationTests (2): `pg_dump` is not installed on the build machine. They need the PostgreSQL 18 client tools (or `JUNOTES_TEST_PGDUMP` and `JUNOTES_TEST_PGRESTORE` pointing at them); no code fault.
- PageBudgetTests (1): the start page `/` writes every loose and shared notebook into one page (547 kB for 3000 notebooks, budget 100 kB). The page needs paging like the notebook page has (`?after=`), which is a change of the page itself and is left to the library slice.
