# APOLLO CLINICAL EXTRACTION — STAGE 21 / 21.1 AUTHORITATIVE VERIFICATION & HANDOFF

**Date:** December 1, 2026  
**Versioned Handoff Package:** `D:\Apollo_Database_Handoff_Stage21_1_Verified`  
**Preserved Stage 20.1 Handoff (Unchanged):** `D:\Apollo_Database_Handoff_Stage20_Verified`  
**Git Baseline Commit:** `e4a5de6473e718a287b9591fb3c90eb0dd477e5e` (exact tested working tree indexed in `source-manifest.sha256.json`)

> **FINAL CLASSIFICATION: OFFLINE ENGINEERING VERIFIED — HOSPITAL PRODUCTION ACTIVATION BLOCKED**

---

## 1. Executive Summary & Documentation Reconciliation

This document is the single authoritative verification and handoff record for **Stage 21** (EHIS stored-procedure write-back integration & V1 multi-row/timestamp refusal) and **Stage 21.1** (configuration & cross-platform path hardening).

- **Superseded Root Reports Archived Verbatim (Not Deleted):** Moved intact with original filenames under [docs/archive/stage21-1-superseded/](archive/stage21-1-superseded/README.md):
  - `APOLLO_STAGE21_1_FINAL_HONEST_REPORT.md` (SHA-256: `c9ca390f37d552f9ebf723aa8e5067ed14fa43544ec38a84c6a5f9a3a6662cc3`)
  - `STAGE_21_1_COMPLETION_SUMMARY.md` (SHA-256: `04ae61397a2bb6e04df360d5e06c0afc3ef5ef568348d2708ec2be1baa882137`)
  - `STAGE_21_1_HONEST_FINAL_STATUS.md` (SHA-256: `86eec20c83507b2fc9ad5f734c1bd87c751ccbe1818356a98478088197e8ef12`)
- **Older `docs/` Stage 21.1 Verification Documents Marked `SUPERSEDED`:**
  - [APOLLO_STAGE21_1_CONFIGURATION_HARDENING.md](APOLLO_STAGE21_1_CONFIGURATION_HARDENING.md)
  - [APOLLO_STAGE21_1_CORRECTED_VERIFICATION.md](APOLLO_STAGE21_1_CORRECTED_VERIFICATION.md)
  - [APOLLO_STAGE21_1_FINAL_VERIFICATION_REPORT.md](APOLLO_STAGE21_1_FINAL_VERIFICATION_REPORT.md)
  - [APOLLO_STAGE21_1_HANDOFF.md](APOLLO_STAGE21_1_HANDOFF.md)
- **Companion Authoritative Stage 21 Technical & DBA Documents:**
  - [APOLLO_STAGE21_EHIS_PROCEDURE_INTEGRATION.md](APOLLO_STAGE21_EHIS_PROCEDURE_INTEGRATION.md)
  - [APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md](APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md)

---

## 2. Authoritative Full Regression Result

- **Authoritative TRX Evidence:** [docs/stage21-evidence/trx/stage21-full-regression.trx](stage21-evidence/trx/stage21-full-regression.trx)
- **Execution Window:** `2026-12-01 17:56:13` – `18:00:21 IST` (compiled and executed **after** every Stage 21 and Stage 21.1 file edit)
- **Result:** **477 total, 463 passed, 0 failed, 14 skipped** (serial execution, `APOLLO_WORKSPACE_BROWSER=1`, offline PostgreSQL `cx_audit_test`, offline Foundry stub, **0 paid Microsoft Foundry calls**)
- **Targeted Release Verification (`-c Release --no-build`):** **23 total, 23 passed, 0 failed, 0 skipped** (`Stage21ProcedureTests` 5/5, `Stage20WriteBackTests` 9/9, `Stage201ClosureTests` 9/9)
- **Frontend Verification:** `npx tsc --noEmit` (`0` errors), Vitest `87/87` passed, `npm run build` clean production bundle, Playwright browser suites `6/6` passed ([browser-checks.json](stage21-evidence/browser-checks.json): `41/41` checks, `paidFoundryCalls: 0`, `exportInferenceCalls: 0`)

