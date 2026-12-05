# Help agent instructions

User guides for OpenNest, shipped in the app's `Help` folder; see README.md for layout,
build and capture steps. The repository's root AGENTS.md also applies.

- Write for shop users, not developers: what to click and why, in the app's own labels.
  Keep implementation detail in the OpenNest repo's `docs/`.
- Number markup callouts in the order the steps under the picture are written, and
  keep one numbered list per picture.
- `docs/topics.json` IDs are a contract with the app (`src/OpenNest/Help/HelpTopics.cs`; `HelpTopicsTests` fails on an unmapped ID):
  never rename or remove one; point it at a new page or `page.html#anchor`. Give
  targeted headings explicit anchors (`## Heading {#anchor}`).
- Run `python tools/build.py` before committing; it fails on broken links and on topics
  that point at missing pages.
- Never take captures in Database storage mode against a real or shared server: it
  allocates real nest numbers and shows customer data. Use `tools/launch-app.ps1`, and for
  Database-mode screens the throwaway server from `tools/seed-server.ps1` (README.md,
  Database-mode screens). Mask personal, customer or job data in captures; never invent
  people's names (keep the seed data's `SAVED_BY` initials or leave them blank).
- Commit raw captures and manifests, never `docs/images/`, `site/` or `dist/`.
- Commit page changes together with the app change they describe.
