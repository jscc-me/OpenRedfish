# OpenRedfish — Blockers and Circuit-Breaker Log

Rules: if the same test, build error or emulator issue fails **three consecutive
attempts**, stop retrying. Record the root-cause hypothesis, the command output
and the attempted fixes here, quarantine the failing item, and move on or halt.

---

## BLK-001 — Docker is not installed on the bootstrap workstation

- **Opened:** 2026-11-22
- **Phase:** 0
- **Severity:** Medium (deferred, not blocking Phase 1)
- **Status:** Open with an active workaround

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

### Unblock

Install Docker Desktop (with the Compose v2 plugin), then:

```powershell
docker compose -f tests/emulator/docker-compose.yml up -d --build --wait
pwsh ./build/Test-Emulator.ps1
docker compose -f tests/emulator/docker-compose.yml down -v
```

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

### RES-004 — YamlDotNet object binder returns every plain scalar as a string

- **Symptom:** `preserve_oem: true` and `max_retries: 4` arrived as strings and the
  entire IR failed schema validation (385 errors).
- **Resolution:** the validator resolves plain scalars with YAML 1.2 core schema
  rules from the representation model (ADR-0002 §2).
