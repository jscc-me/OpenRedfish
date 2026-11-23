# ADR-0002: Runtime, validator and verification tooling

- **Status:** Accepted
- **Date:** 2026-11-22
- **Deciders:** OpenRedfish maintainers (pending HITL Gate 0 sign-off)

## Context

Phase 0 must stand up a build that a human can trust on a workstation with only
the .NET 10 SDK and PowerShell 7. The environment used to bootstrap this
repository has: .NET SDK 10.0.303, runtimes 8.0.34 and 10.0.11, PowerShell 7.7,
Python 3.13 and **no Docker**. CI has Docker.

## Decisions

### 1. `OpenRedfish.Core` targets `net8.0;net10.0`

`netstandard2.0` was rejected: modern `System.Text.Json` behaviour
(`JsonNode`, `JsonElement` lifetime rules), `IAsyncDisposable` ergonomics and
`HttpClient` pooling APIs are materially better on modern TFMs, and no supported
PowerShell 7.6 host requires netstandard2.0. net8.0 is retained so a future WAC
gateway or service host on the .NET 8 LTS can reference the same binary.

The .NET 10 SDK can target net8.0 by downloading the `Microsoft.NETCore.App.Ref`
targeting pack, which requires nuget.org. `NuGet.config` pins the source
explicitly; builds are otherwise offline after the first restore.

### 2. YAML is resolved with the YAML 1.2 core schema, not the object binder

YamlDotNet's `Deserialize<object>` returns **every plain scalar as a string**.
That would make `preserve_oem: true` a string and silently invalidate every
type assertion. The validator therefore walks the representation model and
resolves plain scalars itself; quoted/literal/folded scalars always stay strings.

### 3. JSON Schema 2020-12 via JsonSchema.Net, with a local registry

`common.schema.json` is referenced by `$ref` from the per-kind schemas. A
process-wide registry cannot be re-seeded with the same `$id`, which breaks
repeated in-process validation (tests, watch mode). Every `SchemaSet` load
therefore builds against a fresh local `SchemaRegistry`, and schema documents
are themselves validated against the official 2020-12 meta-schema.

### 4. The validator is a .NET tool, wrapped by a PowerShell script

The prompt asks for a validation script; the rule set has outgrown what a script
should own. `build/Validate-IR.ps1` is the documented entry point and
`tools/OpenRedfish.IrValidator` is the implementation, so CI, xUnit and humans
run identical logic.

### 5. xunit.v3 on Microsoft.Testing.Platform

The VSTest testhost fails in constrained Windows sandboxes when it opens a handle
to its parent process (`Win32Exception 5`), and `dotnet test` uses a named-pipe
handshake that some sandboxes deny. xunit.v3 runs the test project as a normal
executable, so Tier 1 behaves identically in CI, locally and in a sandbox. The
tests are launched with `dotnet run --project tests/OpenRedfish.Core.Tests`.

### 6. Emulator: pinned commit, locked dependencies, Docker canonical, native fallback

`tests/emulator/docker-compose.yml` is the canonical Tier 2 harness and is what
CI uses. Because Docker is unavailable on the bootstrap workstation,
`build/Start-Emulator.ps1` reproduces the same service natively from the same
pinned commit and the same lock file. This is a real Flask HTTP service, not a
mock; only process supervision differs.

## Consequences

- Contributors need nuget.org reachable once, and either Docker or Python 3.13.
- Two emulator paths must both be kept working; CI proves the Docker path, the
  workstation proves the native path, and both are smoke-tested by the same
  `build/Test-Emulator.ps1`.
- Lock files must be refreshed deliberately, never incidentally.
