# Regression execution and preservation

7 December 2026. The final test scope is the supported text release. `FullyQualifiedName!~Pdf&DisplayName!~pdf: True&DisplayName!~isPdf: True` excludes 12 existing PDF cases. PDF code/endpoints remain unchanged; no PDF parser, OCR or resource qualification is claimed.

| Run | Total | Passed | Failed | Skipped | Actual layer / limitation |
|---|---:|---:|---:|---:|---|
| Initial backend baseline | 439 | 332 | 0 | 107 | SQL/browser/live infrastructure initially gated |
| Initial real SQL run, browser excluded | 430 | 414 | 0 | 16 | 82 previously skipped SQL cases execute genuinely |
| Initial PostgreSQL-backed browser | 9 | 8 | 1 | 0 | Exact-note driver failure; retained before correction |
| Targeted intermediate qualification | 16 | 14 | 2 | 0 | Direct-DML failure plus obsolete export timestamp assertion |
| Final backend Release | 450 | 432 | 1 | 17 | Direct-DML failure retained; real SQL and browser execution |
| Final backend Debug | 450 | 432 | 1 | 17 | Same required failed control |
| Final mandatory disposable SQL subset, each configuration | 88 | 87 | 1 | 0 | Genuine disposable PostgreSQL |
| Final DB-backed Chromium subset | 9 | 9 | 0 | 0 | Real browser/API/SQL, synthetic auth/Foundry |
| Live Foundry API key | 1 | 1 | 0 | 0 | Actual service + SQL; one request |
| Live Foundry Entra | 1 | 1 | 0 | 0 | Actual CLI credential/service + SQL; one request |
| Final Angular | 104 | 104 | 0 | 0 | Four files; isolated test providers |
| Standalone Chromium safety scenario | 1 | 1 | 0 | 0 | Real Chromium with synthetic routes |
| Final copied-candidate process tests | 2 | 2 | 0 | 0 | Actual Production artifact, no live institutional dependencies |
| Fresh original SQL bootstrap | 13 scripts | 13 | 0 | 0 | Separate empty database; no SQL-source modifications |

Groups overlap; do not sum them as unique coverage. Final skips include the gated Phase 2 live case, which was executed separately in both authentication modes to avoid additional paid requests. All 88 mandatory disposable PostgreSQL cases and all nine DB-backed browser cases executed. Optional institutional metadata and retained external-fixture setup remain separately skipped.

The exact final failure is `Apollo.Backend.Tests.Phase2DatabaseBoundaryTests.RuntimeRole_CannotDirectlyMutateAnUnassignedHospitalNote`. Both final test commands exit 1. It is an executed security failure, not an expected-success test, waived assertion or unavailable-infrastructure skip. All 332 baseline passing cases and all 414 passing initial SQL-run cases remain passing in final Release, matched by TRX test ID and display name.

Initial npm ci failed with a Windows file lock. The first build/unit/browser commands could not execute successfully with the partially removed dependency tree. Restoration retained package-lock bytes; subsequent production build, 104 tests and browser scenario passed. Final clean npm ci ran in a separate temporary install directory and passed; actual workspace build/tests passed. The JSON reporter supplies exact final frontend test names. The baseline jsdom Window.confirm diagnostic remains and does not cause a test failure.

## Existing workflow preservation matrix

| Workflow | Final verification | Status and precise limit |
|---|---|---|
| Development startup/local sessions | Existing launcher/auth/API and real SQL session tests pass | VERIFIED/SYNTHETICALLY VERIFIED at respective process/SQL/API layers; existing user servers retained |
| Production startup/boundaries | Actual candidate starts with valid synthetic settings; missing authority/audience/key exit nonzero | VERIFIED locally; institutional login remains NOT VERIFIED |
| Foundry Entra | Real credential/token acquisition and service request pass | VERIFIED current CLI/service path; deployment identity/expiry refresh pending |
| Foundry API key | Real authenticated service request passes | VERIFIED current credential/service path; secret custody/rotation pending |
| Text clinical extraction | Live validated medication/investigation result persists/replays; isolated field/evidence/failure cases pass | VERIFIED minimal live path; independent clinical corpus approval pending |
| OP search/exact note | Real SQL/API/browser cases select intended note | VERIFIED clone; institutional connection/contract pending |
| EHIS text/JSONB/source identity | Real retrieval, cursor/table comparison and source preservation pass | VERIFIED clone; no institutional record accessed |
| Legacy NER API | Existing text-scope API tests pass | SYNTHETICALLY VERIFIED provider responses; routes retained |
| Legacy safety API | Existing privacy/validation/API cases pass | SYNTHETICALLY VERIFIED; sole provider remains Foundry |
| Signed-note processing | Real SQL outbox/consumer/idempotency/recovery tests pass | SQL layer VERIFIED; actual broker lifecycle remains NOT VERIFIED |
| Evidence/UTF-16 highlighting | Existing source span, Unicode and export comparisons pass | SYNTHETICALLY VERIFIED clinical fixtures; browser/SQL persistence genuine |
| Compact JSON | Real browser downloads, schema/content/anchor checks pass | VERIFIED browser/SQL with synthetic source/provider |
| Full Audit JSON | Real bytes, repeat SHA and incorrect/cross-subject reference tests pass | VERIFIED scoped layer; stale reference explicitly rejects rather than fabricates |
| FHIR R4 | Real browser export plus existing semantic/resource/reference checks pass | VERIFIED transport/SQL; fixture semantics are synthetic, not clinical signoff |
| CSV | Real downloads, escaping/content and matching UUIDv5 identities pass | VERIFIED transport/SQL; no schema/ID change |
| Session expiry/logout | 104-test suite and real Chromium 401 DOM/cache clearing pass | SYNTHETICALLY VERIFIED session contract; real portal refresh/logout pending |
| Audit ledger | Real encrypted SQL backup/restore, secondary-key and fresh-process recovery pass | VERIFIED test infrastructure; Production key custody/replicas pending |
| Structured failures/persistence | Existing SQL rollback, fault recovery and explicit API-error cases pass | VERIFIED SQL and SYNTHETICALLY VERIFIED controlled faults |
| Writeback-disabled default | Defaults remain false; published process explicitly disabled | VERIFIED configuration/API behavior; no institutional mutation occurred |
| V2 exact-note safeguards | Native IDs/types, target/conflict/timestamp/rollback/concurrency cases pass | VERIFIED shipped-contract clone; independent direct-DML control FAILED |

## Per-test evidence

`PER_TEST_EVIDENCE.csv` records exact identifier, run, layer, environment, synthetic data, provider mode, result, classification, evidence path and limitation. TRX rows also retain their unique test ID: two theory cases share a truncated display name and remain separate records. It retains available baseline/intermediate/final/live TRX results and final frontend JSON cases, plus manual infrastructure checks. Composite SQL/browser cases may contain isolated provider/auth/clock assertions; VERIFIED refers to the actual infrastructure boundary, not institutional approval. Skipped rows identify the intended layer and explicitly record that no provider was invoked.

Earlier frontend runs retain aggregate 104-pass logs; their test files and lock graph were unchanged, so their identifiers are cross-referenced to the final JSON inventory and marked accordingly. Some early unstructured/overwritten/interrupted reports do not preserve per-case timings; no missing timings or results are fabricated. Final complete reports are retained and fingerprinted.
