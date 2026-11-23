# OpenRedfish — Agent State

- **Last updated:** 2026-11-22
- **Current phase:** Phase 0 — complete, awaiting **HITL Gate 0** approval
- **Repository baseline:** `5642472` `chore: bootstrap Phase 0 (IR schemas, validator, emulator harness)`
- **Next action:** on approval, start Phase 1 (MVP IR authoring: the full resource
  set, the nine MVP operations, expanded quirks and scenarios) and then stop at
  HITL Gate 1 before writing production C#/PowerShell.

## Phase 0 checklist

- [x] Repository skeleton (`.agent`, `docs`, `spec`, `src`, `tests`, `build`, `tools`)
- [x] .NET solution `OpenRedfish.sln` (.NET 10 SDK, `net8.0;net10.0` Core)
- [x] JSON Schemas 2020-12 for resources, operations, quirks, scenarios + shared defs
- [x] IR validator (schema + meta-schema + keyword lint + cross-file rules)
- [x] Bootstrap IR documents (3 resources, 3 operations, 3 quirks, 3 scenarios)
- [x] Tier 1 xUnit gate (5 tests) wired into `build/Invoke-Tier1.ps1`
- [x] Dockerized DMTF emulator harness with healthcheck
- [x] Native emulator fallback (no Docker on this workstation)
- [x] CI: Tier 1 + Tier 2 jobs
- [x] ADR-0001 (IR-first) and ADR-0002 (runtime/tooling)

## Verification evidence (2026-11-22, workstation `aquak`)

### Toolchain

| Tool | Version |
| --- | --- |
| .NET SDK | 10.0.303 (runtimes 8.0.34, 10.0.11) |
| PowerShell | 7.7.0 |
| Python | 3.13.1 |
| Git | 2.53.0 |
| Docker | **not installed** (see BLOCKERS.md BLK-001) |

### Tier 1

```text
dotnet build OpenRedfish.sln -c Debug
  -> Build succeeded. 0 Warning(s) 0 Error(s)
     OpenRedfish.Core -> net8.0 and net10.0

dotnet run --project tools/OpenRedfish.IrValidator -- --spec-dir spec/ir --schema-dir spec/schemas
  PASS  operations.ir.yaml   kind=operations  entities=3
  PASS  quirks.ir.yaml       kind=quirks      entities=3
  PASS  resources.ir.yaml    kind=resources   entities=3
  PASS  scenarios.ir.yaml    kind=scenarios   entities=3
  Summary: 4 documents, 0 errors, 0 warnings
  RESULT: PASSED

dotnet run --project tests/OpenRedfish.Core.Tests
  Test run summary: Passed!
  total: 5, failed: 0, succeeded: 5
```

### Tier 2 (native fallback; Docker path authored but not runnable here)

```text
pwsh ./build/Start-Emulator.ps1
  Emulator healthy: http://127.0.0.1:5000/redfish/v1

pwsh ./build/Test-Emulator.ps1
  /redfish/v1                200
  RedfishVersion present     True
  /redfish/v1/SessionService 200
  /redfish/v1/Systems        200
  /redfish/v1/Chassis        200
  /redfish/v1/Managers       200
  Tier 2 smoke PASSED: RedfishVersion 1.0.0
```

Note: the emulator answers `/redfish/v1` with a 308 redirect to `/redfish/v1/`
(upstream Flask routing). `healthcheck.py` targets the canonical trailing-slash
form so the container healthcheck sees a direct 200.

### Dockerfile mechanism (verified without Docker)

The Dockerfile's pinned-commit step was replayed natively in a scratch repository:

```text
git init; git remote add origin https://github.com/dmtf/Redfish-Interface-Emulator.git
git fetch --depth 1 origin 5f51d8ac48e46665a2a85242434f125aa7b25172  -> exit 0
git checkout FETCH_HEAD                                             -> exit 0
HEAD = 5f51d8ac48e46665a2a85242434f125aa7b25172, emulator.py present
```

`docker compose config` and the image build remain unverified until Docker is
available (BLK-001); CI covers them.

## Decisions taken without a human (flagged for Gate 0)

1. **Seed IR scope.** Phase 0 ships only `ServiceRoot`, `Session` and `Task`, plus
   the three lifecycle operations, to prove the schemas end to end. Phase 1 owns
   the full MVP set. The validator requires `ServiceRoot` to exist and every lazy
   link / reference to resolve, so the seed is internally consistent.
2. **`coerce_type` trigger.** The prompt requires `trigger` on every quirk yet a
   type coercion is triggered by a payload shape, not an HTTP status. `trigger`
   therefore accepts a fifth selector, `json_path`, and remains mandatory for all
   four actions.
3. **`max_retries` on non-retry quirks.** Required by the prompt, so coercion and
   header-injection quirks must state `max_retries: 0`. The validator now warns
   when a `retry_backoff` quirk can never retry.
4. **Test host.** xunit.v3 + Microsoft.Testing.Platform instead of VSTest; see
   ADR-0002 §5. Tests run via `dotnet run --project tests/OpenRedfish.Core.Tests`.
5. **Validator home.** `tools/OpenRedfish.IrValidator` (a .NET tool) with
   `build/Validate-IR.ps1` as the documented script entry point.

## Environment quirks worth remembering

- **NuGet source:** the machine's global NuGet config has no nuget.org source.
  The repo-level `NuGet.config` adds it, which is also what makes the net8.0
  targeting pack available on a .NET-10-only SDK.
- **pip cache:** `pip install` hangs for many minutes against the 1.5 GB local
  pip cache on this machine. `--no-cache-dir` completes in seconds; every script
  and the Dockerfile uses it.
- **VSTest sandbox:** `dotnet test` with a VSTest testhost fails here with
  `Win32Exception (5)`; MTP avoids the parent-process handle and named pipe.

## Blocked / quarantined

- BLK-001 (Docker absent): authoring complete, execution deferred to CI or a
  Docker-capable host. Does not block Phase 1.

## Next exact step after Gate 0 approval

1. Author the remaining MVP resources in `spec/ir/resources.ir.yaml`
   (`ComputerSystem`, `Chassis`, `Manager`, `Storage`, `Volume`) with lazy links
   resolving to `ServiceRoot` collections.
2. Author the remaining six operations (`Get-RedfishSystem`,
   `Set-RedfishPowerState`, `Set-RedfishBootOrder`, `Get-RedfishChassis`,
   `Get-RedfishStorage`, `Invoke-RedfishRequest`).
3. Expand quirks and scenarios, re-run `build/Invoke-Tier1.ps1`, then stop at
   HITL Gate 1 with the validated contracts.
