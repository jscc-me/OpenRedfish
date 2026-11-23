# Sanitized fixtures

Static JSON captures used by Tier 1 tests. Rules:

1. Never commit a capture containing credentials, session tokens, serial numbers,
   MAC addresses, customer names or anything else identifying a real deployment.
2. Rewrite identifiers (`Vendor`, `Product`, `UUID`) to a neutral vendor such as
   `Contoso`.
3. Keep `@odata.type` and version segments intact: they are what the IR pins.
4. Keep at least one vendor `Oem` block in every capture that has one upstream;
   OEM preservation is a build-blocking invariant.
