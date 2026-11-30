/// Tier 3 - the Limen engine.
///
/// Limen splits a browser application into *capability* (the browser, which can
/// touch the DOM, the network and storage) and *authority* (the engine, which
/// decides what is true and what may happen). This module is Vigila's authority
/// side: it receives a `BrowserToEngineMessage` as JSON and returns an
/// `EngineToBrowserMessage` as JSON.
///
/// Two consequences follow from that contract, and both are requirements Vigila
/// already had:
///
///   * The engine never calls `fetch` or touches `localStorage`. It *asks* for
///     an effect and the kernel performs it (VIG-GOV-014).
///   * Nothing but plain serializable data crosses, so the domain cannot leak a
///     browser type into itself (VIG-GOV-015).
///
/// The protocol is Limen's, version 1. See the `protocol` export of
/// `@echelon-foundry/limen`.
module Vigila.Application.Dispatch

open System
open System.Text
open System.Text.Json
open Aegis
open Vigila.Semantic.Identifiers
open Vigila.Semantic.Time
open Vigila.Semantic.Actors
open Vigila.Semantic.Items
open Vigila.Semantic.Item
open Vigila.Application.Effects
open Vigila.Transition.Connection
module Machine = Vigila.Transition.Connection
open Vigila.Application.Connection

/// The engine's authoritative state.
///
/// `Outbox` and `Awaiting` are how a step communicates with the kernel. A step
/// is a pure function, so it cannot perform an effect; it can only leave one in
/// the outbox for the kernel to pick up, and remember what it is waiting for so
/// the eventual result can be matched to the request that caused it.
[<NoComparison>]
type State =
    { Items: Item list
      Draft: string
      Error: string
      Connection: Connection
      SetupRepository: string
      SetupBranch: string
      SetupTokenEntered: bool
      SetupError: string
      OperationalFault: Presentation.T option
      Outbox: Effect list
      Awaiting: Map<string, Awaiting>
      NextCorrelation: int }

/// What an outstanding effect was asked for.
///
/// Keyed by correlation id, because Limen's results arrive asynchronously and
/// carry nothing but that id. Without this the engine would have to guess which
/// request a result belonged to, and guessing is how a validation failure gets
/// attributed to the wrong step.
and Awaiting =
    | RestoringRepository
    | RestoringBranch
    | RestoringTokenPresence
    | ProbingRepositoryRead
    | ProbingBranchExists
    /// A write whose acknowledgement carries nothing the engine needs.
    ///
    /// Distinct from the `Restoring…` cases on purpose: a storage *write* is
    /// acknowledged with the same message shape as a storage *read*, so reusing
    /// a read's tag makes the acknowledgement look like "restored an empty
    /// value" and silently clears the field that was just saved.
    | AcknowledgingWrite

let initial =
    { Items = []
      Draft = ""
      Error = ""
      Connection = disconnected
      SetupRepository = ""
      SetupBranch = BranchName.Default
      SetupTokenEntered = false
      SetupError = ""
      OperationalFault = None
      Outbox = []
      Awaiting = Map.empty
      NextCorrelation = 0 }

/// The clock the engine hands to the domain.
///
/// Reading the wall clock is an effect, and VIG-TIME-023 keeps it out of domain
/// logic — so it is read here, at the composition root, and passed in. Limen's
/// protocol has no Time effect to route it through; if one is added later this
/// is the single place that changes.
let private clock =
    Clock.create (fun () -> Instant.ofDateTimeOffset DateTimeOffset.UtcNow)

/// The id source the engine hands to the domain, for the same reason as the
/// clock: randomness is an effect, so it is drawn at the composition root and
/// Tier 1 stays deterministic for given inputs (Echelon VIG-F6).
let private ids = IdSource.create Guid.NewGuid


/// Who the engine attributes changes to.
///
/// A placeholder until the connection flow identifies the user
/// (VIG-SEC-001). It is deliberately not "unknown": VIG-DOM-035 wants an actor
/// type and a name, and "the person at this browser" is what this is.
let private localUser =
    match Actor.human "local" with
    | Ok actor -> actor
    | Error message -> failwith $"The local actor is invalid: %s{message}"

// ---------------------------------------------------------------------------
// Commands - what the engine may be asked to do
// ---------------------------------------------------------------------------

type Command =
    | EditDraft of string
    | Capture
    | EditSetupRepository of string
    | EditSetupBranch of string
    | SetupTokenEntered of bool
    | Connect
    | Disconnect
    | Restore
    | StorageValue of correlationId: string * value: string option
    | HttpOutcome of correlationId: string * outcome: HttpOutcome
    | Ignored

