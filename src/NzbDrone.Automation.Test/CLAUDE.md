# NzbDrone.Automation.Test

## Purpose

End-to-end UI integration tests for Mangarr. Every test boots a real backend instance via `NzbDroneRunner` (data dir isolated under `_tests/` and DB wiped per fixture per Phase 18 D-05), drives the Mangarr frontend via `Microsoft.Playwright` (.NET binding), and asserts on state — never just rendering — against the live React+API stack.

**Phase 18 (2026-05-13) replaced the inherited Selenium-WebDriver harness with Playwright .NET.** Sonarr upstream is still on Selenium 3.141.0 (see [DIVERGENCE.md](../../DIVERGENCE.md)).

**Absolute Path**: `C:\Users\<user>\Desktop\Mangarr\Mangarr\src\NzbDrone.Automation.Test`

## Key Files

| File | Purpose |
|------|---------|
| `Mangarr.Automation.Test.csproj` | NuGet pins. `Microsoft.Playwright` + `Microsoft.Playwright.NUnit` (Phase 18 D-01); no Selenium references. |
| `AutomationTest.cs` | Base class. Preserves `NzbDroneRunner.KillAll/Start(true)` lifecycle (D-05); exposes `IPage Page`, `IBrowserContext Context`, `string RootUri` to fixtures. |
| `PageModel/PlaywrightSetUpFixture.cs` | NUnit `[SetUpFixture]` — assembly-scoped `IPlaywright` + `IBrowser` lifecycle. Analog: `src/NzbDrone.Core.Test/Framework/DbTestCleanup.cs`. |
| `PageModel/PageBase.cs` | Playwright `IPage` wrapper. Auto-waiting replaces Selenium's manual `WaitForNoSpinner` + `WaitForId`; fluent return-this pattern (D-17) preserved from the Sonarr shape. |
| `PageModel/*Page.cs` | One PageObject per top-level route (`MangaIndexPage`, `MangaDetailsPage`, `AddMangaPage`, `CalendarPage`, `MangaQueuePage`, `MangaHistoryPage`, `MangaBlocklistPage`, `MangaMissingPage`, `MangaCutoffUnmetPage`, `SystemStatusPage`, etc). Sonarr-shape names (`SeriesIndexPage`, `AddSeriesPage`) are forbidden — those frontend dirs were deleted in Phase 17.3. |
| `PageModel/Modals/*Modal.cs` | One PageObject per modal (`AddMangaModal`, `EditMangaModal`, `DeleteMangaModal`, `InteractiveSearchModal`, `InteractiveImportModal`, etc). |
| `PageModel/Settings/Settings*Page.cs` | One PageObject per Settings sub-page. |
| `Flows/*.cs` | Reusable cross-page sequences (D-08). Pre-cataloged: `AddMangaFlow.AddByMangaDexIdAsync`, `SearchAndGrabFlow.GrabFirstReleaseAsync`. New flows added when a sequence is used by ≥2 fixtures. |
| `TestKit/TestKit.cs` | Pre-seed baseline (D-07) — API-driven root folder + InProcess client + default `TranslationProfile` before any browser opens. Fixtures testing settings flows override the seed. |
| `TestKit/CassetteHandler.cs` | Record/replay `DelegatingHandler` for external services (D-09/D-10). Sentinel 1×1 PNG substitution for image binaries (D-12). |
| `Tests/Routes/*LoadFixture.cs` | Route-axis coverage (Plan-03 / Plan-09 — every entry in `frontend/src/App/AppRoutes.tsx` has one). |
| `Tests/AddManga/*Fixture.cs` | AddManga cluster (Plan-04). |
| `Tests/Activity/*Fixture.cs` | Queue/History/Blocklist (Plan-05). |
| `Tests/Wanted/*Fixture.cs` | Missing/CutoffUnmet/Calendar (Plan-06). |
| `Tests/Settings/*Fixture.cs` | Settings sub-pages (Plan-07). |
| `Tests/InteractiveSearch/*Fixture.cs` + `Tests/InteractiveImport/*Fixture.cs` | Interactive search + import (Plan-08). |
| `Tests/LiveService/*LiveFixture.cs` | LiveService tier — hits real MangaDex/AniList/MAL with contract-invariant assertions. Nightly only via `[Category("LiveService")]` (D-10). |

## Patterns / Conventions

### Category attributes

Every `[Test]` carries `[Category("AutomationTest")]`. Tagging:
- `[Category("PRSmoke")]` — included in the per-PR smoke job (target ~10–20 total tests across all clusters; D-14). Use for top-nav route loads, the AddManga happy path, the SearchAndGrab happy path, one Settings save/load round-trip.
- `[Category("LiveService")]` — runs nightly only against real services (D-10). Use for upstream-contract probes (`api.mangadex.org`, `comix.to` runtime signer, AniList GraphQL, MAL).

Tests with neither tag are part of the full nightly offline-cassette suite.

### Selector strategy (D-18)

Use `Page.GetByTestId("...")` for all interactive elements. The `data-testid` attribute is the contract — frontend annotation sweep happens inside the cluster plan that authors the tests.

