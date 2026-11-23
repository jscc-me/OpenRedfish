# OpenRedfish — Agent State

- **Last updated:** 2026-11-22
- **Current phase:** Phase 1 complete — awaiting **HITL Gate 1** approval
- **Contract version:** IR `0.2.0` (Phase 0 shipped 0.1.0; no implementation consumed it)
- **Next action:** on approval, start Phase 2 (`OpenRedfish.Core`: transport, session
  lifecycle, quirk middleware, task monitor, DTO generation) and stop before Phase 3.

## Phase status

| Phase | Scope | Status |
| --- | --- | --- |
| 0 | Workspace, IR schemas, emulator harness | Complete (Gate 0 approved 2026-11-22) |
| 1 | MVP IR authoring | Complete — awaiting Gate 1 |
| 2 | `OpenRedfish.Core` | Not started |
| 3 | `OpenRedfish.PowerShell` | Not started |
| 4 | Chaos, Swordfish/PDU/CDU, WAC contract | Not started |

## Gate 0 review outcome

An independent adversarial review was run before freezing. It returned **sound
with fixes** (1 blocker, 8 major) and every finding was triaged:

| Finding | Resolution |
| --- | --- |
| Trigger could not express request-side rules (remap/inject dead) | `trigger.phase` required; request/response selector sets enforced (ADR-0003 §1) |
| Stale-ETag recovery existed only in prose | `refresh_etag` on `retry_backoff`, constrained to 412 |
| `Disconnect-Redfish -WhatIf` would leak a session | `teardown: true`; no ShouldProcess, deletes in Dispose (ADR-0003 §3) |
| No rule enforced the `-Session` invariant | `is_session` marker + IR321 (exactly one per non-creating op) |
| List-vs-get unrepresentable | `list_uri_template` + optional selector + IR332 |
| `Invoke-RedfishRequest` unrepresentable | `dispatch` + `should_process_when: mutating_method` (ADR-0003 §4) |
| Placeholders unbound, query params unexpressible | `path_params` + `query_params` + IR324 |
| Error walker leaked phantom errors from passing branches | traverse failing subschemas only; verified with a bogus-key probe |
| Tier 1 suite too thin | 20 tests, 15 rule-family cases (was 5 tests) |
| Tests mutated process-global Console | `Cli.Run(args, TextWriter, TextWriter)`; no global state |
| Linter accepted ignored draft-07 keywords | `definitions`/`dependencies` now rejected |
| One bad schema killed the set | per-file schema load with IR001 |
| Exit-code contract not closed | catch-all at the CLI boundary → 2; non-finite numbers rejected |
| Cascading false positives | cross-file rules suppressed when the target kind is invalid |
| POST op listed a quirk that excludes POST | IR325 + removed from `connect-session` |
| Tier 1 could silently make network calls | `when.kind: replay` is mandatory at tier 1 |
| Tier 3 scenario targeted a non-existent system | retargeted to `System-1`, verified live |
| `/redfish/v1` is 308 not 200 | healthcheck targets `/redfish/v1/`; criterion restated |
| Scenario paths could not assert `@odata`/OEM keys | `jsonQueryPath` allows `@` and `-` |
| `--json --output` corrupted stdout | progress → stderr; JSON honours `--quiet` |

## Verification evidence (2026-11-22, workstation `aquak`)

### Tier 1 — final

```text
dotnet build OpenRedfish.sln -c Release     -> 0 Warning(s), 0 Error(s)
                                               Core -> net8.0 AND net10.0
Validate-IR (strict)                        -> 4/4 PASS, 0 errors, 0 warnings
                                               resources=10 operations=9 quirks=4 scenarios=8
xUnit (xunit.v3 / MTP)                      -> 20 passed, 0 failed
```

The suite now proves rejection, not only acceptance: `preserve_oem: false`,
duplicate `json_path`, OEM projection, unapproved verb, unknown output resource,
unknown quirk, unknown operation reference, missing fixture, mismatched
`ir_version`, missing session parameter, missing teardown pairing, missing
zero-leak assertion, duplicate YAML key, multi-document YAML and non-finite
numbers each fail with the expected rule id.

### Tier 2 — emulator probe (native fallback; Docker unavailable, BLK-001)

