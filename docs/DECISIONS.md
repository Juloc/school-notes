# Decisions

Small decisions, one sentence each with its reason (agent rules C-11). The owner's own decisions stand in [PLAN-1.0.md](PLAN-1.0.md); a line here that he
overrules is changed here.

## 4 Dec 2026 (lead, for the move to the base and 1.0)

1. **Phases G and H go on `dev` before the move**, because their server, sync and iPad parts survive it and moving first would mean merging into code that
   no longer exists.
2. **School Notes moves onto base `dev`, not onto a release**, because there is no base 1.5 and the base releases once, as 2.0.0, after the apps are on it
   (base chief, 4 Dec).
3. **.NET 10 like the base**, because base 1.x targets it, every other app of the family runs on it, and staying on 11 would mean a second SDK and warnings
   in base code.
4. **No mockup round before the pages**: they are built from the kit in the family's style and the owner changes them when he sees them, because that is
   the owner's way of working from 4 Dec (via the JulOS chief); a design point that is truly open still goes to him.
5. **Google Drive backups use the base's outside accounts (Google)**, because base `dev` has them now and an own OAuth flow would be one more stopgap.
6. **The hub key is connected again** with the base's connect page after the move, because the old key is sealed under another owner and cannot be moved
   safely.
7. **The iPad sign-in window opens the new address** (`/app-login?…` instead of `/#/app-login?…`) in one iPad change; pairing with the code from the web
   stays for old builds, because the server never sees a `#` fragment.
8. **Notebook covers in the web use the nearest colour of a fixed palette**, because the base's HTML writer refuses `style=`; the iPad keeps its exact colours.
9. **The AI switch (D3) stays "on unless switched off"** and writes the base's `ai.enabled` for each person once, because that is how the owner decided D3 and
   the base's default would switch AI off for everybody.
10. **MCP: School Notes offers read tools first** (notebooks, page text, search, cards; own and shared, never another person's), reachable from the `ai`
    app through connect with the scope `tools`, because every app offers its tools there and reading carries no risk of loss; write tools follow later.
11. **Pages and endpoints move in the order of [BASE-MOVE.md](BASE-MOVE.md)**, security first: the person-delete veto and a test of every mapped endpoint
    come before any page, because 1.x leaves an unknown path unguarded.
