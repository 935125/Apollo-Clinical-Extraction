# APOLLO CLINICAL EXTRACTION — STAGE 21
## EHIS Stored Procedure Integration (`sp_update_opemrnotes_nlp_ai_extraction` Assessment & Exact-Note V2 Architecture)

> **DEPLOYMENT STATUS: LIVE HOSPITAL WRITE-BACK REMAINS DISABLED (`ClinicalWorkspace:WriteBack:Enabled = false`).**
>
> All verification in this document was executed strictly against **isolated synthetic PostgreSQL schemas/roles** (`cx_audit_test`) and **offline Microsoft Foundry stubs** (`0` paid Foundry calls). No hospital database, role, grant, procedure, or verified Stage 20.1 archive (`D:\Apollo_Database_Handoff_Stage20_Verified`) was modified.

---

## 1. Supplied V1 Procedure Definition and Signature

The hospital DBA supplied the following V1 update contract targeting `ehis.opemrnotes_nlp`:

- **Procedure Name:** `ehis.sp_update_opemrnotes_nlp_ai_extraction`
- **Signature:** `ehis.sp_update_opemrnotes_nlp_ai_extraction(IN p_opnumber varchar(50), IN p_ai_extraction_fields jsonb)`
- **Observed Behavior:**
  - Executes `UPDATE ehis.opemrnotes_nlp SET ai_extraction_fields = p_ai_extraction_fields, updateddate = CURRENT_TIMESTAMP WHERE opnumber = p_opnumber`.
  - Emits only `RAISE NOTICE` (no structured `OUT` parameters / result set).
  - The DBA-supplied DDL script also contained `ALTER PROCEDURE ... OWNER TO ...` and `GRANT EXECUTE ... TO PUBLIC`.

