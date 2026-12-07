# Remediation summary

7 December 2026; main at 51517814d8ea836762819821cb2b2a604d70c064, uncommitted remediation. This is implementation plus isolated verification, not production approval. The 11 pre-existing audit reports were retained.

All 13 scoped areas received application/test/configuration/documentation work. Production identity and subject mapping remain partial because the institution explicitly has no approved contract. Five additional areas have completed independently safe code changes but require infrastructure, resource-load or clinical qualification. No entire workstream is abandoned as blocked; this does not close the original 21-issue register.

```text
Total scoped workstreams: 13
Fixed and verified: 6
Fixed - verification pending: 5
Already resolved: 0
Partially resolved: 2
Blocked: 0
Not applicable: 0
Unresolved: 0
```

| ID | Issue | Severity | Final status | Regression verification |
|---|---|---|---|---|
| FIX-01 | Patient entitlement validation | Critical | FIXED — VERIFICATION PENDING | RemediationAccessTests (6 passed); existing isolated workspace and cross-user tests pass |
| FIX-02 | Production authentication | High | PARTIALLY RESOLVED | RemediationIdentityTests (5 passed): real signed synthetic JWT success, wrong issuer/audience/signature, malformed/expired token, absent credentials, unapproved mapping, Production isolation and protected Development-cookie denial |
| FIX-03 | Clinical subject mapping | High | PARTIALLY RESOLVED | The 5 shared identity tests pass, including missing, duplicate, inactive and ambiguous claims, role escalation and mapping-claim forgery |
| FIX-04 | Ledger encryption validation | High | FIXED AND VERIFIED | RemediationLedgerKeyTests (9 passed), including 7 invalid-key cases, ciphertext round trip/tampering/wrong-key/AAD/truncation/old-key rotation and a new independent dotnet test-host process reading persisted synthetic ciphertext |
| FIX-05 | EHIS message parsing | High | FIXED AND VERIFIED | The original failing NoteEnvelope_ReturnsOnlyEnteredText(isJsonb: False) now passes unchanged |
| FIX-06 | Signed-note worker | High | FIXED — VERIFICATION PENDING | RemediationWorkerTests (3 passed): actual hosted-loop publication/retry/recovery, duplicate delivery admission, restart/stop and disabled no-dependency behavior |
| FIX-07 | Tests and release qualification | High | FIXED — VERIFICATION PENDING | Final clean builds pass; backend 451 total / 342 passed / 0 failed / 109 skipped in each configuration |
| FIX-08 | Partial clinical result handling | Medium | FIXED AND VERIFIED | Angular suite 104 passed |
| FIX-09 | Session data cleanup | Medium | FIXED AND VERIFIED | Three session-safety service tests and workspace expiration/cancellation tests pass within 104 Angular tests |
| FIX-10 | PDF processing safety | Medium | FIXED — VERIFICATION PENDING | Three PDF safety cases pass, exercising valid real subprocess parsing, invalid/empty/size/text/page boundaries, bounded admission, timeout/cancellation and capacity reuse |
| FIX-11 | Multilingual privacy screening | Medium | FIXED — VERIFICATION PENDING | RemediationPrivacyTests: 7 passed |
| FIX-12 | Export and audit integrity | Medium | FIXED AND VERIFIED | Export group: 40 total, 37 passed, 0 failed, 3 PostgreSQL skipped |
| FIX-13 | Legacy cleanup and documentation | Low | FIXED AND VERIFIED | Active PortalShell/single ClinicalWorkspace route traced; no routes or public legacy APIs removed |

Clean Debug and Release builds: zero warnings/errors. Each backend run: 451 total, 342 passed, 0 failed, 109 skipped. Angular: 104 passed, 0 failed, 0 skipped across four files. Isolated Chromium UI safety and actual Production HTTPS published-artifact startup passed. Dependency advisory scans reported no known vulnerabilities; manifests and lockfiles were unchanged.

The original EHIS text-envelope failure is fixed. Of the 296 baseline passing cases, 295 remain passing by the same test name; one unsafe unrelated-JSON-as-clinical-text case was deliberately replaced by rejection coverage. There are 46 newly named passing cases, including the artifact smoke test. Net discovered backend cases increased from 406 to 451, frontend from 97 to 104. The historical skipped no-entitlement success test was replaced by a fail-closed regression.

The actual publish smoke discovered and corrected a second defect: fallback authorization blocked public Angular assets in Production. Static assets now run after HTTPS/security-header checks and before authentication; API authorization remains enforced. PDF parsing additionally gained a verified managed-heap ceiling after resource review. A final clinical negative case also exposed over-broad salutation case folding on MR imaging; case folding was narrowed and the regression retained. An isolated-output publish also exposed nested old build trees containing Development settings; explicit bin/obj/dist exclusions and recursive artifact assertions now prevent that packaging leak. Final complete builds/tests were rerun after these corrections.

Application/project: **CONDITIONAL PASS**. Production with writeback disabled: **NO-GO**. Production with writeback enabled: **NO-GO**. No database schema, procedure, privilege or ownership changes were made; no hospital writes, live provider calls, production migration, commit, push or deployment occurred. Hospital writeback and automatic worker activation remain disabled.

See [the complete fix register](02_COMPLETE_FIX_REGISTER.md), [verification evidence](05_BUILD_AND_TEST_RESULTS.md) and [remaining blockers](07_REMAINING_DATABASE_AND_EXTERNAL_BLOCKERS.md).
