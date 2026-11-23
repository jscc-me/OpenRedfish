# ADR-0003: Phase-scoped quirk triggers and explicit operation dispatch

- **Status:** Accepted
- **Date:** 2026-11-22
- **Deciders:** OpenRedfish maintainers (Phase 0 review follow-up)

## Context

The Phase 0 contracts were reviewed adversarially before Phase 1 authoring. The
review found that the first quirks schema could not express request-side rules
(so `remap_uri` and `inject_header` were unusable), that the stale-ETag quirk's
actual recovery step existed only in prose, that `Disconnect-Redfish -WhatIf`
would leak a BMC session, and that two of the nine MVP cmdlets
(`Get-RedfishSystem` list-or-get, `Invoke-RedfishRequest` dispatch) were not
representable at all.

## Decisions

### 1. A trigger names the exchange phase it observes

`trigger.phase` is required and is either `request` or `response`. Status codes,
message ids and payload shape are response-only; request triggers select on URI
and request header. `remap_uri` and `inject_header` must use `request`; the
other two actions must use `response`. The middleware therefore never has to
infer direction from the action.

Payload-shape conditions moved into `trigger.payload { json_path, observed_type }`,
which answers the coercion question without a special case: a coercion is a
response-side trigger whose selector is the observed wire type. `coerce.json_path`
must equal `trigger.payload.json_path` (validator rule IR330).

### 2. Behaviours that the action needs are part of the contract

`retry_backoff` gained `refresh_etag` (required to be a 412 response trigger) and
`reauth_on_401` (required to be a 401 response trigger). Phase 2 no longer has to
special-case 412 in C#.

### 3. Teardown is never suppressible

`teardown: true` marks cleanup operations. Such an operation must be a DELETE,
must have `session_effect: destroys`, and must **not** support ShouldProcess:
`-WhatIf` on `Disconnect-Redfish` would skip the session DELETE and violate the
zero-orphaned-session invariant. Session teardown also runs from `Dispose()`, which
is idempotent.

### 4. List-or-get, placeholder binding and dispatch are data

- `list_uri_template` + an optional selector parameter expresses
  `Get-RedfishSystem` returning one system or the collection.
- `path_params [{placeholder, from, extract}]` binds every `{placeholder}` to an
  input parameter (and optionally to a property of an object parameter such as
  `Session.Id`). The validator rejects undeclared, duplicated or unused placeholders.
- `dispatch {method_param, uri_param, ...}` expresses `Invoke-RedfishRequest`,
  whose verb and URI are runtime arguments; `should_process_when: mutating_method`
  keeps `-WhatIf` meaningful for writes only.

### 5. Security and version metadata are explicit

Fields gained `sensitive: true` (required for write-only secrets such as
`Session.Password`); fields may not project out of `Oem` (IR328), which stays the
single preservation path. All IR documents must share one `ir_version` (IR329).

### 6. Validator hardening

- Only failing subschemas are traversed, so passing `anyOf`/`oneOf` branches cannot
  emit phantom errors.
- A broken schema file is reported on its own line instead of taking down the set.
- `Cli.Run` accepts explicit `TextWriter`s; tests no longer mutate `Console`.
- Unknown 2020-12 keywords (`definitions`, `dependencies`) are rejected.
- Non-finite numbers are document errors, not runtime crashes.
- Semantic rules no longer cascade when their target document failed validation.

## Consequences

- **Positive:** every MVP cmdlet is expressible; vendor rules carry their own
  recovery semantics; the middleware is direction-explicit; the invariant that
  matters most (no leaked sessions) is enforced by schema and rules.
- **Negative:** the IR is more verbose (phase, path_params, teardown, dispatch).
  This is deliberate: those are exactly the facts a generator or a reviewer
  cannot safely infer.
- **Compatibility:** `ir_version` moved from 0.1.0 to 0.2.0. No implementation
  consumed 0.1.0, so no migration is required.
