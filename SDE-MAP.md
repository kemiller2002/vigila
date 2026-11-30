# Vigila semantic map

Routing table for State-Directed Engineering (`.sde/method/FEATURE-MANIFESTS.md`).
It points at authority and states no rules. Tier doctrine:
`.sde/architecture/FOUR-TIER-ARCHITECTURE.md`; ADR-0001 records the layout.

| Semantic area / feature | Purpose | Location | Manifest | Notes |
|---|---|---|---|---|
| Item semantics (Tier 1) | Items, kinds, statuses, identifiers, time, tags, notes, history, actors | `src/Vigila.Semantic/` | not needed, see below | Tests: `tests/Vigila.Semantic.Tests/` |
| Item transitions (Tier 2) | Which item status changes are legal | `src/Vigila.Transition/Transitions.fs` | not needed, see below | Tests: `tests/Vigila.Transition.Tests/Tests.fs` |
| Connection state machine (Tier 2) | Repository/branch configuration rules, connection transitions, interpretation of probe results | `src/Vigila.Transition/Connection.fs` | not needed, see below | WI-0025. Tests: `tests/Vigila.Transition.Tests/ConnectionTransitionTests.fs`, `tests/Vigila.Application.Tests/ConnectionTests.fs` |
| Engine and effect requests (Tier 3) | Engine state, commands, `apply` sequencing, effect algebra, probe requests, persisted keys | `src/Vigila.Application/` (`Effects.fs`, `Connection.fs`, `Dispatch.fs`) | `src/Vigila.Application/manifest.md` | Limen engine side |
| Projection and wire boundary (Tier 3) | View projection; Limen JSON boundary guarded by Aegis | `src/Vigila.Application/` (`Projection.fs`, `Boundary.fs`, `Ports.fs`) | `src/Vigila.Application/manifest.md` | Aegis scopes are built only through `Ports.scopeFor` (WI-0026) |
| Integration contract (Tier 3) | Agent-facing integration operations and wire form | `src/Vigila.Application/` (`Integration.fs`, `IntegrationWire.fs`) | `src/Vigila.Application/manifest.md` | Not composed by the browser app |
| GitHub host (Tier 4) | Item storage in a GitHub repository, behind `ItemStore` | `src/Vigila.Host.GitHub/` | not needed, see below | Staged boundary, not composed by the browser app (conformance F-7) |
| WASM shim (Tier 4) | Exposes `Boundary.handle` to the browser | `src/Vigila.Wasm/` | not needed, see below | One forwarding method |
| CLI (Tier 4) | Command-line host | `src/Vigila.Cli/` | not needed, see below | |
| Browser kernel and UI | Limen kernel, Forma page, transport | `web/` | not needed, see below | Native HTML, Forma, Limen; the engine owns state |

## Repository-wide composition

- Composition/root entry points: `src/Vigila.Wasm/Program.cs` (browser), `src/Vigila.Cli/Program.fs` (CLI)
- Shared contracts: `docs/requirements/` (requirements), `docs/architecture/ADR-*.md` (decisions), `schemas/`
- Architecture checks: `scripts/check-architecture.sh` (dependency direction only; it does not detect misplaced responsibility, see `docs/architecture/SDE-CONFORMANCE-2026-09-25.md` G-1)
- Boundary checks: `aegis-boundaries.json`, `npx limen verify --strict`, `tests/Vigila.Application.Tests/ViewBindingTests.fs`
- Browser and conformance tests: `tests/browser/`, `tests/conformance/` (`npm run ui:conformance`)

## Areas without separate manifests

| Area | Reason a separate manifest is not needed |
|---|---|
| `src/Vigila.Semantic/` | One project of small, single-purpose modules (largest 213 lines); ownership is obvious from the file name and `.sde` Tier 1 doctrine. |
| `src/Vigila.Transition/` | Two files, each a single transition authority; the module headers state ownership. |
| `src/Vigila.Host.GitHub/` | One host adapter behind one port (`ItemStore`); ADR-0002 and ADR-0004 describe it. |
| `src/Vigila.Wasm/` | A single forwarding method. |
| `src/Vigila.Cli/` | A single file. |
| `web/` | Presentation and transport only; state and legality live in the engine. |