**Allowed `data-testid` prefixes:**
- `manga-*` (Manga library, detail, edit, delete)
- `chapter-*` (Chapter row / cell / actions)
- `add-manga-*` (Add Manga flow + modal)
- `interactive-search-modal-*` (interactive search modal)
- `interactive-import-modal-*` (interactive import modal)
- `queue-*` / `history-*` / `blocklist-*` (Activity)
- `missing-*` / `cutoff-unmet-*` / `calendar-*` (Wanted)
- `settings-*` (Settings root + sub-pages; e.g. `settings-translation-profiles-*`)
- `system-*` (System pages: status, tasks, backup, updates, events, logs)
- `nav-*` (top-nav sidebar items)

**Forbidden prefixes (Sonarr-shape — these would break sonarr-consistency-audit):**
- `series-*` — Mangarr uses `manga-*`
- `episode-*` — Mangarr uses `chapter-*`
- `add-series-*` — Mangarr uses `add-manga-*`
- `season-*` — Mangarr has no Season peer

For pure content assertions where no interaction happens, `Page.GetByRole(role, new() { Name = ... })` is acceptable at the author's discretion (D-18).

### State-not-rendering assertions

Per `feedback_verify_ui_state_not_just_rendering.md`: visible rows can hide silent rejection icons. Every `[Test]` must assert on STATE (decision, count, value, API response, error class) in addition to (or instead of) bare `ToBeVisibleAsync()`. The Plan-10 CI gate `scripts/audit-test-assertions.sh` enforces this — pure visibility tests fail at PR time.

### NUnit parallelism

`[NonParallelizable]` (assembly-wide default per Phase 18 RESEARCH §Parallelism — documented incompatibility on Microsoft.Playwright.NUnit + cross-fixture parallel). Do not opt fixtures into parallel without a spike that revisits microsoft/playwright-dotnet#1787 + #2218.

### Authoring loop (D-04)

Capture: `playwright codegen --target csharp http://localhost:8989/<route>` produces a C# starter.

Post-codegen edit checklist:
1. Wrap output in `[Test]` with `[Category("AutomationTest")]` (and optionally `[Category("PRSmoke")]`).
2. Replace absolute URL with `$"{RootUri}/<route>"` — never hardcode `http://localhost:8989`.
3. Replace string/CSS selectors with `Page.GetByTestId(...)` per the allowed prefixes above.
4. Add at least one state assertion.
5. Confirm `bash scripts/audit-test-assertions.sh` passes locally before pushing.

### Comix offline-tier seam choices (Phase 33)

Phase 33 (COMIX2-01) delivers the offline-tier Comix seam that Phase 18 D-11 spoke
about aspirationally. Authors of NEW fixtures have two seam choices depending on
whether the fixture exercises the indexer search/grab fan-out.

**A. Cassetting signer (preferred — fixtures that exercise indexer fan-out).**
comix.to encrypts response bodies + rotates anti-bot signing per deploy, so it
CANNOT be HTTP-cassette'd at the `IHttpClient` layer (Phase 17 D-05 / Phase 18 D-11).
Instead `CassettingComixSigner : IComixSigner` (Phase 33 D-02) records/replays the
DECODED Comix payloads at the signer boundary. Record once via
`MANGARR_TEST_CASSETTE_MODE=ReplayOrRecord` +
`MANGARR_TEST_CASSETTE_DIR=src/NzbDrone.Automation.Test/Fixtures/Cassettes`
(the PARENT dir — the HTTP `CassetteHandler` reads MangaDex cassettes flat at the
root; the Comix signer appends `Comix/`), commit the cassettes under
`Fixtures/Cassettes/Comix/`, and CI runs `Replay` by default. The 3 InteractiveSearch
fixtures (`InteractiveSearchModalFixture`, `InteractiveSearchGrabFixture`,
`InteractiveSearchOpenFixture`) are the canonical examples post-Phase-33 — each asserts
≥1 `data-source='Comix'` row renders.

**B. Disabled-by-default baseline (the offline-safe default — GH #268).**
The automation tier seeds the Comix indexer **disabled by default**: the final step of
`TestKit.SeedBaselineAsync(bool disableComixIndexer = true)` clears the seeded Comix
indexer's Enable* flags, so an un-cassetted Comix fan-out (InteractiveSearch / add-manga
conditional backfill search / ImportListSync) can't escape to the live network. This is
wired through `AutomationTest.DisableComixIndexerInBaseline` (virtual, default `true`),
so **every fixture is offline-safe by construction with no per-fixture setup**. GH #268
removed the ~92 legacy per-fixture `DisableComixIndexerAsync()` callsites (and deleted
the obsolete public method) in favor of this single baseline default.

Fixtures that DO exercise Comix offline (the seam-A cassetting fixtures above) opt out by
overriding `protected override bool DisableComixIndexerInBaseline => false;`, which keeps
the seeded Comix indexer enabled for their cassette-replayed fan-out.

