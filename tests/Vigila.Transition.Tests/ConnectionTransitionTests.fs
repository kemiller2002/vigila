/// Tier 2 connection transitions and probe interpretation (WI-0025).
/// Written from VIG-SEC-007, VIG-SEC-009 and VIG-SEC-012, not from the code.
module Vigila.ConnectionTransitionTests

open Xunit
open Vigila.Transition.Connection

let private settings =
    match RepositoryId.create "owner/name", BranchName.create "main" with
    | Ok repository, Ok branch -> { Repository = repository; Branch = branch }
    | _ -> failwith "fixture settings are invalid"

[<Theory>]
[<InlineData(401, "Unauthorized")>]
[<InlineData(403, "Forbidden")>]
[<InlineData(404, "RepositoryNotFound")>]
[<InlineData(500, "RepositoryUnavailable")>]
let ``a failing repository probe is refused with its own reason`` (status: int, code: string) =
    match interpretReadProbe status true with
    | Reject reason -> Assert.Equal(code, refusalCode reason)
    | other -> failwith $"expected a refusal, got %A{other}"

[<Fact>]
let ``a readable repository without push access is refused, not assumed writable`` () =
    Assert.Equal(Reject WriteAccessMissing, interpretReadProbe 200 false)

[<Fact>]
let ``a readable and writable repository moves on to the branch`` () =
    Assert.Equal(ProveBranch, interpretReadProbe 200 true)

[<Fact>]
let ``a missing branch is BranchUnavailable and an existing one establishes`` () =
    Assert.Equal(Reject BranchUnavailable, interpretBranchProbe 404)
    Assert.Equal(Establish, interpretBranchProbe 200)

[<Fact>]
let ``an unobserved probe never establishes a connection`` () =
    Assert.Equal(Reject RepositoryUnavailable, interpretUnobservedProbe)

[<Fact>]
let ``the connection walks unconfigured to connected and back without keeping the token`` () =
    let validating = disconnected |> tokenSupplied |> beginValidation settings
    Assert.Equal(Validating ProvingRead, validating.Status)
    Assert.True validating.HasToken
    let proving = provingWrite validating
    Assert.Equal(Validating ProvingWrite, proving.Status)
    let live = establish proving
    Assert.Equal(Connected, live.Status)
    Assert.False(needsSetup live)
    let dropped = disconnect live
    Assert.Equal(Unconfigured, dropped.Status)
    Assert.False dropped.HasToken
    Assert.Equal(live.Settings, dropped.Settings)

[<Fact>]
let ``a refusal leaves the connection needing setup`` () =
    let refused = disconnected |> beginValidation settings |> refuse Forbidden
    Assert.Equal(Refused Forbidden, refused.Status)
    Assert.True(needsSetup refused)