/// What the kernel observed when it performed an Http effect.
///
/// `Unknown` is carried rather than folded into a failure because Limen's
/// protocol reports "dispatched but the outcome was never observed" as its own
/// case, and VIG-UI-014 forbids reporting an unobserved result as either a
/// success or a definite failure.
and HttpOutcome =
    | Responded of status: int * body: string
    | Unreachable
    | Unknown

/// Maps a semantic event to a command.
///
/// Unknown event names become `Ignored` rather than an error: the DOM is not
/// authoritative, and an event the engine does not understand is a binding
/// mistake, not a domain failure.
let eventToCommand (name: string) (value: string option) =
    match name with
    | "titleChanged" -> EditDraft(defaultArg value "")
    | "capture" -> Capture
    | "repositoryChanged" -> EditSetupRepository(defaultArg value "")
    | "branchChanged" -> EditSetupBranch(defaultArg value "")
    // The kernel reports only whether a token has been typed, never the token.
    | "tokenEntered" -> SetupTokenEntered(defaultArg value "" <> "")
    | "connect" -> Connect
    | "disconnect" -> Disconnect
    | _ -> Ignored

// ---------------------------------------------------------------------------
// Transitions - Tier 3 sequencing only; connection decisions are Tier 2's
// (Vigila.Transition.Connection)
// ---------------------------------------------------------------------------

// ---------------------------------------------------------------------------
// Issuing effects
// ---------------------------------------------------------------------------

/// Allocates a correlation id and records what it is for.
///
/// Sequential rather than random: the engine is pure, a GUID would need a
/// source of entropy it deliberately does not have, and a deterministic id
/// makes a test able to name the request it is answering.
let private issue awaiting build state =
    let correlationId = $"c%d{state.NextCorrelation}"

    { state with
        Outbox = state.Outbox @ [ build correlationId ]
        Awaiting = Map.add correlationId awaiting state.Awaiting
        NextCorrelation = state.NextCorrelation + 1 }

let private issueStorageGet key awaiting state =
    issue awaiting (fun id -> Storage(id, StorageGet key)) state

let private issueHttp (probe: HttpEffect) awaiting state =
    issue awaiting (fun id -> Http { probe with CorrelationId = id }) state

/// The settings the setup form currently describes, or why it is not valid.
let private settingsFromSetup state =
    match RepositoryId.create state.SetupRepository with
    | Error refusal -> Error refusal
    | Ok repository ->
        match BranchName.create state.SetupBranch with
        | Error refusal -> Error refusal
        | Ok branch -> Ok { Repository = repository; Branch = branch }

/// Starts validation: prove the repository reads before anything else
/// (VIG-SEC-007 step 4, VIG-SEC-008). The transition is Tier 2's; this issues
/// the probe it calls for.
let private beginValidationOf settings state =
    { state with Connection = Machine.beginValidation settings state.Connection }
    |> issueHttp (readProbe settings) ProbingRepositoryRead

let private refuse reason state =
    { state with Connection = Machine.refuse reason state.Connection }

/// Reads `permissions.push` from a repository response.
///
/// Absent or unreadable means "no write capability" rather than "assume yes":
/// VIG-SEC-009 forbids inferring write access from a successful read.
let private canPush (body: string) =
    try
        use parsed = JsonDocument.Parse body

        match parsed.RootElement.TryGetProperty "permissions" with
        | true, permissions ->
            match permissions.TryGetProperty "push" with
            | true, push -> push.ValueKind = JsonValueKind.True
            | _ -> false
        | _ -> false
    with _ ->
        false

