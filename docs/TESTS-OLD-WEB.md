# Tests that still wait for the rewrite of the old web API

Source: the full server test run of build/library-200 (631 tests) and the run after build/tests-200; every test below fails because the old `/api/web/v1` JSON route it calls is gone (404 or an empty body). The old tests are kept, not skipped: each class is rewritten against the pages and file addresses with slice 6.

Count is the number of failing tests of the class in the last full run (before the four fixes of build/tests-200). Check the list with `grep -c` on the test log when the slice is done.

| Test class | Failing | Reason |
|---|---|---|
| DeviceTests | 21 | old /api/web/v1 route, rewritten with slice 6 |
| SharesTests | 16 | old /api/web/v1 route, rewritten with slice 6 |
| WriteTests | 10 | old /api/web/v1 route, rewritten with slice 6 |
| WebApiTests | 9 | old /api/web/v1 route, rewritten with slice 6 |
| DevicesAdminTests | 8 | old /api/web/v1 route, rewritten with slice 6 |
| BackupSettingsTests | 8 | old /api/web/v1 route, rewritten with slice 6 |
| AdminApiTests | 3 | old /api/web/v1 route, rewritten with slice 6 |
| NotebookHistoryTests | 4 | old /api/web/v1 route, rewritten with slice 6 |
| HandwritingSearchTests | 4 | old /api/web/v1 route, rewritten with slice 6 |
| PersonDeleteTests | 3 | old /api/web/v1 route, rewritten with slice 6 |
| OwnerTests | 3 | old /api/web/v1 route, rewritten with slice 6 |
| SecurityFindingsTests | 1 | old /api/web/v1 route, rewritten with slice 6 |

AiHubTests and AiSwitchTests are rewritten on the door `/api/v1` and `HubAi` (build/ai-hubai-200) and no longer wait; the codex tests of AdminApiTests are gone with Codex.

## Failing for another reason (not old-route)

- BackupServiceTests (3) and BackupMirrorIntegrationTests (2): `pg_dump` is not installed on the build machine. They need the PostgreSQL 18 client tools (or `JUNOTES_TEST_PGDUMP` and `JUNOTES_TEST_PGRESTORE` pointing at them); no code fault.
- PageBudgetTests (1): the start page `/` writes every loose and shared notebook into one page (547 kB for 3000 notebooks, budget 100 kB). The page needs paging like the notebook page has (`?after=`), which is a change of the page itself and is left to the library slice.
