# OpenRedfish.PowerShell

Native PowerShell 7.6+ module. **Phase 3 owns this project.**

Rules this module must satisfy:

- Thin presentation layer only: no HTTP, no retry, no JSON typing here.
- Every mutating cmdlet implements `SupportsShouldProcess`.
- Every cmdlet exposes an explicit `-Session` parameter; the implicit default
  session is a convenience, never the only path.
- `*.Format.ps1xml` and `*.Types.ps1xml` ship in the module manifest.
- JSON serialization uses `-Depth` of at least 10 (no default truncation).