**Security & Safety Policy Applied:**
- Apollo **never** executes ownership changes (`ALTER ... OWNER TO`) or `GRANT EXECUTE ... TO PUBLIC`.
- The supplied V1 procedure is **unconditionally refused for exact-note write-back** by `EhisClinicalExtractionStoredProcedureWriter.IsUnsafeSuppliedV1(...)` and `ClinicalExtractionWriteBackService.Capabilities(...)` ([EhisClinicalExtractionStoredProcedureWriter.cs](file:///d:/AI%20Extraction/backend/Workspace/EhisClinicalExtractionStoredProcedureWriter.cs), [ClinicalExtractionWriteBack.cs](file:///d:/AI%20Extraction/backend/Workspace/ClinicalExtractionWriteBack.cs)).
- Zero V1 invocation code exists anywhere in the production assembly (`Apollo.Backend`). V1 was analyzed strictly in an isolated synthetic test fixture (`Stage21ProcedureTests.SectionA_...`).

---

## 2. Target Column Mapping (`ehis.opemrnotes_nlp.ai_extraction_fields`)

- **Approved Target Column:** `ehis.opemrnotes_nlp.ai_extraction_fields` (`jsonb`).
- **Source Column Preserved Read-Only:** `ehis.opemrnotes_nlp.message` (`text`) is never writable by the Apollo write role (`UPDATE(ai_extraction_fields)` column-level grant only).
- **Default Stage 20.1 Source Preserved:** `appsettings.json` continues to default to `"ClinicalWorkspace:SourceKind": "Wards"` (`wards.opnotes.recommendations`), with EHIS read approval and write-back flags all set to `false` ([appsettings.json](file:///d:/AI%20Extraction/backend/appsettings.json)).
- **Runtime Schema Verification:** `EhisRecommendationSource.VerifyTable(...)` ([EhisRecommendationSource.cs](file:///d:/AI%20Extraction/backend/Workspace/EhisRecommendationSource.cs)) confirms the exact column types (`message = text`, `ai_extraction_fields = jsonb`, `id`, `opnumber`, `updateddate`) inside the transaction before reading or writing.

---

## 3. Multi-Row `WHERE opnumber = p_opnumber` UPDATE Conflict

The supplied V1 procedure predicates solely on `WHERE opnumber = p_opnumber` without taking a note identifier (`id`).

1. **Multi-Note Corruption:** In outpatient practice, one `opnumber` frequently has multiple rows in `ehis.opemrnotes_nlp` (initial consultation, addendum, procedure note, cross-specialty note). Invoking V1 writes note 1's clinical extraction into **every** row sharing `p_opnumber`, silently overwriting note 2's `ai_extraction_fields` with wrong medications, investigations, and advice.
2. **Why Application-Side Pre-Checks Are Insufficient:** Checking `COUNT(*) = 1` before calling V1 fails under concurrent writes (TOCTOU race: a second note for `p_opnumber` can commit between the count query and `CALL`), and artificially blocks valid multi-note OP visits.
3. **Synthetic Proof:** `Stage21ProcedureTests.SectionA_SuppliedV1_ContractBinding_MultiRowHazard_UpdatedDateDrift_AndProductionRefusal` reproduced this exact corruption in an isolated synthetic schema (2 rows under `SYN-OP-20`: V1 overwrote both row `'1'` and row `'2'` with row `'1'`'s payload) and proved that Apollo's production `ClinicalExtractionWriteBackService` and `POST /extract` refuse V1 with an explicit multi-row safety block reason.

---

## 4. `updateddate = CURRENT_TIMESTAMP` Impact Analysis

Apollo binds each loaded clinical note to a deterministic source version and durable execution identity:

- `EhisRecommendationSource.Version(...)` ([EhisRecommendationSource.cs](file:///d:/AI%20Extraction/backend/Workspace/EhisRecommendationSource.cs#L24)) hashes `[SystemName, storeIdentity, id, opnumber, sha256(message), updateddate]`.
- `ClinicalWorkspaceEndpoints.ExecutionId(note)` ([ClinicalWorkspaceEndpoints.cs](file:///d:/AI%20Extraction/backend/Workspace/ClinicalWorkspaceEndpoints.cs#L16-L17)) hashes `[..., Uhid, OpNumber, OpNoteId, SourceHash, SourceVersion]`.

Because V1 sets `updateddate = CURRENT_TIMESTAMP`, invoking V1 triggers **five cascading failures**:

1. **False `409 SOURCE_CHANGED`:** Subsequent workspace calls with the loaded note's `SourceVersion` fail concurrency checks even though the clinician never edited `message`.
2. **Broken `ExecutionId` Continuity:** The next reload computes a new `ExecutionId`, detaching the note from its persisted Apollo extraction in `GET /result`.
3. **Duplicate Billable Foundry Inference Risk:** Re-clicking Extract Note after a reload misses durable idempotency and would trigger a redundant Microsoft Foundry request.
4. **In-Transaction & Post-Commit Verification Failure:** `ClinicalExtractionWriteBackService` verifies `Current(readBack)` before and after `COMMIT`; any unexpected `updateddate` mutation causes rollback (`SaveConflict`).
5. **Corrupted Clinical Audit Trail:** Clinician edits to `message` become indistinguishable from automated AI JSONB write-backs.

**Resolution in Proposed V2:** `sp_update_opemrnotes_nlp_ai_extraction_v2` updates **only** `ai_extraction_fields`, preserving `updateddate` and `message` byte-for-byte. Optional DBA timestamp alternatives (dedicated `ai_extraction_updateddate` column or split-version trigger policy) are detailed in [APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md](file:///d:/AI%20Extraction/docs/APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md).

---

## 5. Existing Reader Procedure Integration

Apollo preserves the Stage 20/20.1 read-only EHIS reader integration ([EhisRecommendationSource.cs](file:///d:/AI%20Extraction/backend/Workspace/EhisRecommendationSource.cs)):

- Calls `ehis.sp_get_opemrnotes_nlp(varchar(50), refcursor)` inside a `READ ONLY` transaction using the dedicated `HospitalReadOnly` connection and `ExpectedReadRole`.
- Authorizes every UHID / OP / note row against the DBA-approved entitlement view `ehis.apollo_clinical_access` (`subject_id`, `uhid`, `opnumber`, `opnote_id`).
- Computes cryptographic `SourceStoreIdentity` (`current_database()`, `inet_server_addr()`, `inet_server_port()`, `to_regclass('ehis.opemrnotes_nlp')::oid`) and keeps it server-side (`[JsonIgnore]` on HTTP DTOs) so clients cannot forge or cross-target databases.

---

## 6. Proposed Exact-Note V2 Contract (`sp_update_opemrnotes_nlp_ai_extraction_v2`)

Review-only proposal DDL: [STAGE21__exact_note_v2_REVIEW_ONLY.sql](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE21__exact_note_v2_REVIEW_ONLY.sql)

```sql
ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
    IN  p_note_id           ehis.opemrnotes_nlp.id%TYPE,
    IN  p_opnumber          varchar(50),
    IN  p_subject           uuid,
    IN  p_uhid              text,
    IN  p_expected_message  text,
    IN  p_expected_updated  ehis.opemrnotes_nlp.updateddate%TYPE,
    IN  p_document          jsonb,
    OUT operation_status    text,
    OUT affected_rows       integer
)
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog
```

**In-Procedure Controls:**
- Validates JSONB object shape, `schemaVersion = 'apollo.clinical-extraction.export.v1'`, `source.{opNoteId,opNumber,uhid}`, and non-null `extraction.extractionId`.
- Acquires exact-row lock `WHERE id = p_note_id AND opnumber = p_opnumber FOR UPDATE`.
- Re-verifies exact-note entitlement (`count(*) = 1` in `ehis.apollo_clinical_access`).
- Returns `SourceChanged` (0 rows) if `message` or `updateddate` drifted.
- Returns `AlreadySaved` (0 rows) if `ai_extraction_fields = p_document` (idempotent, no `UPDATE`).
- Returns `SaveConflict` (0 rows) if `ai_extraction_fields IS NOT NULL` with a different document (never overwrites).
- Updates **only** `ai_extraction_fields` where `ai_extraction_fields IS NULL`, raises exception if `ROW_COUNT <> 1`, and returns `Saved` (`affected_rows = 1`).

---

## 7. Npgsql Stored-Procedure Writer Design

Implemented across two hardened services:

1. **`IEhisClinicalExtractionStoredProcedureWriter` / `EhisClinicalExtractionStoredProcedureWriter`** ([EhisClinicalExtractionStoredProcedureWriter.cs](file:///d:/AI%20Extraction/backend/Workspace/EhisClinicalExtractionStoredProcedureWriter.cs)):
   - Exposes `SuppliedV1Name = "sp_update_opemrnotes_nlp_ai_extraction"`, `Name = "sp_update_opemrnotes_nlp_ai_extraction_v2"`, and `IsUnsafeSuppliedV1(...)`.
   - Before every `CALL`, queries `pg_proc` + `pg_attribute` + `pg_type` inside the active transaction to verify:
     - Exactly **one** matching procedure (rejects overloads).
     - `prokind = 'p'`, `NOT prosecdef` (`SECURITY INVOKER`), `has_function_privilege(current_user, oid, 'EXECUTE')`.
     - Zero `PUBLIC` (`grantee = 0`) `EXECUTE` ACLs.
     - Exact `proallargtypes` and `proargmodes` matching native `id` (`text|varchar|int4|int8|uuid`) and `updateddate` (`timestamp|timestamptz`) column types.
     - Exact 64-hex SHA-256 digest match of `pg_get_functiondef(p.oid)` against `ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256`.
   - Invokes `CALL {schema}.sp_update_opemrnotes_nlp_ai_extraction_v2(CAST(@id AS pg_catalog.{idType}), @op, @subject, @uhid, @message, CAST(@version AS pg_catalog.{versionType}), @document, NULL, NULL)` with strict `NpgsqlDbType` bindings (`Text`, `Varchar`, `Uuid`, `Jsonb`) and validates the exact two-column single-row OUT receipt (`operation_status`, `affected_rows`).

2. **`IClinicalExtractionWriteBackService` / `ClinicalExtractionWriteBackService`** ([ClinicalExtractionWriteBack.cs](file:///d:/AI%20Extraction/backend/Workspace/ClinicalExtractionWriteBack.cs)):
   - Exposes `WriteBackCapabilities` via `Capabilities(IConfiguration)` reporting V1 refusal (`SuppliedV1ExactNoteSafe = false`, `SuppliedV1ProductionEligible = false`), V2 configuration state, `SafeWriteBackEligible`, `BlockReason`, and all 9 `SupportedResultStates`: `Saved`, `AlreadySaved`, `Disabled`, `ReviewRequired`, `Unauthorized`, `SourceChanged`, `SaveConflict`, `InvalidExtraction`, `DatabaseUnavailable`.
   - Enforces `IncludeErrorDetail = false`, `LogParameters = false`, `PersistSecurityInfo = false`, `Timeout = 5`, `CommandTimeout = 10`, `SET LOCAL TIME ZONE 'UTC'`, `lock_timeout = '3s'`, `statement_timeout = '10s'`.
   - Verifies restricted role (`current_user == ExpectedWriteRole`, `NOT rolsuper`, `NOT rolbypassrls`), exact `StoreIdentity`, column-only `UPDATE(ai_extraction_fields)` privilege, no `INSERT`/`DELETE`/`TRUNCATE`, row-locked `FOR UPDATE` freshness, pre-commit read-back verification, uncertain-commit handling (`Committed = null` on `COMMIT` exceptions), and post-commit visibility confirmation.
   - Redacts all database error payloads so PHI/JSON payloads never leak into receipts or logs.

---

## 8. Dependency Injection Registration

Registered in [Program.cs](file:///d:/AI%20Extraction/backend/Program.cs#L79-L85):

```csharp
builder.Services.AddSingleton<IRecommendationSource>(sp => sp.GetRequiredService<IConfiguration>()["ClinicalWorkspace:SourceKind"] switch {
    "EhisProcedure" => new EhisRecommendationSource(sp.GetRequiredService<IConfiguration>()),
    null or "Wards" => new HospitalRecommendationSource(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>()),
    _ => throw EhisRecommendationSource.Unverified()
});
builder.Services.AddSingleton<IEhisClinicalExtractionStoredProcedureWriter, EhisClinicalExtractionStoredProcedureWriter>();
builder.Services.AddSingleton<IClinicalExtractionWriteBackService, ClinicalExtractionWriteBackService>();
```

---

## 9. Canonical JSON Validation & Persistence Sequence

Every hospital save strictly enforces the end-to-end persistence chain:

1. **Foundry Primary Execution & Grounding Validation:** `ExtractionWorkflow.ExtractAndSaveAsync(..., foundryOnly: true, sourceIdentity: provenance)` executes Microsoft Foundry (no silent fallback) and validates every entity against exact source text spans.
2. **Apollo PostgreSQL Persistence First:** Extraction and provenance are durably persisted to Apollo's PostgreSQL store before any hospital write-back is attempted.
3. **Canonical Projection & Schema Validation:** `ClinicalExportProjection.Build(...)` projects the persisted Apollo record to `apollo.clinical-extraction.export.v1` (with `null` for undocumented attributes — never UI `_` placeholders), and `ClinicalExportFormats.Render(..., "json", maxBytes)` validates consistency and evaluates the versioned JSON Schema before opening any hospital DB connection.
4. **Partial-Verification Gate:** If `VerificationStatus == "partially_verified"` and `AllowPartiallyVerified == false`, returns `ReviewRequired` without touching the hospital DB.
5. **Hospital V2 Transaction & Dual Read-Back:** Executes V2 inside a `ReadCommitted` transaction, verifies pre-commit read-back, commits, and confirms post-commit visibility.
6. **Partial-Failure Isolation:** If the hospital DB is disabled, unreachable, timed out, or rejected, the persisted Apollo extraction, five-category UI display, and JSON/FHIR/CSV downloads remain intact without retrying billable inference.

---

## 10. Extraction Completion Trigger & Export Read-Only Separation

- **Trigger Point (`POST /api/v1/emr/clinical-workspace/extract`):** [ClinicalWorkspaceEndpoints.cs](file:///d:/AI%20Extraction/backend/Workspace/ClinicalWorkspaceEndpoints.cs#L42-L60) invokes `CompleteHospitalSave(...)` immediately after Apollo persistence completes and returns `WorkspaceResult` containing both `Extraction` and `HospitalSave` (`ClinicalJsonSaveReceipt`).
- **Read-Only Exports (`GET /api/v1/emr/clinical-workspace/extractions/{extractionId}/export?format=json|fhir|csv`):** Strictly reuse the persisted Apollo extraction; perform **0 Microsoft Foundry calls** and **0 hospital write-back procedure calls**.
- **Legacy Endpoint Compatibility (`POST /api/v1/emr/clinical-workspace/extractions/{extractionId}/save-json`):** [ClinicalJsonSaveEndpoints.cs](file:///d:/AI%20Extraction/backend/Workspace/ClinicalJsonSaveEndpoints.cs) returns `410 Gone` (`Hospital saving is handled by Extract Note.`) unless `download=true`, in which case it delegates purely to read-only JSON export with no writer dependency.
- **Angular UI Separation:** [clinical-workspace.ts](file:///d:/AI%20Extraction/frontend/src/app/workspace/clinical-workspace.ts) displays `status()`, `hospitalMessage()` (`.hospital-status`), and `exportMessage()` (`.export-feedback`) independently so hospital write-back receipts appear upon Extract Note completion and download feedback remains independent.

---

## 11. Hospital Authorization, Least-Privilege Grants & Cloud Processing Controls

| Gate | Configuration Key | Production Default | Enforcement |
|---|---|---|---|
| Source Mode | `ClinicalWorkspace:SourceKind` | `"Wards"` | Must explicitly opt into `"EhisProcedure"`. |
| EHIS Mapping & Reader | `ClinicalWorkspace:Ehis:MappingApproved`, `ProcedureReadOnlyApproved`, `ApprovalReference`, `ExpectedReadRole` | `false`, `false`, `""`, `""` | Fail-closed `503 EHIS_SOURCE_NOT_VERIFIED` if any unset. |
| Hospital Write-Back | `ClinicalWorkspace:WriteBack:Enabled`, `DbaApprovalReference`, `ExpectedWriteRole`, `Procedure`, `ApprovedDefinitionSha256` | `false`, `""`, `""`, `"sp_update_opemrnotes_nlp_ai_extraction_v2"`, `""` | Fail-closed `Disabled`; writer role must differ from reader role; column-only `UPDATE(ai_extraction_fields)`. |
| Partial Review Policy | `ClinicalWorkspace:WriteBack:AllowPartiallyVerified` | `false` | Blocks `partially_verified` writes with `ReviewRequired`. |
| Cloud Inference Governance | `ClinicalWorkspace:CloudProcessingApproved`, `AllowVerifiedSyntheticFoundry`, `CloudApprovalReference` | `false`, `false`, `""` | Returns `403 CLOUD_PROCESSING_NOT_APPROVED` for live notes until institutional sign-off. |
| CSRF & Auth | `DoctorEmr` policy + `EmrAuth.CheckCsrf` | Required | Enforced on all `POST` workspace routes. |

---

## 12. Isolated Synthetic PostgreSQL Test Evidence (`Stage21ProcedureTests.cs`)

All Stage 21 test scenarios were implemented in [Stage21ProcedureTests.cs](file:///d:/AI%20Extraction/backend/tests/Stage21ProcedureTests.cs) using uniquely named temporary schemas and restricted non-login roles inside `cx_audit_test` (zero touches to any hospital instance):

| Test Suite / Method | Section Coverage | Key Verified Behaviors | Result |
|---|---|---|---|
| `SectionA_SuppliedV1_ContractBinding_MultiRowHazard_UpdatedDateDrift_AndProductionRefusal` | **12A (All 9 V1 checks)** | Valid/null/malformed JSONB binding; single-row V1 update; **multi-row OP hazard reproduced** (row `'2'` overwritten when updating OP); non-existent OP (`0` rows); `updateddate` drift mutating `SourceVersion` & `ExecutionId`; `WriteBackCapabilities` reports `SuppliedV1ExactNoteSafe = false` & refuses V1 across service and `POST /extract`. | **PASSED** (Debug & Release) |
| `SectionB_ProposedV2_SingleAndMultiNote_IdentityRejection_AndStaleGuards` | **12B (Row targeting, identity & staleness)** | Single-note OP update preserves `message` & `updateddate`; multi-note OP updates **only** selected note leaving sibling `NULL`; rejects wrong note ID, wrong OP, wrong UHID (`InvalidExtraction`), unauthorized clinician (`Unauthorized`), mid-extraction `message` edit (`SourceChanged`), and timestamp-only `updateddate` edit (`SourceChanged`). | **PASSED** (Debug & Release) |
| `SectionB_ProposedV2_CommitException_LockTimeout_ReadBackMismatch_SchemaFailure_AndPartialPolicy` | **12B (Faults, concurrency & policies)** | `partially_verified` blocked when `AllowPartiallyVerified = false` (`ReviewRequired`); schema failure blocked before DB touch (`InvalidExtraction`); silent read-back mismatch rolled back (`SaveConflict`); real `FOR UPDATE` contention hits 3s `lock_timeout` (`DatabaseUnavailable`, `Committed = false`); real `DEFERRABLE INITIALLY DEFERRED` `COMMIT` trigger exception sets `Committed = null` and confirms rollback. | **PASSED** (Debug & Release) |
| `SectionB_ProposedV2_ProcedureSecurityPreflight_RejectsPublicGrant_SecurityDefiner_WrongSha_AndOverloads` | **12B (Procedure security preflight)** | Fails closed (`DatabaseUnavailable`, `ai_extraction_fields = NULL`) on tampered `ApprovedDefinitionSha256`, `GRANT EXECUTE ... TO PUBLIC`, `SECURITY DEFINER`, and overloaded procedure name. | **PASSED** (Debug & Release) |
| `SectionC_EndToEnd_MandatoryFiveLineNote_SavesAtExtractCompletion_AndExportsMakeZeroModelOrSaveCalls` | **12C (End-to-end 5-line note)** | Mandatory 5-line note extracts exact **6 grounded facts** `(Medications=1, Investigations=1, FollowUps=0, CareAdvice=3, Other=1)` (`GABAPIN 300 mg`, null route/dose, `one month`; `MRI LS spine` `report_reviewed`, null result; `Left S1 root block` `under_consideration` + `if leg pain persists`; no `_` placeholders); counting spy proves **1 Foundry call + 1 V2 save** at Extract Note and **0 extra calls** across JSON, FHIR, and CSV downloads; offline hospital DB failure preserves Apollo extraction & downloads with zero model retries. | **PASSED** (Debug & Release) |

---

## 13. Offline Non-Regression Verification Matrix

All builds and tests were executed offline with **0 paid Microsoft Foundry calls** and **without starting or stopping running Apollo services** (`PID 28072` on `5000`/`8000`, `PID 15860` on `4200`, `PID 10768` on `5432`):

| Verification Check | Configuration / Scope | Executed | Passed | Failed | Skipped | Blocked | Evidence |
|---|---|---:|---:|---:|---:|---:|---|
| .NET 10 Solution Build | `AIExtraction.slnx` (`Debug`) | 2 projects | 2 | 0 | 0 | 0 | `0 Warning(s), 0 Error(s)` |
| .NET 10 Solution Build | `AIExtraction.slnx` (`Release`) | 2 projects | 2 | 0 | 0 | 0 | `0 Warning(s), 0 Error(s)` |
| Full Offline Backend + Playwright Suite | `Apollo.Backend.Tests` (`Debug`, `APOLLO_WORKSPACE_BROWSER=1`, serial, excl. `Stage9RealServiceBusSmokeTests`) | 463 | **463** | 0 | 14\* | 0 | [stage21-full-regression.trx](file:///d:/AI%20Extraction/docs/stage21-evidence/trx/stage21-full-regression.trx) (4 m 6 s) |
| Stage 20 / 20.1 / 21 Targeted Suite | `Apollo.Backend.Tests` (`Release`, serial) | 23 | **23** | 0 | 0 | 0 | `Stage21ProcedureTests` (5), `Stage20WriteBackTests` (9), `Stage201ClosureTests` (9) |
| Playwright Browser Suites (included in 463) | All 6 `ClinicalWorkspaceBrowserTests` (`ProductionAngular`, `Stage18` x2, `Stage19`, `Stage20`, `SeededS1`) | 6 | **6** | 0 | 0 | 0 | [browser-checks.json](file:///d:/AI%20Extraction/docs/stage21-evidence/browser-checks.json) (`41/41` checks, `paidFoundryCalls: 0`, `exportInferenceCalls: 0`) |
| Angular TypeScript Check | `npx tsc --noEmit` | 1 | **1** | 0 | 0 | 0 | `0` errors |
| Angular Unit Tests (Vitest) | `npx ng test --watch=false` | 87 | **87** | 0 | 0 | 0 | `emr.spec.ts` (9), `app.spec.ts` (38), `clinical-workspace.spec.ts` (40) |
| Angular Production Build | `npm run build` | 1 | **1** | 0 | 0 | 0 | Clean bundle (`289.33 kB` initial + `146.97 kB` lazy `clinical-workspace`) |
| Live Hospital DB / Live Service Bus / Live Foundry | Out-of-scope / blocked by safety rules | 0 | 0 | 0 | 14\* | **Blocked** | Prohibited by Stage 21 safety rules & missing DBA/hospital approvals |

*\*All 14 skipped tests in the full offline run are explicitly gated opt-in live-Foundry / sealed-benchmark / retained-fixture tests (`FoundryLiveSmokeTests` x3, `Stage8OptionalLiveTests` x1, `Evaluation.ClinicalSafetyTests` x5, `HeldOutBenchmarkRunner` x2, `Stage15AblationTests` x1, `Adversarial25BenchmarkTests` x1, `Stage15E2EEnvironmentTests` x1); `Stage9RealServiceBusSmokeTests` was excluded by filter.*

---

## 14. Outstanding DBA Approval Items

Formal proposal document: [APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md](file:///d:/AI%20Extraction/docs/APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md)

1. Execute read-only catalog preflight ([STAGE21__metadata_READ_ONLY.sql](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE21__metadata_READ_ONLY.sql)) and return signed column types (`id`, `updateddate`, `ai_extraction_fields`), index definitions, trigger definitions, and procedure metadata.
2. Confirm no `BEFORE/AFTER UPDATE` trigger on `ehis.opemrnotes_nlp` mutates `updateddate` or `message` when `ai_extraction_fields` is updated (or approve an explicit split-version timestamp policy).
3. Review and deploy exact-note V2 procedure ([STAGE21__exact_note_v2_REVIEW_ONLY.sql](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE21__exact_note_v2_REVIEW_ONLY.sql)) with `SECURITY INVOKER` and `REVOKE ALL ... FROM PUBLIC`.
4. Provision separate restricted reader (`ExpectedReadRole`) and writer (`ExpectedWriteRole`) roles with column-only `UPDATE(ai_extraction_fields)` and zero `INSERT`/`DELETE`/`TRUNCATE` or `UPDATE(message)` privileges.
5. Approve and deploy `ehis.apollo_clinical_access` entitlement view mapping `(subject_id, uhid, opnumber, opnote_id)`.
6. Provide the signed 64-hex `ApprovedDefinitionSha256` digest of the installed V2 procedure and formal `DbaApprovalReference`.

---

## 15. Explicit Production Activation Blockers

**Live hospital write-back MUST remain DISABLED (`ClinicalWorkspace:WriteBack:Enabled = false`) until every blocker below is resolved:**

1. **Supplied V1 Multi-Row Overwrite & Timestamp Mutation Defect:** `ehis.sp_update_opemrnotes_nlp_ai_extraction` updates every row for an OP number and mutates `updateddate`; it is permanently ineligible for exact-note write-back.
2. **Uninstalled / Unpinned Exact-Note V2 Procedure:** `ehis.sp_update_opemrnotes_nlp_ai_extraction_v2` has not yet been reviewed, installed, or SHA-256 pinned (`ApprovedDefinitionSha256` is empty) by the hospital DBA.
3. **Unverified Hospital Catalog Metadata & Triggers:** Exact native `id` / `updateddate` types and table triggers on the live hospital `ehis.opemrnotes_nlp` table have not been certified via `STAGE21__metadata_READ_ONLY.sql`.
4. **Unprovisioned Least-Privilege Roles & Entitlement View:** Separate non-superuser `HospitalReadOnly` and `HospitalWriteBack` credentials, column-level `UPDATE(ai_extraction_fields)` grant, and `ehis.apollo_clinical_access` entitlement mapping are not yet approved (`MappingApproved = false`, `ProcedureReadOnlyApproved = false`).
5. **Institutional Cloud PHI Processing Authorization:** `ClinicalWorkspace:CloudProcessingApproved` remains `false` (no signed `CloudApprovalReference` for transmitting live patient notes to Microsoft Foundry).
6. **Clinical Validation Note:** Passing JSON schema validation (`apollo.clinical-extraction.export.v1`) guarantees structural conformance only — it does **not** by itself certify clinical correctness without clinical governance review and source-grounding verification.
