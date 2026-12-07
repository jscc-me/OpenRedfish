# OpenRedfish — Agent State

- **Last updated:** 2026-12-06
- **Current phase:** Phase 2 slice 1 complete (discovery + session bootstrap);
  full Phase 2 (quirk middleware, task monitor, resource operations) remains.
- **Contract version:** IR `0.3.0`
- **Publication:** public GitHub repo `jscc-me/OpenRedfish` (`origin/main`),
  Apache-2.0 `LICENSE` + `NOTICE` trademark disclaimer. Both CI runs to date are
  green, including the Docker Tier 2 job.
- **Next action:** Phase 2 slice 2 — `QuirkMiddleware` (phase-scoped triggers,
  backoff, ETag refresh, 401 re-auth), `TaskMonitor` for 202, and the first
  resource read operation (`Get-RedfishSystem`) on top of the discovery client.

## Phase status

| Phase | Scope | Status |
| --- | --- | --- |
| 0 | Workspace, IR schemas, emulator harness | Complete |
| 1 | MVP IR authoring | Complete |
| 2 | `OpenRedfish.Core` | In progress — slice 1 (discovery/session) complete |
| 3 | `OpenRedfish.PowerShell` | Not started |
| 4 | Chaos, Swordfish/PDU/CDU, WAC contract | Not started |

## Slice 1 delivered

- **IR 0.3.0:** `discovery` block, 19 `ProtocolFeaturesSupported` leaves,
  `Links.Sessions` / `Links.ManagerProvidingService`, the
  `Get-RedfishServiceRoot` operation (10th MVP operation), 3 new scenarios
  (capabilities, absent services, emulator discovery), minimal fixture.
- **Validator:** IR335 (discovery only on ServiceRoot), IR336 (service-root
  operation shape); 69 Tier 1 tests.
- **Core:** `IRedfishClientFactory`, `IRedfishClient`, `IRedfishSession`,
  `RedfishClient`, `RedfishSession`, `RedfishConnectionOptions`,
  `RedfishServiceDescription`, `ServiceRoot`, `RedfishServiceCapabilities`,
  `RedfishUri`, `ServiceRootMapper`, typed exceptions.
- **Discovery semantics:** version + parsed `Version`, 19 nullable capability
  flags with `IsAdvertised`, 8 typed links, same-origin `ServiceLinks` map
  (including unmodelled services), cross-origin `ExternalServiceLinks`, OEM and
  raw JSON preserved, tolerant mapping.
- **Session semantics:** POST sessions with token/Location capture (with body
  fallbacks), same-origin token injection only, cross-origin session URI
  rejection, exactly-once DELETE with 5 s budget, idempotent disposal.
- **Tier 2:** test-only session facade (Flask) + integration test project
  (5 tests) + `build/Invoke-Tier2.ps1`; native and Docker paths.
- **Tooling:** 90% coverage gate (Core at 98.56%), CI Tier 1 coverage upload and
  Tier 2 facade/integration job, real-BMC probe reports capabilities and links.

## Verification evidence (2026-12-06)

```text
Tier 1 (Release, coverage)
  build                   0 warnings, 0 errors (net8.0 + net10.0)
  Validate-IR --strict    4/4 PASS (operations=10, quirks=4, resources=10, scenarios=11)
  xUnit                   69 passed, 0 failed
  coverage                OpenRedfish.Core 98.56% (gate 90%)

Tier 2 (native emulator + facade)
  emulator smoke          /redfish/v1 + collections 200
  integration             5 passed, 0 failed
  zero-leak               observer session proves target session is gone

GitHub Actions (public repo, clean runners)
  run 47702715833 (38ca0f8)  Tier 1 success, Tier 2 success
  run 47703017038 (af95a04)  Tier 1 success, Tier 2 success
  -> Docker emulator + session facade verified end-to-end on CI
```

## Design decisions in this slice

1. **Two capability channels** — service presence from links, protocol features
   from `ProtocolFeaturesSupported`; never synthesize a URI (ADR-0004).
2. **Typed + discovered links** — 8 typed properties plus `ServiceLinks` for every
   same-origin top-level `@odata.id`; unmodelled services need no resource stubs.
3. **Nullable capabilities** — `null` not advertised, `false` explicitly
   unsupported; `IsAdvertised` distinguishes absence.
4. **Cross-origin quarantine** — external links are visible but never followed and
   never receive the token.
5. **Tolerant mapping** — missing fields/capabilities do not throw; raw JSON is
   preserved.
6. **Session owns client** — exactly-once teardown, bounded DELETE; `DisposalError`
   records server failures instead of hiding them.
7. **Facade is test-only** — upstream emulator has no Sessions collection
   (BLK-002); the facade is never shipped.
8. **No quirk middleware yet** — single-attempt requests, typed errors; the
   executor is the seam for slice 2.

## Known gaps / next

- Quirk middleware and retries (429/503/412/401) are not wired yet.
- `TaskMonitor` and `202 Accepted` handling are not implemented.
- Only ServiceRoot is mapped; resource DTO generation/reads are next.
- PowerShell module (Phase 3) and Pester suites do not exist yet.
- Tier 3 chaos proxy is Phase 4; the three Tier 3 scenarios are contracts only.
- Docker path is CI-verified only (BLK-001).

## Environment quirks

- NuGet: repo `NuGet.config` adds nuget.org (global config has none).
- pip: always `--no-cache-dir` (local cache hangs).
- VSTest: unusable in this sandbox; MTP is the test host.
- Coverage: redirect `TMP`/`TEMP` into `artifacts/tmp` (RES-005).
- OneDrive: avoid bulk deletes of scratch directories.
