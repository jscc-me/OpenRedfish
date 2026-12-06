# OpenRedfish

Vendor-neutral, open-source DMTF Redfish and SNIA Swordfish management platform.

- **`OpenRedfish.Core`** — `net8.0;net10.0` client library owning transport, session
  lifecycle, capability-aware discovery, ETag concurrency, `202 Accepted` task
  polling, quirk middleware and DTOs. Shared by the PowerShell module and, later,
  the Windows Admin Center extension (aMode and vMode).
- **`OpenRedfish.PowerShell`** — thin PS 7.6+ presentation layer (Phase 3).
- **`spec/ir/`** — the source of truth. Resources, operations, vendor quirks and
  behavioural scenarios are authored as YAML, validated against JSON Schema
  2020-12, and consumed by every language target.

```
open-redfish/
├── .agent/            STATE.md, BLOCKERS.md (agent state + circuit breaker)
├── .github/           CI: Tier 1 (IR + build + xUnit), Tier 2 (emulator)
├── build/             PowerShell entry points (validate, tier 1, emulator)
├── docs/adr/          architecture decision records
├── spec/ir/           resources / operations / quirks / scenarios (.ir.yaml)
├── spec/schemas/      JSON Schemas validating spec/ir/*
├── src/               OpenRedfish.Core, OpenRedfish.PowerShell
├── tests/             fixtures, emulator, chaos-proxy, xUnit, Pester
└── tools/             OpenRedfish.IrValidator (IR contract tool)
```

## Non-negotiable invariants

1. **IR first** — no resource, cmdlet or OEM workaround without a validated IR entry.
2. **Shared core** — PowerShell and WAC consume the same client library.
3. **Zero orphaned sessions** — every session executes
   `DELETE /redfish/v1/SessionService/Sessions/{id}` on teardown; tests assert zero leaks.
4. **Per-session TLS** — `-SkipCertificateCheck` is scoped to one session's
   `HttpClientHandler`, never process-wide.
5. **OEM escape hatches** — unknown JSON is preserved (every DTO exposes `.Oem` and
   `.RawJson`); `preserve_oem: true` is schema-enforced.
6. **No silent truncation** — `System.Text.Json` in C#, `-Depth` of at least 10 in PowerShell.
7. **Parallel-safe** — an implicit default session for interactive use, and an
   explicit `-Session` on every cmdlet for `ForEach-Object -Parallel`.

## Quick start

```powershell
# Tier 1: build, IR contracts, xUnit (one restore, then offline; no hardware)
pwsh ./build/Invoke-Tier1.ps1

# Validate the IR only
pwsh ./build/Validate-IR.ps1 -Strict

# Tier 2: emulator + session facade + integration tests
pwsh ./build/Invoke-Tier2.ps1 -StartNative

# Or with Docker (canonical, used by CI):
docker compose -f tests/emulator/docker-compose.yml up -d --build --wait
pwsh ./build/Test-Emulator.ps1
$env:OPENREDFISH_EMULATOR_URI='http://127.0.0.1:5000'
$env:OPENREDFISH_FACADE_URI='http://127.0.0.1:5001'
dotnet run --project tests/OpenRedfish.Core.IntegrationTests
docker compose -f tests/emulator/docker-compose.yml down -v
```

### Real hardware (lab only)

Until the PowerShell module lands, a real BMC validates the contract and supplies fixtures:

```powershell
pwsh ./build/Test-Bmc.ps1 -ComputerName bmc-lab-01.example.test
pwsh ./build/Test-Bmc.ps1 -ComputerName 10.0.0.10 -Credential (Get-Credential) `
    -SkipCertificateCheck -TestSessionLifecycle -CaptureDirectory ./artifacts/bmc-lab-01
```

The probe is read-only unless `-TestSessionLifecycle` is given, and it creates and
deletes a real session to prove the zero-orphan invariant. Safety rules, the full
manual checklist and how findings flow back into `spec/ir/` are in
[docs/manual-bmc-validation.md](docs/manual-bmc-validation.md).

## Verification tiers

| Tier | Scope | Entry point |
| --- | --- | --- |
| 1 | IR schemas + contracts, xUnit against fixtures | `build/Invoke-Tier1.ps1` |
| 2 | Live DMTF emulator over HTTP + session facade | `build/Invoke-Tier2.ps1` |
| 3 | Chaos proxy: 412 / 429 / 503 / malformed JSON | `tests/chaos-proxy` (Phase 4) |

## Status

| Phase | Scope | Status |
| --- | --- | --- |
| 0 | Workspace, IR schemas, emulator harness | Complete (Gate 0 approved) |
| 1 | MVP IR authoring | Complete (Gate 1 approved) |
| 2 | `OpenRedfish.Core` | **In progress — discovery/session slice complete** |
| 3 | `OpenRedfish.PowerShell` | Not started |
| 4 | Chaos, Swordfish/PDU/CDU, WAC contract | Not started |

Detailed status and evidence: [.agent/STATE.md](.agent/STATE.md).

## License

Licensed under the [Apache License 2.0](LICENSE). See [NOTICE](NOTICE) for
attribution and trademark information.

Redfish and Swordfish are trademarks of the Distributed Management Task Force
(DMTF) and the Storage Networking Industry Association (SNIA), respectively.
OpenRedfish is an independent project and is not affiliated with, endorsed by, or
sponsored by DMTF or SNIA.
