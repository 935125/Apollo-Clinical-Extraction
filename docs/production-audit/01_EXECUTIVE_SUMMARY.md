# Apollo production readiness audit — executive summary

Audit date: 7 December 2026 (Asia/Calcutta). Repository: D:/AI Extraction, branch main, commit 51517814d8ea836762819821cb2b2a604d70c064. The initial worktree was clean. This audit creates reports only; no application fixes, migrations, hospital connections, hospital writes, or live inference were performed.

**NO-GO — Production deployment blocked.** Both the writeback-disabled and writeback-enabled scenarios are NO-GO. Disabling writeback does not resolve the entitlement bypass, production authentication gap, failed regression, or missing clinical and database qualification. Enabling it additionally exposes the direct-DML bypass of the controlled procedure boundary.

## Findings and verification

| Priority | Count | Meaning |
|---|---:|---|
| P0 Critical | 2 | Optional encounter authorization; direct hospital output updates bypass V2 safeguards |
| P1 High | 7 | Production authentication, encryption-key validation, EHIS regression, disabled worker, migration runner defects, absent mandatory CI qualification |
| P2 Medium | 11 | Privilege hardening, deployment compatibility, clinical feedback, session privacy, readiness, isolation, resource bounds, reconciliation, container storage, identifier screening, export audit-reference stability |
| P3 Low | 1 | Unreachable legacy frontend workflow and overlapping implementations |
| P4 Improvement | 0 | No separately counted optional improvements |
| **Total** | **21** | Root causes consolidated in report 02 |

These counts describe findings, not twenty-one independently reproduced runtime failures. Confidence and scenario applicability are recorded individually. In particular, the migration transaction failure needs disposable-database reproduction; the container finding needs a Docker rehearsal. Operational verification gaps are tracked separately and are not invented defects.

| Check | Actual result |
|---|---|
| SDK / runtime | .NET SDK 10.0.403; .NET / ASP.NET runtime 10.0.14 |
| Frontend tools | Node 24.12.0; npm 11.6.2 |
| Locked NuGet restore | Passed outside sandbox; serial MSBuild retry; exit 0 |
| Debug / Release compilation | Both passed; 0 warnings, 0 errors; exit 0 |
| Backend tests | **296 passed, 1 failed, 109 skipped; total 406; exit 1** |
| npm ci | Passed outside sandbox; 476 packages added; exit 0 |
| Angular production build | Passed; initial 275.14 kB, estimated transfer 73.78 kB; no reported budget warnings |
| Angular tests | 97 passed across 3 files; exit 0; jsdom printed an unimplemented Window.confirm diagnostic |
| Dependency advisories | npm audit: 0 known vulnerabilities; NuGet: no vulnerable packages reported for either project |
| Release publication | Passed to isolated temporary directory; expected Angular assets present in wwwroot |
| PostgreSQL / hospital / browser / live Foundry | Not executed; required approved environments and opt-ins absent |

The failed case is EhisRecommendationTextTests.NoteEnvelope_ReturnsOnlyEnteredText(isJsonb: False): a JSON note envelope stored in a text column is returned as its serialized envelope instead of its clinical text. The integration counterpart is skipped, not passed.

## Principal release blockers

1. APOLLO-P0-001: AccessView empty/none removes subject-to-note entitlement checks; the deployed V2 proposal also skips its entitlement check if the view is absent. Knowing an OP/note identifier is not authorization.
2. APOLLO-P0-002: The hospital role receives direct UPDATE on output columns. No shipped database trigger or RLS policy forces those updates through V2. Direct SQL can overwrite a conflicting extraction and change timestamps without the procedure's checks. This is a database capability defect; no unsafe hospital operation was attempted.
3. APOLLO-P1-001: Production workspace routes require ApolloDoctor cookies; both session-issuing endpoints are Development-only. Institutional bearer authentication has no implemented cookie exchange, and the default standalone clinical entitlement adapter denies every request.
4. APOLLO-P1-002/003: Blank ledger key material selects process-local encryption, and an EHIS source-format regression fails an executed test.
5. APOLLO-P1-004/005/006/007: Signed-note processing cannot run; the CLI migration runner omits V0013 and mixes transaction ownership; CI does not provision or require the database/browser safety suites.

Foundry enforcement is a strength: one registered runtime extraction provider, HTTPS Azure-host endpoint checks, strict structured output, model checks, bounded retry/deadline handling, source validation, and no discovered alternative-provider fallback. This is supported by offline tests and source review, not by a successful live deployment call. The signed-note consumer uses the same workflow when invoked, but its registered hosted worker never invokes it.

