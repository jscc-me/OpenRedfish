# ADR-0001: IR-first engineering with JSON Schema 2020-12

- **Status:** Accepted
- **Date:** 2026-11-22
- **Deciders:** OpenRedfish maintainers (pending HITL Gate 0 sign-off)

## Context

OpenRedfish must serve a PowerShell module today and a Windows Admin Center
extension (aMode and vMode) tomorrow, with plausible future ports to Go, Python,
Rust and TypeScript/Angular. Redfish and Swordfish semantics live in DMTF/SINA
schemas, but vendor divergence is where client implementations usually rot: a
retry rule, a URI remap or a type coercion gets hardcoded in one language's HTTP
layer and is silently missing from every other surface.

We also govern models with humans who do not read C#: the domain model, the
operation contracts, the vendor quirks and the behavioural expectations must be
reviewable as data.

## Decision

1. `spec/ir/*.ir.yaml` is the single source of truth for resources, operations,
   quirks and BDD scenarios.
2. Each IR document is validated against a JSON Schema 2020-12 document in
   `spec/schemas/`, with shared definitions factored into `common.schema.json`.
3. Validation is implemented once, as `tools/OpenRedfish.IrValidator`, and is
   invoked by `build/Validate-IR.ps1`, the xUnit Tier 1 gate and CI.
4. JSON Schema alone is not sufficient: cross-document rules (referential
   integrity, approved PowerShell verbs, mutating/supports-should-process
   agreement, tier discipline) are enforced by the validator.
5. No C#, PowerShell or TypeScript type may be authored before its IR entry
   exists and validates.

## Consequences

**Positive**

- One reviewable contract drives C#, PowerShell, and future ports.
- Vendor divergence is additive data, not scattered conditionals.
- Generated code can be diffed against the IR in review.
- Behavioural scenarios are language-neutral, so xUnit and Pester execute the
  same expectations.

**Negative / costs**

- Two-step contribution flow: IR change, then implementation.
- The validator is a project of its own and must be maintained.
- Schema evolution needs versioning discipline (`ir_version`).

## Enforcement

- Tier 1 fails if the IR does not validate (`build/Invoke-Tier1.ps1`).
- A pull request that adds a cmdlet or DTO without an IR entry is rejected in
  review; the checklist lives in `CONTRIBUTING` when that file lands in Phase 1.
- `quirks.ir.yaml` is the only permitted home for vendor-specific branches.

## Alternatives considered

- **C# attributes as the source of truth.** Rejected: unreadable to non-.NET
  ports and impossible for WAC TypeScript generation without a C# parser.
- **OpenAPI as the source of truth.** Rejected: Redfish is not an OpenAPI service;
  actions, OEM payloads, ETag concurrency and 202 task monitors fit poorly.
- **Hand-written per-language models.** Rejected: divergence is guaranteed.
