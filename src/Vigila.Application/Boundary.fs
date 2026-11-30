/// Tier 3 - the Limen JSON boundary.
///
/// Reads a browser-to-engine message, runs one engine step, and writes the
/// engine-to-browser response. Unexpected operational failure is classified
/// once here, with Aegis; expected domain refusals stay typed outcomes.
module Vigila.Application.Boundary

open System
open System.Text
open System.Text.Json
open Aegis
open Vigila.Semantic.Identifiers
open Vigila.Semantic.Time
open Vigila.Semantic.Actors
open Vigila.Semantic.Items
open Vigila.Semantic.Item
open Vigila.Transition.Connection
module Machine = Vigila.Transition.Connection
open Vigila.Application.Effects
open Vigila.Application.Connection
open Vigila.Application.Dispatch
open Vigila.Application.Projection

/// Unexpected operational failure is classified once at the outer Limen/JSON
/// boundary. Expected domain refusals remain ordinary typed outcomes and never
/// become Aegis faults.
let private aegis =
    let configured = Aegis.configure "Vigila" None [ Sinks.standardError ]

    match Bootstrap.validate None configured with
    | Ok valid -> valid
    | Result.Error problems ->
        invalidOp $"Invalid Vigila Aegis configuration: %A{problems}"

let private classifyBoundaryFailure scope (ex: exn) =
    let code, category, userMessage =
        match ex with
        | :? JsonException ->
            FaultCode "VIGILA.BOUNDARY.MESSAGE_INVALID",
            DataFailure,
            "Vigila could not process an application message. The rest of the application is still available."
        | _ ->
            FaultCode "VIGILA.BOUNDARY.UNEXPECTED",
            IntegrationFailure,
            "Vigila encountered an unexpected operational problem. Your current application state was kept."

    Aegis.faultOf
        aegis
        scope
        code
        category
        FaultSeverity.Error
        OperationOnly
        Transient
        Continue
        userMessage
        ex

// ---------------------------------------------------------------------------
// The JSON boundary
// ---------------------------------------------------------------------------

/// Reads one browser-to-engine message and returns the command it implies.
///
/// `LocationChanged` is understood and carries no command: Vigila has no
/// routing, so a location change is not a domain fact. It becomes `Ignored`
/// rather than an error, because an unrecognised message is the kernel's
/// business and not a domain failure.
let private readCommand (json: string) =
    // Named `parsed`, not `document`: Limen's boundary check matches the
    // identifier textually, and `document` is a browser global.
    use parsed = JsonDocument.Parse json
    let root = parsed.RootElement

    let kind =
        match root.TryGetProperty "kind" with
        | true, k when k.ValueKind = JsonValueKind.String -> k.GetString()
        | _ -> null

    match kind with
    | "Event" ->
        match root.TryGetProperty "event" with
        | true, e ->
            let name =
                match e.TryGetProperty "name" with
                | true, n when n.ValueKind = JsonValueKind.String ->
                    match n.GetString() with
                    | NonNull text -> text
                    | Null -> ""
                | _ -> ""

            let value =
                match e.TryGetProperty "value" with
                | true, v when v.ValueKind = JsonValueKind.String ->
                    match v.GetString() with
                    | NonNull text -> Some text
                    | Null -> None
                | _ -> None

            eventToCommand name value
        | _ -> Ignored

    // VIG-SEC-007 step 1: startup begins by reading stored configuration.
    | "Initialize" -> Restore

    | "EffectResult" ->
        match root.TryGetProperty "result" with
        | true, result ->
            let correlationId =
                match result.TryGetProperty "correlationId" with
                | true, c when c.ValueKind = JsonValueKind.String ->
                    match c.GetString() with
                    | NonNull text -> text
                    | Null -> ""
                | _ -> ""

            let resultKind =
                match result.TryGetProperty "kind" with
                | true, k when k.ValueKind = JsonValueKind.String -> k.GetString()
                | _ -> null

            let outcome =
                match result.TryGetProperty "outcome" with
                | true, o -> Some o
                | _ -> None

            let outcomeKind (o: JsonElement) =
                match o.TryGetProperty "kind" with
                | true, k when k.ValueKind = JsonValueKind.String -> k.GetString()
                | _ -> null

            match resultKind, outcome with
            | "StorageResult", Some o ->
                match outcomeKind o with
                | "Success" ->
                    let value =
                        match o.TryGetProperty "value" with
                        | true, v when v.ValueKind = JsonValueKind.String ->
                            match v.GetString() with
                            | NonNull text -> Some text
                            | Null -> None
                        | _ -> None

                    StorageValue(correlationId, value)
                // A storage failure is indistinguishable from "nothing stored"
                // for this purpose: either way there is no configuration to
                // restore, and VIG-SEC-007 step 2 sends the user to setup.
                | _ -> StorageValue(correlationId, None)

            | "HttpResult", Some o ->
                match outcomeKind o with
                | "Success" ->
                    let status =
                        match o.TryGetProperty "status" with
                        | true, st when st.ValueKind = JsonValueKind.Number -> st.GetInt32()
                        | _ -> 0

                    let body =
                        match o.TryGetProperty "body" with
                        | true, b when b.ValueKind = JsonValueKind.String ->
                            match b.GetString() with
                            | NonNull text -> text
                            | Null -> ""
                        | true, b -> b.GetRawText()
                        | _ -> ""

                    HttpOutcome(correlationId, Responded(status, body))
                // Limen reports a dispatched-but-unobserved request as its own
                // case, and VIG-UI-014 forbids calling that either outcome.
                | "OutcomeUnknown" -> HttpOutcome(correlationId, Unknown)
                | _ -> HttpOutcome(correlationId, Unreachable)

            | _ -> Ignored
        | _ -> Ignored

    | _ -> Ignored

