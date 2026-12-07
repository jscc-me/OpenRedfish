# OpenRedfish — Blockers and Circuit-Breaker Log

Rules: if the same test, build error or emulator issue fails **three consecutive
attempts**, stop retrying. Record the root-cause hypothesis, the command output
and the attempted fixes here, quarantine the failing item, and move on or halt.

---

## BLK-001 — Docker is not installed on the bootstrap workstation

- **Opened:** 2026-11-22
- **Phase:** 0
- **Severity:** Medium (deferred, not blocking Phase 1)
- **Status:** Resolved for CI; the local workstation still has no Docker

### Symptom

```text
docker: The term 'docker' is not recognized as a name of a cmdlet, function,
script file, or executable program.
```

### Root-cause hypothesis

Docker Desktop / Docker Engine is not installed on this Windows host (no CLI on
`PATH`, no Compose plugin). This is an environment gap, not a repository defect.

### Impact

`tests/emulator/docker-compose.yml` and the Tier 2 CI job cannot be executed
locally, so `docker compose config` and the container healthcheck are unverified
on this machine.

### What was done instead

1. The Compose file and Dockerfile were authored to the required contract
   (pinned upstream commit, locked requirements, healthcheck, `--wait`-friendly).
2. The same upstream emulator was run natively via `build/Start-Emulator.ps1`
   (same commit `5f51d8ac`, same lock file), and the Tier 2 smoke test passed:
   `/redfish/v1`, `/redfish/v1/SessionService`, `/Systems`, `/Chassis`,
   `/Managers` all returned 200 and `RedfishVersion 1.0.0`.
3. The Compose YAML was parsed and structurally asserted with PyYAML (services,
   healthcheck, port mapping) as a syntax-level check.
4. CI runs the Docker path on `ubuntu-latest` with `docker compose up --wait`.

### Resolution (2026-12-06)

The GitHub Actions Tier 2 job now runs the canonical path — Docker emulator +
session facade + integration tests — and passed on two consecutive public runs
(`47702715833` at `38ca0f8` and `47703017038` at `af95a04`). The compose file,
image build, healthchecks and facade are therefore verified on a clean runner.
Only local Docker execution remains unavailable.

### Unblock

Install Docker Desktop (with the Compose v2 plugin), then:

```powershell
docker compose -f tests/emulator/docker-compose.yml up -d --build --wait
pwsh ./build/Test-Emulator.ps1
docker compose -f tests/emulator/docker-compose.yml down -v
```

---

## BLK-002 — Upstream emulator lacks a conformant Sessions collection and Storage tree

- **Opened:** 2026-11-22
- **Phase:** 1 (contract authoring; affects Phase 2 Tier 2 execution)
- **Severity:** Medium (Tier 2 reach is reduced until the overlay exists)
- **Status:** Mitigated for Tier 2 by the session facade; upstream remains non-conformant

### Evidence (live probe against commit `5f51d8ac`)

```text
GET   /redfish/v1/Systems/System-1            200  (Id=System-1, PowerState=On)
GET   /redfish/v1/Systems                     200  (Members@odata.count=7)
PATCH /redfish/v1/Systems/System-1            200
GET   /redfish/v1/SessionService              200  (@odata.id is /rest/v1/...)
GET   /redfish/v1/SessionService/Sessions     404  "Attribute Does Not Exist"
POST  /redfish/v1/SessionService/Sessions     404
GET   /redfish/v1/Storage                     404
```

### Root-cause hypothesis

The DMTF emulator emulates a resource tree, not an authentication service. Its
SessionCollectionAPI expects a client-supplied `Id` and never issues
`X-Auth-Token`/`Location`; the dynamic mockup registers no Sessions collection.
The default mockup also has no Storage tree.

### Impact

- `session-login-logout-no-leak` cannot execute on the stock emulator.
- `Get-RedfishStorage` has no live Tier 2 target until the Swordfish overlay.

### Resolution (Phase 2 slice 1)

`tests/emulator/facade/app.py` is a test-only sidecar that implements conformant
POST/list/GET/DELETE session semantics with `X-Auth-Token`, `Location` and 201,
invalidates tokens on delete, proxies every other request to the emulator, and
normalizes the legacy `/rest/v1` prefix and `TaskService` → `Tasks` alias. Tier 2
now proves login, discovery and zero-leak teardown over HTTP
(`build/Invoke-Tier2.ps1`). The Swordfish Storage tree remains a Phase 4 overlay.

The facade is not a client mock: Core still speaks HTTP to a real service. It is
never shipped in the module.

---

## Resolved findings (kept for future agents)

### RES-001 — VSTest testhost cannot start under a constrained sandbox

- **Attempts:** 3 (plain `dotnet test`; `--arch x64`; `PlatformTarget=x64`)
- **Output:** `System.ComponentModel.Win32Exception (5): Access is denied` in
  `Microsoft.VisualStudio.TestPlatform.PlatformAbstractions.ProcessHelper.SetExitCallback`,
  then `System.UnauthorizedAccessException` on a named pipe with MTP.
- **Resolution:** the suite moved to xunit.v3 on Microsoft.Testing.Platform and is
  launched as `dotnet run --project tests/OpenRedfish.Core.Tests`, which needs
  neither a parent-process handle nor the `dotnet test` named pipe.
- **Note:** `dotnet test` still works on a normal CI runner; the scripts use the
  portable invocation.

### RES-002 — `pip install` hangs against the local pip cache

- **Symptom:** `pip install -r requirements.txt` sat at 0% CPU for >10 minutes.
- **Resolution:** `--no-cache-dir` completes in seconds. Used in
  `build/Start-Emulator.ps1` and the emulator Dockerfile.

### RES-003 — Deleting pip scratch directories hangs under OneDrive sync

- **Symptom:** recursive `Remove-Item` on `pip-*` directories created in the repo
  root intermittently blocked for minutes (OneDrive holding handles during sync).
- **Resolution:** the directories are gitignored (`pip-*/`, `tmp*`); they are
  scratch, not project content. Deletion is left to the operating system.
- **Prevention:** every pip invocation uses `--no-cache-dir`, and the emulator's
  venv installs into `.emulator/venv` (gitignored) rather than ad-hoc temp dirs.

### RES-005 — Coverage collector cannot write to the OS temp directory

- **Symptom:** `--coverage` failed with
  `UnauthorizedAccessException: Access to the path '...\Temp\<guid>' is denied`
  before any test ran.
- **Root cause:** Microsoft.Testing.Extensions.CodeCoverage creates its workspace
  under `Path.GetTempPath()`; the Windows build sandbox denies writes to the OS
  temp root (the same boundary that required tests to use `artifacts/`).
- **Resolution:** `build/Invoke-Tier1.ps1 -Coverage` redirects `TMP`/`TEMP` to
  `artifacts/tmp` for the run and restores the originals afterwards. Coverage now
  runs locally (98.56% on `OpenRedfish.Core`).

### RES-004 — YamlDotNet object binder returns every plain scalar as a string

- **Symptom:** `preserve_oem: true` and `max_retries: 4` arrived as strings and the
  entire IR failed schema validation (385 errors).
- **Resolution:** the validator resolves plain scalars with YAML 1.2 core schema
  rules from the representation model (ADR-0002 §2).
