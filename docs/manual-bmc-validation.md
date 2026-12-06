# Manual validation against a real BMC

This is the human-in-the-loop playbook for checking OpenRedfish against physical
hardware. It is deliberately separate from CI: the emulator proves protocol
mechanics, a real BMC proves that the *contract* matches vendor reality.

> **Status.** Today the repository contains contracts, tooling, and the Core
> discovery/session client; the PowerShell cmdlets arrive in Phase 3. Until then,
> a real BMC is used to validate the IR and to harvest fixtures and quirks. The
> cmdlet checklist at the end becomes usable after Phase 3.

## 1. Safety and lab rules

- **Lab hardware only.** `Set-RedfishPowerState` and `Set-RedfishBootOrder` can
  take a host down or make it unbootable. Never point them at production.
- **Dedicated account.** Create a service account scoped to the operations you
  intend to test. Do not test with the vendor's factory administrator if the BMC
  supports RBAC. Session-table limits are real: some BMCs allow only 4–16
  concurrent sessions and will lock the account after repeated bad logins.
- **Never disable TLS globally.** `-SkipCertificateCheck` is per session by
  design; when using `curl`/`Invoke-WebRequest` manually, scope it to the single
  call and do not put it in a profile.
- **Assume every capture is sensitive.** Serial numbers, UUIDs, MAC addresses,
  hostnames and OEM blocks identify a customer environment. Sanitize before a
  fixture enters `tests/fixtures/`.
- **Out-of-band access.** Reach the BMC on its management network, not through
  the host OS, so a power action cannot cut your own path.

## 2. Lab setup checklist

| Item | Why it matters |
| --- | --- |
| BMC hostname/IP, firmware version, vendor, model | Goes into the validation matrix; firmware is where quirks live |
| Redfish service version (`GET /redfish/v1`) | Compare with the IR pin (`#ComputerSystem.v1_29_0…`) |
| Service account + whether session auth is enabled | Some BMCs ship with sessions disabled and Basic auth only |
| Certificate thumbprint | Record it; do not "fix" TLS by disabling verification |
| Whether the host is free to power-cycle | Required for the 202/task exercise |
| Session limit | Check `SessionService.SessionTimeout` and the vendor docs |

## 3. Five manual exercises (no OpenRedfish client required)

Use `curl` (add `-k` only for a lab self-signed certificate) or the probe script
in section 4. Replace `$BMC`, `$USER`, `$PASS`.

### 3.1 Discovery and version skew

```bash
curl -sk https://$BMC/redfish/v1 | jq '{RedfishVersion, Vendor, Product, UUID}'
curl -sk https://$BMC/redfish/v1/Systems | jq '.Members[]."@odata.id"'
```

Record: does `RedfishVersion` match the features you need? Does
`Systems/1`'s `@odata.type` carry a version older than the IR pin? **Missing
properties are quirk candidates, not reasons to edit C#.**

Also capture the two capability channels:

1. **Protocol features** — `ProtocolFeaturesSupported` (`SelectQuery`,
   `FilterQuery`, `ExpandQuery`, `DeepOperations`, ...). Absent means the BMC
   predates v1.3.0 or does not implement the block; do not assume `$expand` works.
2. **Advertised services** — every top-level `{ "@odata.id": ... }` property.
   Compare it with `spec/ir/resources.ir.yaml`: unmodelled services such as
   `Registries`, `EventService` or `UpdateService` are expected and are preserved
   in the discovered link map; they are not IR gaps. A **missing** service that
   the vendor documentation claims exists is a real finding.

### 3.2 Session lifecycle — the zero-orphan invariant

```bash
# create (201 + X-Auth-Token + Location)
curl -sk -D headers.txt -X POST https://$BMC/redfish/v1/SessionService/Sessions \
  -H 'Content-Type: application/json' \
  -d "{\"UserName\":\"$USER\",\"Password\":\"$PASS\"}"
TOKEN=$(awk -F': ' 'tolower($1)=="x-auth-token"{print $2}' headers.txt | tr -d '\r')
LOC=$(awk -F': ' 'tolower($1)=="location"{print $2}' headers.txt | tr -d '\r')

# use, then delete
curl -sk -H "X-Auth-Token: $TOKEN" https://$BMC/redfish/v1/Systems
curl -sk -o /dev/null -w '%{http_code}\n' -X DELETE -H "X-Auth-Token: $TOKEN" "https://$BMC$LOC"

# the deleted token must now fail
curl -sk -o /dev/null -w '%{http_code}\n' -H "X-Auth-Token: $TOKEN" "https://$BMC$LOC"
```

Pass criteria: 201 with both headers; the DELETE returns 200/204; the final GET
returns 401/404. If the final GET still returns 200, the token survived deletion —
record a quirk candidate and never reuse that BMC's tokens.

### 3.3 ETag concurrency

```bash
curl -sk -D - https://$BMC/redfish/v1/Systems/1 | grep -i etag
curl -sk -X PATCH https://$BMC/redfish/v1/Systems/1 \
  -H 'Content-Type: application/json' -H 'If-Match: "stale"' \
  -d '{"AssetTag":"openredfish-probe"}'
```

Expected: 412. Some BMCs return 428 (precondition required) or ignore `If-Match`
entirely — both are quirk candidates (`refresh_etag` / `requires_etag`).

### 3.4 202 Accepted and task polling (lab host only)

```bash
curl -sk -D - -X POST https://$BMC/redfish/v1/Systems/1/Actions/ComputerSystem.Reset \
  -H 'Content-Type: application/json' -d '{"ResetType":"On"}'
```