/// Writes one primitive under a name.
///
/// Exhaustive by construction: adding a case to `ViewPrimitive` fails to
/// compile until it is given a rendering here.
let private writePrimitive (w: Utf8JsonWriter) (name: string) value =
    match value with
    | Text text -> w.WriteString(name, text)
    | Flag flag -> w.WriteBoolean(name, flag)
    | Count number -> w.WriteNumber(name, number)

let private writeViewValue (w: Utf8JsonWriter) (name: string) value =
    match value with
    | Value primitive -> writePrimitive w name primitive
    | Rows rows ->
        w.WriteStartArray name

        for row in rows do
            w.WriteStartObject()

            for field, primitive in row do
                writePrimitive w field primitive

            w.WriteEndObject()

        w.WriteEndArray()

let private methodName =
    function
    | Get -> "GET"
    | Put -> "PUT"
    | Post -> "POST"
    | Patch -> "PATCH"
    | Delete -> "DELETE"

let private writeEffect (w: Utf8JsonWriter) effect =
    w.WriteStartObject()

    match effect with
    | Http http ->
        w.WriteString("kind", "Http")
        w.WriteString("correlationId", http.CorrelationId)
        w.WriteString("method", methodName http.Method)
        w.WriteString("url", http.Url)

        match http.Headers with
        | [] -> ()
        | headers ->
            w.WriteStartObject "headers"

            for name, value in headers do
                w.WriteString(name, value)

            w.WriteEndObject()

        match http.Body with
        | Some body -> w.WriteString("body", body)
        | None -> ()

        w.WriteNumber("timeoutMs", http.TimeoutMs)
    | Storage(correlationId, operation) ->
        w.WriteString("kind", "Storage")
        w.WriteString("correlationId", correlationId)

        match operation with
        | StorageGet key ->
            w.WriteString("operation", "get")
            w.WriteString("key", key)
        | StorageSet(key, value) ->
            w.WriteString("operation", "set")
            w.WriteString("key", key)
            w.WriteString("value", value)
        | StorageRemove key ->
            w.WriteString("operation", "remove")
            w.WriteString("key", key)
    | Clipboard(correlationId, text) ->
        w.WriteString("kind", "Clipboard")
        w.WriteString("correlationId", correlationId)
        w.WriteString("operation", "writeText")
        w.WriteString("text", text)
    | Navigation(correlationId, operation) ->
        w.WriteString("kind", "Navigation")
        w.WriteString("correlationId", correlationId)

        match operation with
        | NavigatePush url ->
            w.WriteString("operation", "push")
            w.WriteString("url", url)
        | NavigateReplace url ->
            w.WriteString("operation", "replace")
            w.WriteString("url", url)
        | NavigateBack -> w.WriteString("operation", "back")
        | NavigateForward -> w.WriteString("operation", "forward")

    w.WriteEndObject()

/// Serialises the engine-to-browser message.
///
/// Written by hand rather than reflected over an anonymous record. That is the
/// Host Contract rule in `.sde/architecture/BOUNDARY-PRESERVATION.md`, and it
/// is not merely doctrine here: `JsonSerializer.Serialize` needs reflection,
/// which a trimmed WebAssembly publish disables, so the reflected version threw
/// `JsonSerializerIsReflectionDisabled` on the first dispatch and the page never
/// rendered. Every mechanical check was green while it did.
///
/// `effects` and `cancellations` are always present and currently always empty.
/// Emitting them rather than omitting them keeps the wire shape stable for the
/// kernel, which reads all three keys.
let private writeResponse state =
    use stream = new IO.MemoryStream()

    (use writer = new Utf8JsonWriter(stream)

     writer.WriteStartObject()

     writer.WriteStartObject "view"

     for key, value in project state do
         writeViewValue writer key value

     writer.WriteEndObject()

     writer.WriteStartArray "effects"

     for effect in state.Outbox do
         writeEffect writer effect

     writer.WriteEndArray()

     writer.WriteStartArray "cancellations"

     // Nothing is cancelled yet; the key is emitted because the kernel reads
     // all three and a stable wire shape is cheaper than a conditional one.
     for correlationId in ([]: string list) do
         writer.WriteStringValue correlationId

     writer.WriteEndArray()

     writer.WriteEndObject())

    Encoding.UTF8.GetString(stream.ToArray())

/// The engine's entire surface: JSON in, JSON out.
///
/// State is threaded by the caller rather than held here, so the function stays
/// pure and testable without a browser or a WASM host.
let step (state: State) (messageJson: string) =
    // The outbox is cleared before the command runs, so a step emits exactly
    // the effects that step decided on. Carrying yesterday's effects forward
    // would re-issue a request the kernel has already performed.
    let next = apply (readCommand messageJson) { state with Outbox = [] }
    next, writeResponse next

/// Mutable entry point for the WASM shim, which cannot thread state itself.
///
/// The shim holds no state and makes no decision; it forwards a string. The
/// engine owns the state, which is what Limen requires of the authority side.
let mutable private current = initial

let handle (messageJson: string) =
    let scope = Ports.scopeFor aegis "Vigila.Application.Boundary.handle" Map.empty
    let cleared = { current with OperationalFault = None }

    match Aegis.capture aegis scope classifyBoundaryFailure (fun () -> step cleared messageJson) with
    | Ok(next, response) ->
        current <- next
        response
    | Result.Error fault ->
        let presentation = Presentation.present "Vigila could not complete that operation" fault
        let failed =
            { current with
                OperationalFault = Some presentation
                Outbox = [] }

        current <- failed
        writeResponse failed

/// Test seam: resets the module-level state so a test starts from a known
/// point. Not part of the browser contract.
let reset () = current <- initial
