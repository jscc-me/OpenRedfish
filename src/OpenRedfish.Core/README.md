# OpenRedfish.Core

Shared `net8.0;net10.0` client library. **Phase 2 owns this project.**

Planned surface (see `spec/ir/operations.ir.yaml` and `docs/adr/`):

- `IRedfishClient` / `IRedfishClientFactory` for dependency injection (WAC vMode,
  `ForEach-Object -Parallel`, service hosts).
- `RedfishSession` implementing `IDisposable` and `IAsyncDisposable`, with the
  `DELETE /redfish/v1/SessionService/Sessions/{id}` teardown guarded so it runs
  exactly once and survives partial construction.
- Per-session `HttpClientHandler` carrying `-SkipCertificateCheck`; TLS validation
  is never relaxed process-wide.
- `SessionAuthHandler` for `X-Auth-Token` injection and re-authentication.
- `QuirkMiddleware` driven entirely by `spec/ir/quirks.ir.yaml`.
- `TaskMonitor` for `202 Accepted` polling with `Write-Progress`-friendly callbacks.
- DTOs generated from `spec/ir/resources.ir.yaml` with `.Oem` (`JsonElement`) and
  `.RawJson` preservation.

Nothing in this folder may be authored before the corresponding IR entry exists.