### Key Suite Coverage Inside `stage21-full-regression.trx`

| Suite | Total | Passed | Failed | Notes |
|---|---:|---:|---:|---|
| `Stage21ProcedureTests` | 5 | 5 | 0 | V1 multi-row/`updateddate`/refusal + V2 exact-note/fault/security + 5-line E2E |
| `Stage20WriteBackTests` | 9 | 9 | 0 | EHIS refcursor, triggers, stale guards, PHI redaction, conflicts |
| `Stage201ClosureTests` | 9 | 9 | 0 | Documented ingredient identity + 5-line 6-fact closure |
| `Stage9EmrTests` | 11 | 11 | 0 | Exercises Stage 21.1 `EmrAdmin.cs` & cross-platform path resolution |
| `Stage8ConfigurationTests` | 8 | 8 | 0 | Verifies runtime configuration precedence & binding |
| `WorkspaceCloudAuthorizationTests` | 10 | 10 | 0 | Verifies synthetic vs real-patient cloud authorization boundaries |
| `ClinicalWorkspaceBrowserTests` (`Playwright`) | 6 | 6 | 0 | Production Angular UI, Stage 18/19/20/21 flows, 0 export inference calls |
| Opt-in Live / Sealed / Retained Gates | 14 | 0 | 0 | Explicitly **Skipped** (`NotExecuted`) to enforce 0 paid Foundry calls |

---

## 3. Cryptographic SHA-256 Provenance

All digests below were computed from the exact tested assemblies, source snapshot, and evidence artifacts without recompiling or mutating tested binaries:

| Artifact | Path | Bytes | Last Write (IST) | SHA-256 |
|---|---|---:|---|---|
| **Tested Debug Backend DLL** | `backend/bin/Debug/net10.0/Apollo.Backend.dll` | 2,027,520 | `2026-12-01 17:54:50` | `df69c5497d803a134aa5fb2fda3b499f3e4a64244250cbf147271d0f60949a66` |
| **Tested Debug Tests DLL** | `backend/tests/bin/Debug/net10.0/Apollo.Backend.Tests.dll` | 1,597,952 | `2026-12-01 17:54:54` | `f335202f1db9f81cb59aa378787bde0252aa6cbb852068d8e6664d26e851b02a` |
| **Tested Release Backend DLL** | `backend/bin/Release/net10.0/Apollo.Backend.dll` | 1,915,904 | `2026-12-01 17:55:02` | `53b8f1defe6c6b4635be13ac88d5cd296617101e5e2687fbff3f0d5d5ed73514` |
| **Tested Release Tests DLL** | `backend/tests/bin/Release/net10.0/Apollo.Backend.Tests.dll` | 1,451,520 | `2026-12-01 17:55:05` | `879d7282bdc4dc149b24f501e3dbe71a45121433a4640c6bdd57ccb4d2dfffa8` |
| **Full Regression TRX** | `docs/stage21-evidence/trx/stage21-full-regression.trx` | 1,254,528 | `2026-12-01 18:00:21` | `84b741604ed35b55fb4bcceada575e4f861fa97efc127dc0996ee9fc063c1396` |
| **Playwright Browser Checks** | `docs/stage21-evidence/browser-checks.json` | 1,851 | `2026-12-01 17:58:30` | `2ed6ac3576740621b5337bdf6eacc629a7eb48fdad6c5893935860fad2e57a78` |
| **Foundry Config Resolution (Redacted)** | `docs/stage21-evidence/foundry-config-resolution.json` | 1,356 | `2026-12-01 18:16:44` | `f1beba16d92a921cd146c2e79e6d89e8ff769b5186b7fa6047ac243fc0f27e6d` |
| **Final Source Manifest (259 files)** | `docs/stage21-evidence/source-manifest.sha256.json` | 81,711 | `2026-12-01 18:17:50` | `ca9f3efe0220b11c96d7f7bc85080730f76413cdb8b0f1d5815827a1453e3bd2` |
| **Stage 20.1 Handoff `MANIFEST.md` (Preserved Untouched)** | `D:\Apollo_Database_Handoff_Stage20_Verified\MANIFEST.md` | 4,065 | `2026-12-01 17:16:52` | `1ad604ebb60db84de2322dad5a4cb39b433ee0112e586386a92430b224fb80fa` |

