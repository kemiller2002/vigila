# Vigila handoff

The authoritative work record is `.ros/work/queue.json` (`./praxis work`). This file is a summary and goes stale; check the queue first.

## Current state (2026-11-30)

- Praxis 3.26.0, Ordo 1.20.0, Forma 1.0.1, Folio 0.4.1, Limen 0.9.1, Aegis.Core 2.0.2 (see `conditor.json`).
- The connection flow (repository, branch, token presence, probes) works in the browser app. Item capture is local to the engine; `Vigila.Host.GitHub` is built and tested but composed by nothing.
- SDE conformance branch `claude/vigila-sde-conformance` (draft PR, not merged) closes WI-0019, WI-0020, WI-0025, WI-0026 and WI-0028. See `docs/architecture/SDE-CONFORMANCE-2026-09-25.md` for the findings.

## Layout

Tier 1 `Vigila.Semantic`, Tier 2 `Vigila.Transition` (item transitions and the connection state machine), Tier 3 `Vigila.Application` (`Dispatch`, `Projection`, `Boundary`, effects, ports), Tier 4 `Vigila.Host.GitHub`, `Vigila.Wasm`, `Vigila.Cli`. Routing: `SDE-MAP.md`.

## Validation

```bash
export PATH=/opt/dotnet:$PATH
dotnet test Vigila.sln
bash scripts/check-architecture.sh
npm ci && npm run test:browser && npm run ui:conformance
./praxis validate
```

## Open items

- WI-0021: decide how a refused capture is shown in the UI (`error`/`hasError` are projected but unreachable).
- WI-0027: 22 unattributed commits on `main` since 2026-09-23 and the PR-only path to `main`. Needs Git evidence reconciliation; attribution must not be invented.
- WI-0030: no repository owns the portfolio time capability that `Vigila.Semantic.Time` duplicates.
- Conformance F-3, F-8, F-9 (change classification, completion reports, execution durations) remain process findings.
