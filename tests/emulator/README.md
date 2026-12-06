# Tier 2 emulator harness

Two equivalent ways to run the DMTF Redfish Interface Emulator for OpenRedfish:

| Path | Command | Used by |
| --- | --- | --- |
| Docker (canonical) | `docker compose -f tests/emulator/docker-compose.yml up -d --build --wait` | CI, any machine with Docker |
| Native (fallback) | `pwsh ./build/Start-Emulator.ps1` | workstations without Docker |

Both serve `http://127.0.0.1:5000/redfish/v1` and are verified by
`pwsh ./build/Test-Emulator.ps1`.

## Pinning

Upstream `requirements.txt` is unpinned and was last verified by DMTF against
Python 3.5/3.9. This harness installs `requirements.lock.txt` (frozen from a working
environment) and fetches the emulator at an immutable commit
(`EMULATOR_REF`, default `5f51d8ac48e46665a2a85242434f125aa7b25172`).
Refresh the lock deliberately, never as a side effect of a build.

## Why a native path exists

Tier 2 must be executable on a developer laptop or an air-gapped build agent. The
native path runs the same upstream code with the same lock file; only the process
supervision differs. It is not a mock: the tests still speak HTTP to a real Flask
service, including session login and teardown.

## Session facade (test-only)

The upstream emulator emulates a resource tree, not authentication: its Sessions
collection returns 404 and it never issues `X-Auth-Token`. `facade/app.py` is a
sidecar that adds conformant session semantics (201 + token + Location, list,
DELETE with token invalidation) and proxies everything else to the emulator. It
also normalizes the emulator's `/rest/v1` prefixes and its legacy `TaskService`
link to the DMTF `Tasks` property.

It is test infrastructure only: no credential verification, in-memory state,
loopback-bound in compose, no TLS. Tier 2 runs against it on port 5001.

```text
docker compose -f tests/emulator/docker-compose.yml up -d --build --wait
# or natively:
pwsh ./build/Start-Emulator.ps1 -WithFacade
```

## Overlays

See `overlay/README.md`. Swordfish, PDU and CDU mockups arrive in Phase 4, after
their IR entries are validated.
