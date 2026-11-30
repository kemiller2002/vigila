# Manifest: Vigila.Application (Tier 3)

Points at authority; it does not restate rules (`.sde/method/FEATURE-MANIFESTS.md`).

- **Purpose:** coordinates the Limen engine, effect requests, projection and the JSON boundary. Decides no legality.
- **State ownership:** engine `State` in `Dispatch.fs`. Presentation state is projected by `Projection.fs`; the browser holds none of record.
- **Transition ownership:** item transitions `src/Vigila.Transition/Transitions.fs`; connection transitions and probe interpretation `src/Vigila.Transition/Connection.fs`. `Dispatch.apply` only sequences them and issues effects.
- **Capabilities:** Http and Storage effects (`Effects.fs`); Aegis boundary capture (`Boundary.fs`).
- **Inbound interfaces:** `Boundary.handle` (Limen JSON), `Integration.fs` operations.
- **Outbound interfaces and effects:** `Effect` outbox (Http probes, Storage get/set/remove); `ItemStore` port in `Ports.fs`.
- **Tests:** `tests/Vigila.Application.Tests/`, `tests/browser/`.
- **Allowed direct dependencies:** `Vigila.Semantic`, `Vigila.Transition`, `EchelonFoundry.Aegis.Core`.
- **Normal modification boundary:** this project and its tests.
- **Escalation-required boundaries:** the Limen wire contract, the effect algebra, anything that decides legality (belongs in Tier 2), the token (never enters the engine, VIG-SEC-005).
- **Invariants and guards:** Aegis scopes are built only through `Ports.scopeFor`; `scripts/check-architecture.sh`; `ViewBindingTests.fs`.
