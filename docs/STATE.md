# State

Version 1.0.0-dev.13 (`Directory.Build.props`).

## What works

- Server on base with iPad pairing and library pages; web app; iPad app built by CI for sideloading. What is built in detail: [STATUS.md](STATUS.md).

## Open

- The rest of the move to base: old web endpoints become base services, their tests are skipped until then ([TESTS-OLD-WEB.md](TESTS-OLD-WEB.md), with the rules to carry over).
- Stopgaps until base has the part: hand-back to `junotes://`, file answer, person-delete hook, model, effort and timeout per AI call, outbound guard ([BASE-MOVE.md](BASE-MOVE.md)).
- The install still uses a Compose file with variables.
- Test on a real iPad ([IPAD-TESTS.md](IPAD-TESTS.md), [German handwriting](PRUEFLISTE-DEUTSCHE-SCHRIFT.md)).

## Not checked

- The iPad app was hardly tried on a real iPad.
