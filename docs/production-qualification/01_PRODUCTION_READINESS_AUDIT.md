# Phase 2 production-readiness audit

7 December 2026. **Release recommendation: NO-GO.** The candidate builds and substantial genuine infrastructure qualification passed, but an independent SQL security control failed. Institutional authentication, production key custody, complete broker durability and clinical approval also remain unverified. This is not a Production-approved release.

Baseline: main at `51517814d8ea836762819821cb2b2a604d70c064`, including all retained uncommitted Phase 1 remediation. Initial fingerprints/status and raw evidence are under the directory recorded in `%TEMP%\apollo-phase2-root.txt`. No prior audit/remediation report was overwritten. PDF qualification is excluded; its implementation and endpoints are unchanged.

## Final execution

| Verification | Actual result | Meaning |
|---|---|---|
| Clean Debug/Release builds and locked restore | Exit 0; zero warnings/errors | Compilation/package resolution verified |
| Complete text-scope Debug suite | 450 total; 432 passed; 1 failed; 17 skipped | Failed independent direct-DML security gate remains visible |
| Complete text-scope Release suite | 450 total; 432 passed; 1 failed; 17 skipped | Same failure; no earlier passing baseline case regressed |
| Mandatory disposable SQL cases within each final suite | 88 total; 87 passed; 1 failed | Genuine disposable PostgreSQL, synthetic data; not institutional approval |
| PostgreSQL-backed Chromium cases | 9 passed; none failed/skipped | Real browser/API/SQL; synthetic authentication and Foundry |
| Angular unit tests | 104 passed; none failed/skipped | Isolated Angular verification |
| Standalone Chromium safety scenario | Passed | Synthetic route handlers; partial-state/session DOM behavior |
| Foundry API-key live probe | 1 passed, HTTP 200, exactly 1 request | Real configured service, validated text, SQL persistence/replay |
| Foundry Entra live probe | 1 passed, HTTP 200, exactly 1 request | Real CLI credential/token path; no duplicate request on replay |
| Fresh platform migration sequence | V0001-V0013: all 13 exited 0 | Untouched SQL applied to a second empty disposable database |
| Ledger recovery | Passed | Real dump/restore, historical v1 ciphertext, secondary key and fresh application process |
| PostgreSQL immediate-stop recovery | Passed; committed migration hash/count preserved | One owned local cluster; stopped after testing |
| Final copied candidate startup checks | 2 passed | Actual Production process, HTTPS/static/routing/headers/readiness denial and invalid startup configuration |
| Candidate integrity | 55 files; hashes unchanged across startup checks | Separately copied package, matching the fully SQL-tested application assembly |

The final text filter excludes 12 PDF cases from the Phase 1 full-suite inventory. Those cases are outside release scope, not infrastructure skips. Final skips are 17 optional live/archived/evaluation/setup cases; the new live probe is deliberately gated during broad regression to avoid additional paid requests and is verified in two separate runs.

## Genuine findings and safe corrections

The real SQL run reproduced the migration CLI's nested-transaction failure. The application runner now applies V0009-V0013, preserving script-owned transactions and applying V0013; genuine reapplication passes. Production database comparison no longer treats different credentials/role options as different stores, and loopback aliases normalize consistently. Production readiness now rejects missing approved mapping or required durable-store catalogs/migration versions and validates approved EHIS catalogs without patient queries.

Database-backed browser qualification exposed a missing exact-note selection in the historical download driver and an obsolete unconditional timestamp-field assertion. The driver now selects the exact note, checks immutable content identity, retains all clinical/FHIR/CSV/hash assertions, and verifies actual database timestamp update plus an untouched neighboring note. All nine scenarios pass. No product export menu was added.

The independent direct-SQL test removed entitlement to a synthetic note and executed UPDATE as the constrained runtime role, bypassing every application/routine guard. PostgreSQL permitted one row to change. This confirms **APOLLO-P0-002** against the shipped deployment-contract clone. The source and unrelated rows stayed unchanged, and fixture cleanup removed the test data. The required denial assertion remains failed; the release guard rejects both this real failed TRX and a synthetic TRX that omits the critical control. Hospital SQL/privilege redesign remains outside the earlier authorized scope.

## Release decisions

- Build/package readiness: verified locally, with the final candidate separately inventoried and tested. The earlier publish staging directory later lost dependency files; it is not the promotion artifact. The final copied candidate/ZIP has a stable recorded inventory and matching tested assembly.
- Clinical/application release qualification: **FAILED** at the independent database mutation boundary; incomplete external acceptance remains.
- Production with hospital writeback disabled: **NO-GO**. Approved identity/session/mapping, read-only/effective DB privilege qualification, production key custody and clinical acceptance are absent.
- Production with hospital writeback enabled: **NO-GO**. All preceding dependencies plus database-enforced authorization/mutation semantics, actual deployed procedure/privileges and reconciliation approval remain unresolved.

No institution records were queried or updated. Only the new local disposable databases and two authorized synthetic Foundry requests were used. No production migration, writeback activation, external broker provisioning, deployment, commit or push occurred. The disposable PostgreSQL cluster is stopped; existing user Development processes remain running.

See [defects and corrections](02_DEFECTS_AND_REMEDIATION.md), [infrastructure qualification](03_INFRASTRUCTURE_VERIFICATION.md), [per-test results](PER_TEST_EVIDENCE.csv), [packaging evidence](05_PRODUCTION_PUBLISH_AND_CI.md), and [remaining release gates](06_REMAINING_BLOCKERS_AND_RELEASE_GATE.md).