```text
GET   /redfish/v1/Systems/System-1    200
GET   /redfish/v1/Systems             200  (Members@odata.count=7)
PATCH /redfish/v1/Systems/System-1    200
GET   /redfish/v1/SessionService      200
GET   /redfish/v1/SessionService/Sessions  404  -> overlay needed (BLK-002)
GET   /redfish/v1/Storage             404  -> Swordfish overlay needed
```

The pinned-commit fetch used by the Dockerfile was replayed natively
(`fetch_exit=0`, HEAD `5f51d8ac…`, `emulator.py` present).

## What Phase 1 authored

- `spec/ir/resources.ir.yaml` — 10 resources pinned to current DMTF/Swordfish
  versions (ServiceRoot 1.22.0, Session 1.9.0, ComputerSystem 1.29.0, Chassis
  1.29.0, Manager 1.25.0, Storage 1.23.0, Volume 1.11.0, SessionService 1.2.0,
  TaskService 1.3.0, Task 1.7.4). Nested objects are projected as typed leaf
  fields; OEM is preserved wholesale and never projected.
- `spec/ir/operations.ir.yaml` — all nine MVP cmdlets with dispatch, listing,
  placeholder binding, ETag and 202 semantics.
- `spec/ir/quirks.ir.yaml` — 4 phase-scoped quirks: transient 429/503 backoff,
  412 ETag refresh, stringly-typed capacity coercion, 401 token refresh.
- `spec/ir/scenarios.ir.yaml` — 8 scenarios across tiers 1–3.
- Fixtures: sanitized `service-root.json` and `computer-system.json`.
- ADR-0003 documenting the trigger/dispatch revision.
- `build/Test-Bmc.ps1` + `docs/manual-bmc-validation.md`: a read-only real-BMC
  contract probe with an opt-in session-lifetime assertion and sanitized capture.
  Verified against the emulator (anonymous pass; session path correctly fails with
  404 and exits 1). **Not yet exercised against physical hardware.**

## Gate 1 decisions to confirm

1. **`teardown` semantics.** `Disconnect-Redfish` has no `-WhatIf`; cleanup is
   unconditional and also runs from `Dispose()`. The alternative (honouring
   `-WhatIf` and leaking a session) violates invariant 3.
2. **IR 0.2.0 additions** — `phase`, `payload`, `refresh_etag`, `teardown`,
   `list_uri_template`, `path_params`, `dispatch`, `sensitive`, `is_session`.
3. **`Invoke-RedfishRequest` is declared mutating** (it can PATCH/DELETE) with
   `should_process_when: mutating_method`, so GET does not prompt.
4. **Session scenario is Tier 2 with an overlay prerequisite** (BLK-002), because
   the upstream emulator has no conformant Sessions collection.

## Blocked / quarantined

- BLK-001 Docker unavailable: compose path authored and CI-wired; native path
  verified. Does not block Phase 2.
- BLK-002 Emulator lacks Sessions/Storage: overlay planned for Phase 2.

## Next exact step after Gate 1 approval

1. `OpenRedfish.Core`: `IRedfishClientFactory`, `RedfishSession` (sync + async
   disposal, exactly-once DELETE), `SessionAuthHandler`, `QuirkMiddleware`
   driven by `quirks.ir.yaml`, `TaskMonitor`.
2. Generate DTOs from `resources.ir.yaml` with `.Oem`/`.RawJson` preservation.
3. Add the session-auth overlay so Tier 2 can prove login/teardown and zero leaks.
4. Reach the ≥90% coverage and zero-leak exit criteria before Phase 3.

## Environment quirks worth remembering

- **NuGet source:** the machine's global NuGet config has no nuget.org source.
  The repo-level `NuGet.config` adds it, which also supplies the net8.0 pack.
- **pip cache:** `pip install` hangs against the 1.5 GB local cache; every script
  and the Dockerfile uses `--no-cache-dir`.
- **VSTest sandbox:** `dotnet test` fails here with `Win32Exception (5)`; MTP is used.
- **OneDrive:** deleting many scratch directories can block for minutes; `pip-*/`
  is gitignored instead of fought.
- **Emulator prefix:** `SessionService` reports `@odata.id: /rest/v1/...`. The
  overlay must normalize it; the client must not special-case the emulator.
