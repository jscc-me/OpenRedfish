# Tier 3 chaos proxy

Phase 4 builds a reverse proxy in front of `tests/emulator` that injects:

- transient `503` / `429` bursts (with and without `Retry-After`),
- stale `ETag` responses (`412 Precondition Failed`),
- malformed JSON types (integer serialized as string and vice versa),
- slow responses beyond the client timeout,
- BMC session-table exhaustion.

The proxy is driven by named profiles (`chaos-stale-etag`, `chaos-503-burst`,
`chaos-session-limit`, ...) referenced from `spec/ir/scenarios.ir.yaml` Tier 3
scenarios via `given: { kind: quirk_profile, profile: ... }`.
