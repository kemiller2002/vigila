/// Tier 3 - what the browser is allowed to see.
///
/// A pure function of the engine state (`Dispatch.State`) to the flat view
/// Limen's `ViewState` admits. It decides nothing about legality.
module Vigila.Application.Projection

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

// ---------------------------------------------------------------------------
// Projection - what the browser is allowed to see
// ---------------------------------------------------------------------------

/// Whether capture would currently be refused.
///
/// Projected explicitly rather than left for the DOM to infer from the draft,
/// because "is this legal" is an engine decision (VIG-GOV-013).
let captureDisabled state = Title.create state.Draft |> Result.isError

/// The name the browser sees for a kind.
///
/// Kept separate from the case names so renaming a case cannot silently change
/// the wire contract — the same rule `GitHubStore.codeOf` follows.
let private kindName =
    function
    | Task -> "Task"
    | FollowUp -> "Follow-up"
    | ItemKind.Waiting -> "Waiting"

let private statusName =
    function
    | Open -> "Open"
    | ItemStatus.Waiting -> "Waiting"
    | Deferred -> "Deferred"
    | Completed -> "Completed"
    | ItemStatus.Cancelled -> "Cancelled"

/// What one view key may hold.
///
/// Limen's `ViewState` admits primitives and flat item arrays only. That is
/// modelled here as a closed set rather than left for a serializer to infer
/// from whatever shape the projection happened to have: the wire contract is
/// decided in this file, by these types, and the compiler checks that every
/// case is rendered.
type ViewPrimitive =
    | Text of string
    | Flag of bool
    | Count of int

type ViewValue =
    | Value of ViewPrimitive
    | Rows of (string * ViewPrimitive) list list

/// The fields each row of `items` carries.
let private itemRow item =
    [ "id", Text(ItemId.display item.Id)
      "title", Text(Title.value item.Title)
      "kind", Text(kindName item.Kind)
      "status", Text(statusName item.Status) ]

/// Builds the view.
///
/// Deliberately shallow: notes, history and dates stay in the engine until a
/// view needs them. The keys here are the whole vocabulary the HTML may bind
/// to, and `Vigila.Application.Tests` asserts the two agree.
let project state : (string * ViewValue) list =
    let connection = state.Connection

    let statusText =
        match connection.Status with
        | Unconfigured -> ""
        | Validating ProvingRead -> "Checking the repository…"
        | Validating ProvingWrite -> "Checking the branch…"
        | Connected -> "Connected"
        | Refused reason -> describeConnectionRefusal reason

    // The setup error is whatever the user most recently needs to fix: a
    // refused configuration value, or a refused connection. They cannot both
    // be current, because editing a field clears the first and a new attempt
    // replaces the second.
    let setupError =
        if state.SetupError <> "" then
            state.SetupError
        else
            match connection.Status with
            | Refused reason -> describeConnectionRefusal reason
            | _ -> ""

    let validating =
        match connection.Status with
        | Validating _ -> true
        | _ -> false


    let operationalFaultTitle, operationalFaultMessage, operationalFaultSeverity, operationalFaultReference =
        match state.OperationalFault with
        | Some fault ->
            let severity =
                match fault.Severity with
                | FaultSeverity.Diagnostic -> "diagnostic"
                | FaultSeverity.Warning -> "warning"
                | FaultSeverity.Error -> "error"
                | FaultSeverity.Critical -> "critical"

            fault.Title, fault.Message, severity, fault.Reference
        | None -> "", "", "", ""

    [ "draft", Value(Text state.Draft)
      "operationalFaultTitle", Value(Text operationalFaultTitle)
      "operationalFaultMessage", Value(Text operationalFaultMessage)
      "operationalFaultSeverity", Value(Text operationalFaultSeverity)
      "operationalFaultReference", Value(Text operationalFaultReference)
      "hasOperationalFault", Value(Flag state.OperationalFault.IsSome)
      "error", Value(Text state.Error)
      "hasError", Value(Flag(state.Error <> ""))
      "captureDisabled", Value(Flag(captureDisabled state))
      "itemCount", Value(Count(List.length state.Items))
      "isEmpty", Value(Flag(List.isEmpty state.Items))
      "hasItems", Value(Flag(not (List.isEmpty state.Items)))
      "items", Rows(state.Items |> List.map itemRow)

      // -- connection -------------------------------------------------------
      "setupRepository", Value(Text state.SetupRepository)
      "setupBranch", Value(Text state.SetupBranch)
      "connectionStatus", Value(Text statusText)
      "connectionCode",
      Value(
          Text(
              match connection.Status with
              | Refused reason -> refusalCode reason
              | _ -> ""
          )
      )
      "setupError", Value(Text setupError)
      "hasSetupError", Value(Flag(setupError <> ""))
      "isValidating", Value(Flag validating)
      "connectDisabled", Value(Flag(validating || not state.SetupTokenEntered))
      "needsSetup", Value(Flag(needsSetup connection))
      "isConnected", Value(Flag(connection.Status = Connected))
      "hasToken", Value(Flag connection.HasToken) ]
