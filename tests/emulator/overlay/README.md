# Emulator mockup overlays

Phase 4 adds project-owned mockups here:

- SNIA Swordfish: `StoragePools`, `Volumes`, `StorageServices`.
- PDUs: `PowerDistribution`, `PowerDistributionMetrics`.
- Liquid cooling: `CoolingUnit`, `CoolingLoop`.

Overlays are wired into the emulator through `emulator-config.json` `TRAYS` /
`MOCKUPFOLDERS` entries copied at image build time. The IR (`spec/ir/resources.ir.yaml`)
is authored and validated **before** the overlay exists.
