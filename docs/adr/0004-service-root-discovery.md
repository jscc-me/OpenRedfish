# ADR-0004: Service-root capability discovery

- **Status:** Accepted
- **Date:** 2026-12-06
- **Deciders:** OpenRedfish maintainers

## Context

A Redfish client must answer three questions from `GET /redfish/v1` before it can
do anything useful: which protocol version the target speaks, which protocol
features it supports, and which top-level services this particular implementation
actually exposes. The 0.2.0 contract answered only the first: it modelled six
scalar fields and six hardcoded links, with no capability flags and no way to see
services that the IR does not model.

DMTF ServiceRoot v1.22.0 exposes 40+ top-level service links and a
`ProtocolFeaturesSupported` object (v1.3.0+). Modelling a resource stub for every
service would pollute the IR with empty types forever; ignoring them would hide
real capabilities from the client.

## Decision

**1. Two observed discovery channels.**
- *Service presence* is link presence: a top-level `@odata.id` means the service
  exists; absence means it does not. The client never synthesizes a URI.
- *Protocol features* come from `ProtocolFeaturesSupported`, modelled as 19 typed
  leaves (11 top-level booleans, `ExpandQuery` 5, `DeepOperations` 3).

**2. Typed links for modelled resources, discovered map for the rest.**
ServiceRoot declares typed lazy links for resources the IR models (including
`Links.Sessions` and `Links.ManagerProvidingService`) and
`discovery.preserve_unmodelled_links: true`. The DTO exposes `ServiceLinks`:
every same-origin top-level property whose value is an object with a string
`@odata.id`, including `Registries`, `JsonSchemas`, `EventService` and any future
service. No resource stubs are required.

**3. Capabilities are nullable.**
`null` = not advertised, `false` = explicitly unsupported, `true` = supported.
`IsAdvertised` distinguishes a missing `ProtocolFeaturesSupported` block from an
empty one.

**4. Cross-origin links are quarantined.**
Only same-origin links enter `ServiceLinks`. Cross-origin links go to
`ExternalServiceLinks` and are never followed implicitly; the session token is
attached only to same-origin requests, so a hostile link cannot exfiltrate it.

**5. Tolerance over strictness at the edge.**
Missing `Id`/`Name`/`Vendor`/`RedfishVersion` or malformed capability values do
not throw; the raw document is preserved in `RawJson` and the typed value is
`null`. Only "root is not a JSON object" and transport/status failures are
protocol errors.

## Consequences

**Positive**
- The client can report every service a target actually exposes without
  recompiling when a vendor adds one.
- Capability negotiation (`$expand`, `$select`, `$filter`, deep operations) is
  data-driven and testable.
- No 40-resource stub explosion; the IR stays honest about what it models.

**Negative / costs**
- The discovered map is a runtime contract that must be documented and tested
  (cross-origin exclusion, null-vs-false).
- `ProtocolFeaturesSupported` is version-gated (v1.3.0+); very old services will
  report `IsAdvertised=false`.

## Enforcement

- Tier 1 fixtures assert capabilities, present links, unmodelled links and absent
  links (raw-document assertions).
- Tier 2 asserts the emulator root is tolerated and its `Systems` link resolves.
- The validator rejects a `discovery` block outside ServiceRoot (IR335) and a
  service-root operation that is not a non-mutating GET returning ServiceRoot
  (IR336).
