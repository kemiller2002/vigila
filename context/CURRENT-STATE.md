# Vigila current state

Updated 2026-11-30. The work record is `.ros/work/queue.json`.

## Repository status

Vigila is an F# four-tier application (Semantic, Transition, Application, hosts) running as a Limen engine in WASM behind a Forma page. Tooling: Praxis 3.26.0, Ordo 1.20.0, Aegis.Core 2.0.2, Forma 1.0.1, Folio 0.4.1, Limen 0.9.1.

## Observed facts

- The connection flow is implemented. Its state machine and the interpretation of probe results are in Tier 2 (`src/Vigila.Transition/Connection.fs`); Tier 3 only sequences them and issues effects.
- Aegis scopes are built only through `Ports.scopeFor`.
- `Dispatch.fs` was split into `Dispatch`, `Projection` and `Boundary`; each is under 500 lines.
- 308 requirements are counted: 301 section-derived plus 7 `VIG-SHR`, all under `####` headings. `VIG-SHR-030` has no applicable surface yet (no printable artifact).
- `SDE-MAP.md` and `sde.config.json` exist. `sde verify` was not run in this session.
- `Vigila.Host.GitHub` is not composed by the browser app.

## Open

WI-0021 (refused-capture UI), WI-0027 (22 unattributed commits), WI-0030 (time capability owner), and conformance F-3, F-8, F-9. See `HANDOFF.md`.