Clinical safety is **not qualified**. Synthetic grounding and export tests pass, but production-model accuracy, multilingual privacy/clinical performance, live deployment provenance, and clinician acceptance are unverified. The active workspace obscures partial validation details. Database integrity is **not qualified**: application row locking and readback controls exist, while database-level bypasses and missing integration execution prevent a safety sign-off. Security/privacy is **blocked**, despite passing offline JWT/rate-limit tests and clean advisory scan results.

## Evidence scorecard

Scores measure readiness evidence, not clinical accuracy or compliance. Each score is implementation evidence (0–40) + executed verification (0–35) + operational qualification (0–25). Missing operational evidence earns zero; no category is represented as fully verified. Weights are those requested in the audit brief. Scores are review judgments, not statistical estimates.

| Category | Weight | Implementation | Executed | Operational | Score / 100 | Status / evidence |
|---|---:|---:|---:|---:|---:|---|
| Clinical safety and data integrity | 15% | 28 | 20 | 0 | 48 | Partial; synthetic validators, failed EHIS regression, no clinical sign-off |
| Application security and privacy | 15% | 24 | 22 | 0 | 46 | Blocked; entitlement bypass, production identity incomplete |
| Hospital EHIS integration and writeback | 15% | 18 | 5 | 0 | 23 | Blocked; P0 findings, database suites skipped |
| Microsoft Foundry enforcement | 10% | 40 | 33 | 0 | 73 | Offline invariant verified; live identity/model unverified |
| Backend quality | 10% | 31 | 28 | 0 | 59 | Builds pass; regression/worker/configuration defects |
| PostgreSQL and migrations | 10% | 25 | 5 | 0 | 30 | Source reviewed; no fresh/upgrade execution |
| Frontend quality | 5% | 30 | 32 | 0 | 62 | Build and 97 tests pass; browser and production identity absent |
| Testing and regression coverage | 10% | 25 | 20 | 0 | 45 | 1 backend failure; 109 skipped |
| Deployment readiness | 5% | 24 | 25 | 0 | 49 | Published assets verified; no deployment/restore rehearsal |
| Reliability and observability | 5% | 20 | 8 | 0 | 28 | Bounded inference; worker/reconciliation/monitoring gaps |
| **Weighted overall** | **100%** | | | | **45.2** | **NO-GO; unresolved mandatory gates override scores** |

## Remediation order and outstanding evidence

First close both P0 boundaries and implement production clinician authentication. Then validate persistent encryption keys, fix EHIS envelope handling, repair the migration runner and required signed-note processing, and enforce CI safety gates. Follow with privilege/identity/resource/readiness fixes and clinical UI/reconciliation work. Report 09 lists dependencies, affected files, effort ranges, and acceptance criteria.

Before either release scenario: execute the corrected required tests, fresh and upgrade migrations, production authentication/entitlement flows, synthetic browser tests, approved live synthetic Foundry qualification, clinician-reviewed safety cases, backup restoration and deployment rollback, proxy/TLS and secret injection checks, load/soak tests, and operational alerting. Before writeback activation additionally prove all V2 role/ACL/fingerprint, stale-source/conflict/idempotency/timestamp, isolation/concurrency and uncertain-commit cases on a disposable clone and obtain hospital DBA/business approval. Production identity, secret validity, retention, AI data-processing governance, and formal clinical/security/operational approvals were not supplied.

## Reports

- [02 Complete issue register](02_COMPLETE_ISSUE_REGISTER.md)
- [03 Security](03_SECURITY_AUDIT.md)
- [04 Database and EHIS](04_DATABASE_AND_EHIS_AUDIT.md)
- [05 Foundry and clinical safety](05_FOUNDRY_AND_CLINICAL_SAFETY_AUDIT.md)
- [06 Frontend and backend](06_FRONTEND_AND_BACKEND_AUDIT.md)
- [07 Build and tests](07_BUILD_AND_TEST_REPORT.md)
- [08 Deployment checklist](08_PRODUCTION_DEPLOYMENT_CHECKLIST.md)
- [09 Remediation plan](09_PRIORITIZED_REMEDIATION_PLAN.md)
- [10 Final decision](10_FINAL_GO_NO_GO_DECISION.md)
- [11 Coverage and traceability](11_AUDIT_COVERAGE_AND_TRACEABILITY.md)