---

## 4. Externalized Foundry Runtime Configuration Verification (Redacted)

Evidence artifact: [docs/stage21-evidence/foundry-config-resolution.json](stage21-evidence/foundry-config-resolution.json)

- **Committed Configuration Sanitization:** `backend/appsettings.json` (`Endpoint: ""`, `DeploymentName: ""`) and `backend/appsettings.Development.json` (`Endpoint: ""`, `Deployment: ""`) contain zero hardcoded endpoints, deployment names, or secrets.
- **Approved Runtime Resolution Precedence (`LocalDevelopmentConfiguration.cs` & `FoundryOptions`):**
  1. `Foundry:Endpoint` resolved from approved runtime configuration layer (`LocalDevelopmentDotEnv`, below `UserSecrets` and `EnvironmentVariable`): **`endpointResolved: true`**, **`endpointValidHttpsUri: true`**, **`endpointScheme: "https"`**.
  2. `Foundry:EffectiveDeployment` resolved from approved runtime configuration layer (`LocalDevelopmentDotEnv`): **`effectiveDeploymentResolved: true`**.
  3. **Zero secrets, keys, tokens, URLs, or deployment identifiers were logged or exported** (`secretsLogged: false`, `paidFoundryCalls: 0`, `EnvSecretLeaks: 0` in the handoff package).
  4. `Stage8ConfigurationTests`: **8/8 passed** inside `stage21-full-regression.trx`.

---

## 5. Safety, Preservation & Activation Blockers

- **No Clinical Logic Modified:** Reconciliation only archived/marked superseded docs, computed provenance hashes, verified runtime config resolution, and packaged the tested snapshot.
- **Running Services Untouched:** PostgreSQL (`PID 10768`, port `5432`), Angular dev server (`PID 15860`, port `4200`), and Apollo backend (`PID 28072`, ports `5000`/`8000`) remained running without restart.
- **Hospital Write-Back Remains Disabled:** `SourceKind = "Wards"`, `Ehis:MappingApproved = false`, `Ehis:ProcedureReadOnlyApproved = false`, `WriteBack:Enabled = false`, `WriteBack:ApprovedDefinitionSha256 = ""`, `WriteBack:AllowPartiallyVerified = false`, `CloudProcessingApproved = false`.
- **Stage 20.1 Handoff Preserved Unchanged:** `D:\Apollo_Database_Handoff_Stage20_Verified` was never modified (`MANIFEST.md` timestamp `2026-12-01 17:16:52`, SHA-256 `1ad604ebb60db84de2322dad5a4cb39b433ee0112e586386a92430b224fb80fa`).
- **Hospital Production Activation Remains BLOCKED** pending:
  1. Permanent exclusion of supplied V1 multi-row/`updateddate`-mutating procedure (`sp_update_opemrnotes_nlp_ai_extraction`).
  2. DBA execution of read-only metadata/trigger preflight (`STAGE21__metadata_READ_ONLY.sql`).
  3. DBA review, staging deployment, and SHA-256 pinning of exact-note V2 (`STAGE21__exact_note_v2_REVIEW_ONLY.sql`) with `SECURITY INVOKER` and `REVOKE ALL ... FROM PUBLIC`.
  4. Separate restricted reader and column-only `UPDATE(ai_extraction_fields)` writer roles plus approved `ehis.apollo_clinical_access` entitlement view.
  5. Institutional cloud PHI processing sign-off (`CloudProcessingApproved` + `CloudApprovalReference`).