Full mechanism: `.planning/phases/33-comix-coverage-restore-v1-2-inserted-2026-05-23/33-CONTEXT.md`
(D-02..D-11) + `src/NzbDrone.Core/Indexers/Comix/CLAUDE.md` "Phase 17 Invariants".

### Failure artifacts (D-15)

`PageBase.cs` starts a Playwright trace on `[SetUp]` and stops it on `[TearDown]`. On failure, GHA uploads:
- `_tests/net10.0/traces/**/*.zip` (full trace; open with `playwright show-trace trace.zip`)
- `_tests/net10.0/screenshots/**/*.png` (per-step screenshots)
- `~/.config/Mangarr/logs/mangarr.txt` (backend NLog tail)

Trace viewer makes failures self-explanatory — never debug a CI failure without pulling the trace.

## Manga Adaptation Notes

| Decision | Source | Applied to |
|----------|--------|------------|
| D-01 — Driver swap Selenium → Playwright | [.planning/phases/18-.../18-CONTEXT.md](../../.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-CONTEXT.md) | `Mangarr.Automation.Test.csproj`, `AutomationTest.cs`, `PageModel/PageBase.cs` |
| D-04 — Claude-MCP → C# authoring loop | same | This entire file's "Authoring loop" section |
| D-05 — Fresh DB per fixture | same | `AutomationTest.cs` `[OneTimeSetUp]` calls `NzbDroneRunner.KillAll/Start(true)` |
| D-07 — Pre-seeded baseline | same | `TestKit/TestKit.cs` |
| D-08 — Shared Flow helpers as first-class deliverables | same | `Flows/*.cs` directory |
| D-09 / D-10 — Cassette replay + LiveService tier | same | `TestKit/CassetteHandler.cs` + `Tests/LiveService/` |
| D-11 — Comix offline-tier seam | Phase 33 delivers the boundary mock at the `IComixSigner` layer (D-02) — there is no `IComixIndexer` interface to mock. See `### Comix offline-tier seam choices (Phase 33)`. |
| D-12 — Sentinel PNG + ≤3 real-byte image fixtures | same | `TestKit/Fixtures/` (sentinel) + `TestKit/Fixtures/RealBytes/` (bucketed) |
| D-13 / D-16 — Tiered CI: per-PR smoke + nightly full SQLite+Postgres matrix | same | `.github/workflows/build_v5.yml` jobs `automation_test_pr_smoke` / `_nightly` / `_liveservice` |
| D-14 — PRSmoke subset via `[Category("PRSmoke")]` | same | Tag a test as `PRSmoke` only when its route or flow is core to a top-nav user path |
| D-15 — Failure artifacts | same | `PageBase.cs` trace start/stop + GHA artifact upload |
| D-17 — PageObject per page, fluent return-this | same | `PageModel/*Page.cs` shape |
| D-18 — `data-testid` selector strategy | same | This file's "Selector strategy" section |
| D-19 — `MainPagesTest.cs` deleted outright | same | File does not exist (`! test -f MainPagesTest.cs`) |

## Cross-References

- [`DIVERGENCE.md`](../../DIVERGENCE.md) — Selenium → Playwright swap recorded under `## Already-Merged Divergences (on Mangarr-v0)`
- [`.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-CONTEXT.md`](../../.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-CONTEXT.md) — D-01..D-19 (locked decisions driving every convention above)
- [`.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-RESEARCH.md`](../../.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-RESEARCH.md) — Playwright .NET 1.59.0 pin, parallelism analysis, CI integration deltas
- [`.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-PATTERNS.md`](../../.planning/phases/18-automated-ui-integration-test-suite-playwright-net/18-PATTERNS.md) — analog file map (28 files classified)
- [`.planning/phases/18-automated-ui-integration-test-suite-playwright-net/INVENTORY.md`](../../.planning/phases/18-automated-ui-integration-test-suite-playwright-net/INVENTORY.md) — four-axis inventory; every row must have ≥1 green test here
- [`.claude/skills/mangarr-phase-smoke-test/SKILL.md`](../../.claude/skills/mangarr-phase-smoke-test/SKILL.md) §"Task 7" + §"Task 8" — capture-into-suite loop driving sustainment of inventory coverage
- [`scripts/audit-ui-inventory.sh`](../../scripts/audit-ui-inventory.sh) — PR-time coverage gate (Plan-10 product)
- [`scripts/audit-test-assertions.sh`](../../scripts/audit-test-assertions.sh) — PR-time state-not-rendering anti-pattern gate (Plan-10 product)
- [`src/NzbDrone.Test.Common/NzbDroneRunner.cs`](../NzbDrone.Test.Common/NzbDroneRunner.cs) — reused unchanged; supplies the `KillAll/Start(true)` lifecycle pattern
- [`.planning/phases/33-comix-coverage-restore-v1-2-inserted-2026-05-23/33-CONTEXT.md`](../../.planning/phases/33-comix-coverage-restore-v1-2-inserted-2026-05-23/33-CONTEXT.md) — Phase 33 D-02..D-11 (CassettingComixSigner offline-tier seam + `DisableComixIndexerAsync` deprecation)
