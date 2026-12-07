# Complete regression results

7 December 2026. **Final local regressions PASS; Production release remains BLOCKED.** The final runs are `qualification-debug.trx` and `qualification-release.trx`, after the final literal-prefix/loopback migration hardening. Earlier files named final-* are retained intermediate runs, not the promoted evidence selection.

| Run | Total | Passed | Failed | Skipped | Meaning |
|---|---:|---:|---:|---:|---|
| Phase 2 historical baseline | 450 | 432 | 1 | 17 | Copied unchanged as a comparison reference, not newly executed |
| Phase 3 unchanged critical reproduction | 1 | 0 | 1 | 0 | Genuine APOLLO-P0-002 before remediation |
| First remediation SQL target | 3 | 3 | 0 | 0 | Original two boundary methods plus authorized timestamp-precision method |
| Initial adversarial target | 13 | 13 | 0 | 0 | Before two additional methods and principal-timeout check |
| First complete Release | 465 | 445 | 3 | 17 | Two obsolete protocol expectations and a timeout setup defect retained |
| First complete Debug | 465 | 445 | 3 | 17 | Same defects retained |
| Corrected intermediate Release | 465 | 448 | 0 | 17 | Before final migration scope hardening |
| Corrected intermediate Debug | 465 | 448 | 0 | 17 | Same intermediate script fingerprint |
| Final qualification Release | 465 | 448 | 0 | 17 | Final application and V0014 script |
| Final qualification Debug | 465 | 448 | 0 | 17 | Same final security contract |
| Mandatory disposable SQL subset, each final configuration | 103 | 103 | 0 | 0 | Includes unchanged critical case and all 15 new security cases |
| DB-backed Chromium subset, each final configuration | 9 | 9 | 0 | 0 | Actual browser/API/SQL; synthetic authentication and Foundry |
| Angular | 104 | 104 | 0 | 0 | Exact names in JSON reporter; unchanged frontend source/lock graph |
| Standalone Chromium safety scenario | 1 | 1 | 0 | 0 | Actual Chromium; synthetic route handlers |
| Copied candidate process checks | 2 | 2 | 0 | 0 | Real Production process over pinned ephemeral HTTPS |
| Final guard verifier | 30 | 30 | 0 | 0 | Actual guard, synthetic negative manifests/results; Production rejection expected |

Groups overlap and are repeated across configurations/runs; do not sum them as unique coverage. All 432 previously passing Phase 2 IDs remain passing, and the previously failed critical case now passes without changing its assertion file. Exact test IDs distinguish the two theory cases with the same truncated display name. The 17 skips are the same optional live/historical/evaluation/setup dependencies; no mandatory disposable SQL/browser/security case is skipped. Twelve PDF cases remain separately excluded by the exact Phase 2 filter.

Clean Debug/Release builds and locked restore all exit 0 with zero compiler warnings/errors. Angular production build and standalone browser exit 0. The baseline jsdom Window.confirm diagnostic remains non-failing. See `raw/qualification-build-results.json`, corresponding build/restore logs, `raw/angular-tests.json`, `raw/angular-build.log` and `raw/standalone-chromium.log`.

The two changed existing test expectations are intentional protocol/security corrections: unapproved definer ownership is rejected while the constrained approved definer is permitted; direct corruption now returns Unauthorized, with a separately injected wrong receipt still proving rollback. Existing SHA, PUBLIC, overload, source, concurrency and no-extra-inference checks remain. The timeout error was test setup: an expected statement error rolled back the SET in its implicit multi-statement transaction. A separate SET restores the intended 200ms lock-denial assertion. See [changes](04_SECURITY_REMEDIATION.md) and raw failed TRXs; assertions were not suppressed.

[PER_TEST_EVIDENCE.csv](PER_TEST_EVIDENCE.csv) contains 3044 records with exact identifier/test ID, run, layer, environment, synthetic data, provider, actual outcome, classification, evidence and limitation. It includes 12 nested fresh vstest child cases separately: parents assert actual child exit 0; independent child TRXs/stdout/timings were not retained and are not fabricated. These child cases are part of their parent workflows, not extra unique clinical coverage.

The interrupted initial guard serializer has 29 individual logs but no completed aggregate; those rows are explicitly NOT VERIFIED. The final plain-string/bounded serializer completed 30 cases. Negative TRX/manifest files in guard directories are clearly synthetic inputs, not actual backend test runs. A denied promotion is a passing negative guard test, not an approved Production release.

Phase 3 made zero additional paid inference requests. Historical Phase 2 API-key/CLI Entra results are retained as earlier evidence, not mislabeled as new Production authentication/refresh verification. Real Service Bus remains BLOCKED. SQL worker/idempotency and actual ledger dump/restore/process recovery pass with their synthetic dependencies stated. No clinical behavior, terminology, export schema, provider, UTF-16 implementation or PDF implementation changed.
