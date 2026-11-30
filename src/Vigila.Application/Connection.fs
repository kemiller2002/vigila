/// Tier 3 - the requests and persisted keys of the connection flow.
///
/// The connection state machine, the configuration rules and the
/// interpretation of probe results live in `Vigila.Transition.Connection`
/// (Tier 2). This module only says where to ask: the localStorage keys the
/// engine reads and writes, and the HTTP effects that probe GitHub. It does
/// not own the token, which never enters the engine (VIG-SEC-005).
///
/// Requirements: VIG-SEC-002, VIG-SEC-009, VIG-SEC-010, VIG-SEC-014.
module Vigila.Application.Connection

open Vigila.Transition.Connection

// ---------------------------------------------------------------------------
// Persisted keys
// ---------------------------------------------------------------------------

/// The `localStorage` keys the engine reads and writes (VIG-SEC-002).
///
/// The token's own key is deliberately absent: the engine never names it,
/// because naming it is the first step towards reading it. `TokenPresent` is a
/// flag the kernel maintains beside the token, and it is the whole of what the
/// engine is told.
module Keys =
    [<Literal>]
    let Repository = "vigila.repository"

    [<Literal>]
    let Branch = "vigila.branch"

    [<Literal>]
    let TokenPresent = "vigila.tokenPresent"

    let all = [ Repository; Branch; TokenPresent ]

// ---------------------------------------------------------------------------
// Validation requests (VIG-SEC-009)
// ---------------------------------------------------------------------------

[<Literal>]
let private ApiRoot = "https://api.github.com"

/// How long a validation request may take before the kernel gives up.
[<Literal>]
let TimeoutMs = 15000

/// The request that proves the repository is reachable and readable, and — from
/// the same response — whether the credential may write.
///
/// One request answers both because GitHub returns `permissions.push` on the
/// repository resource for an authenticated caller. VIG-SEC-010 asks that
/// capability be determined safely rather than by a probe write where possible,
/// and this is that safer means.
let readProbe (settings: ConnectionSettings) =
    { CorrelationId = ""
      Method = Effects.Get
      Url = $"%s{ApiRoot}/repos/%s{RepositoryId.value settings.Repository}"
      Headers = []
      Body = None
      TimeoutMs = TimeoutMs }
    : Effects.HttpEffect

/// The request that proves the configured branch exists (VIG-SEC-009,
/// VIG-SEC-014).
let branchProbe (settings: ConnectionSettings) =
    { CorrelationId = ""
      Method = Effects.Get
      Url =
        $"%s{ApiRoot}/repos/%s{RepositoryId.value settings.Repository}/branches/%s{BranchName.value settings.Branch}"
      Headers = []
      Body = None
      TimeoutMs = TimeoutMs }
    : Effects.HttpEffect
