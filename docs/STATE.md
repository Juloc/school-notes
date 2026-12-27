# State

As of 27 Dec 2026.

## What runs

- v1.0.0-dev.5, since 26 Dec 2026.
- Server on base with iPad pairing and library pages; web app; iPad app built by CI for sideloading.

## Open

- The rest of the move to base: old web endpoints become base services, their tests are skipped until then (`docs/TESTS-OLD-WEB.md`).
- Base asks: hand-back to `junotes://`, file answer, person-delete hook (stopgap trigger), model, effort and timeout per AI call, outbound guard.
- The install still uses a Compose file with variables.
- Test on a real iPad (`docs/IPAD-TESTS.md`).

## Known gaps

- The iPad app was hardly tried on a real iPad.