If the response is 202, follow `Location` and poll it until `TaskState` is
`Completed` or `Exception`. Record: does the BMC return 202 or 204? Is
`TaskService` present? Does `TaskMonitor` survive a redirect?

### 3.5 OEM payloads

```bash
curl -sk https://$BMC/redfish/v1/Systems/1 | jq '.Oem'
```

Any non-empty `Oem` block is a preservation requirement. Save one sanitized
example per vendor; the Tier 1 tests assert `.Oem` survives binding.

## 4. The probe script

`build/Test-Bmc.ps1` performs all read-only checks in one pass and can run the
session lifecycle on request. It never mutates a resource, never disables TLS
globally, and redacts known-sensitive keys before writing a capture.

```powershell
# Read-only sweep, no credentials (works when the BMC allows anonymous GET)
pwsh ./build/Test-Bmc.ps1 -ComputerName bmc-lab-01.example.test

# Authenticated sweep: creates and deletes a session, proves zero orphan
$cred = Get-Credential
pwsh ./build/Test-Bmc.ps1 -ComputerName bmc-lab-01.example.test -Credential $cred -TestSessionLifecycle

# Self-signed lab certificate + sanitized capture for tests/fixtures/
pwsh ./build/Test-Bmc.ps1 -ComputerName 10.0.0.10 -Credential $cred \
  -SkipCertificateCheck -TestSessionLifecycle -CaptureDirectory ./artifacts/bmc-lab-01
```

The script exits 1 if `/redfish/v1` is not reachable with 200. Review every
capture before committing it; redaction covers the usual suspects, not everything.

## 4b. Independent cross-checks

Do not let OpenRedfish be the only opinion about a BMC:

- **DMTF Redfish Service Validator** — the official conformance checker
  (`https://github.com/DMTF/Redfish-Service-Validator`):
  `python RedfishServiceValidator.py -i https://$BMC -u $USER -p $PASS`.
  It reports schema and payload violations that inform both quirks and bugs.
- **Vendor CLIs** — `iDRAC Redfish` / `iLOrest` / `OneView` confirm whether a
  failure is your client or the BMC.
- **The BMC's own session table** — before and after every run, GET
  `/redfish/v1/SessionService/Sessions` and compare. A leaked session is visible
  there even when the client reports success.

## 5. Validation matrix (one row per BMC)

| Field | Example |
| --- | --- |
| Vendor / model / firmware | Contoso R760 / BIOS 2.4.1 / BMC 6.10 |
| RedfishVersion | 1.22.0 |
| ProtocolFeaturesSupported | Select/Filter/Expand/Deep flags as reported |
| Advertised top-level services | Systems, Chassis, Managers, AccountService, Registries, ... |
| Session auth | yes (201 + token + Location) |
| Session DELETE | 204, token invalidated |
| Basic auth | disabled |
| ETag | strong ETag; stale If-Match → 412 |
| 202 actions | yes; TaskService present |
| Storage tree | `/redfish/v1/Storage` complete |
| OEM keys observed | `Oem.Contoso.*` |
| Quirk candidates | 405 on DELETE, 428 instead of 412, string CapacityBytes |

Keep this record outside the repository if it contains identifiers; the
sanitized `summary.json` from the probe is safe to attach to an issue.

## 6. Feeding findings back — IR first, always

1. New vendor behavior → add a quirk to `spec/ir/quirks.ir.yaml` (`phase`,
   `trigger`, `action`) and a scenario to `spec/ir/scenarios.ir.yaml`.
2. Newly discovered resource/link → add it to `spec/ir/resources.ir.yaml` with a
   dotted `json_path`; never project out of `Oem`.
3. Sanitized capture → `tests/fixtures/`, then reference it from a Tier 1
   scenario.
4. Run `pwsh ./build/Validate-IR.ps1 -Strict` and
   `pwsh ./build/Invoke-Tier1.ps1` before opening a PR. The validator rejects
   undeclared placeholders, unknown references, unapproved verbs and an
   untested session lifecycle.

## 7. After Phase 3 — cmdlet checklist

Once the module exists, repeat this against the same lab BMC:

```powershell
$s = Connect-Redfish -ComputerName $BMC -Credential $cred -SkipCertificateCheck
Get-RedfishSystem -Session $s
Get-RedfishSystem -Id System-1 -Session $s
Set-RedfishBootOrder -SystemId System-1 -BootOrder Hdd,Pxe -Session $s -WhatIf
Set-RedfishPowerState -SystemId System-1 -ResetType On -Session $s -Confirm:$false
Disconnect-Redfish -Session $s
```

Then verify the BMC's session table is empty (the probe's `-TestSessionLifecycle`
does this without the module), and run the parallel stress:

```powershell
1..16 | ForEach-Object -Parallel {
    $s = Connect-Redfish -ComputerName $using:BMC -Credential $using:cred
    Get-RedfishSystem -Session $s
    Disconnect-Redfish -Session $s
} -ThrottleLimit 8
```

Pass criteria: no session left behind, no cross-talk between runspaces, and
`Set-Redfish*` obeys `-WhatIf`.

## 8. Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| 401 on every call after login | Token header name/format; some BMCs require `X-Auth-Token` exactly |
| 403 instead of 401 | Account lacks a privilege; read the `@Message.ExtendedInfo` |
| 405 on session DELETE | Vendor does not implement teardown; quirk candidate, and the session must age out |
| 308 on a GET | Trailing slash; normalize service-root URIs |
| 428 on PATCH | BMC requires `If-Match`; `requires_etag` must be true |
| TLS handshake failure | Lab certificate; use per-call `-SkipCertificateCheck`, never a global switch |