/// Applies a command.
///
/// `Capture` defers the one rule it needs to `Title.create`, which is Tier 1.
/// The engine does not re-implement "a title is required" — if it did, the same
/// rule would exist twice and could disagree with itself.
let apply command state =
    match command with
    | Ignored -> state
    | EditDraft value -> { state with Draft = value; Error = "" }
    | Capture ->
        match Title.create state.Draft with
        | Error message -> { state with Error = message }
        | Ok title ->
            let item = Item.create clock ids localUser CreatedVia.UI title

            { state with
                Items = item :: state.Items
                Draft = ""
                Error = "" }

    // -- setup form ---------------------------------------------------------
    | EditSetupRepository value -> { state with SetupRepository = value; SetupError = "" }
    | EditSetupBranch value -> { state with SetupBranch = value; SetupError = "" }
    | SetupTokenEntered entered -> { state with SetupTokenEntered = entered; SetupError = "" }

    // -- VIG-SEC-007 step 1: read stored configuration -----------------------
    | Restore ->
        state
        |> issueStorageGet Keys.Repository RestoringRepository
        |> issueStorageGet Keys.Branch RestoringBranch
        |> issueStorageGet Keys.TokenPresent RestoringTokenPresence

    | StorageValue(correlationId, value) ->
        match Map.tryFind correlationId state.Awaiting with
        | None -> state
        | Some awaiting ->
            let state = { state with Awaiting = Map.remove correlationId state.Awaiting }

            let restored =
                match awaiting with
                | RestoringRepository -> { state with SetupRepository = defaultArg value "" }
                | RestoringBranch ->
                    { state with
                        SetupBranch =
                            match value with
                            | Some branch when branch <> "" -> branch
                            | _ -> BranchName.Default }
                | RestoringTokenPresence ->
                    { state with
                        SetupTokenEntered = value = Some "yes"
                        Connection =
                            { state.Connection with
                                HasToken = value = Some "yes" } }
                | ProbingRepositoryRead
                | ProbingBranchExists
                | AcknowledgingWrite -> state

            // Only a restore can complete the startup sequence. A write
            // acknowledgement must not re-enter it: doing so restarted
            // validation on every save and left the connection stuck
            // "Checking…" forever.
            let wasRestore =
                match awaiting with
                | RestoringRepository
                | RestoringBranch
                | RestoringTokenPresence -> true
                | ProbingRepositoryRead
                | ProbingBranchExists
                | AcknowledgingWrite -> false

            let stillRestoring =
                restored.Awaiting
                |> Map.exists (fun _ a ->
                    a = RestoringRepository || a = RestoringBranch || a = RestoringTokenPresence)

            // VIG-SEC-007 step 3, and VIG-SEC-008: what was stored is attempted,
            // never assumed.
            if not wasRestore || stillRestoring then
                restored
            elif not restored.Connection.HasToken then
                restored
            else
                match settingsFromSetup restored with
                | Error _ -> restored
                | Ok settings -> beginValidationOf settings restored

    // -- VIG-SEC-007 step 3: connect -----------------------------------------
    | Connect ->
        if not state.SetupTokenEntered then
            { state with SetupError = describeConnectionRefusal TokenMissing }
        else
            match settingsFromSetup state with
            | Error refusal -> { state with SetupError = describeRefusal refusal }
            | Ok settings ->
                { state with
                    SetupError = ""
                    Connection = Machine.tokenSupplied state.Connection }
                |> beginValidationOf settings

    | Disconnect ->
        // VIG-SEC-006: clearing the token must not delete repository data, so
        // only the credential and the connection state are dropped. The
        // repository and branch stay, because re-entering them is friction with
        // no security benefit.
        { state with
            Connection = Machine.disconnect state.Connection
            SetupTokenEntered = false
            SetupError = ""
            Items = [] }
        |> issue AcknowledgingWrite (fun id -> Storage(id, StorageRemove Keys.TokenPresent))

    | HttpOutcome(correlationId, outcome) ->
        match Map.tryFind correlationId state.Awaiting with
        | None -> state
        | Some awaiting ->
            let state = { state with Awaiting = Map.remove correlationId state.Awaiting }

            match awaiting, outcome with
            | (ProbingRepositoryRead | ProbingBranchExists), Unreachable
            | (ProbingRepositoryRead | ProbingBranchExists), Unknown ->
                (match Machine.interpretUnobservedProbe with
                 | Reject reason -> refuse reason state
                 | _ -> state)

            | ProbingRepositoryRead, Responded(status, body) ->
                match Machine.interpretReadProbe status (canPush body) with
                | Reject reason -> refuse reason state
                | Establish -> state
                | ProveBranch ->
                    match state.Connection.Settings with
                    | None -> refuse RepositoryNotFound state
                    | Some settings ->
                        { state with Connection = Machine.provingWrite state.Connection }
                        |> issueHttp (branchProbe settings) ProbingBranchExists

            | ProbingBranchExists, Responded(status, _) ->
                match Machine.interpretBranchProbe status with
                | Reject reason -> refuse reason state
                | ProveBranch -> state
                | Establish ->
                    // Every capability VIG-SEC-009 names for this slice is now
                    // proved, so the configuration is worth persisting
                    // (VIG-SEC-002). The token is not written here: the kernel
                    // already holds it.
                    let settings = state.Connection.Settings

                    let persisted =
                        match settings with
                        | None -> state
                        | Some s ->
                            state
                            |> issue AcknowledgingWrite (fun id ->
                                Storage(id, StorageSet(Keys.Repository, RepositoryId.value s.Repository)))
                            |> issue AcknowledgingWrite (fun id ->
                                Storage(id, StorageSet(Keys.Branch, BranchName.value s.Branch)))

                    { persisted with
                        Connection = Machine.establish persisted.Connection
                        SetupError = "" }

            | (RestoringRepository | RestoringBranch | RestoringTokenPresence | AcknowledgingWrite), _ ->
                state
