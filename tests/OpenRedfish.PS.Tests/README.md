# Pester 5 suites

Phase 3 adds the PowerShell presentation-layer tests:

- module import and command-surface tests,
- pipeline binding and `-WhatIf` / `-Confirm` coverage for every mutating cmdlet,
- `ForEach-Object -Parallel` stress test asserting thread-safe sessions and zero
  orphaned BMC sessions,
- Tier 2 suites that run the same `spec/ir/scenarios.ir.yaml` contracts as xUnit.
