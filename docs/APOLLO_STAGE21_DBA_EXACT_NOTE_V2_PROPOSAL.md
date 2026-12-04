# APOLLO CLINICAL EXTRACTION — STAGE 21
## Hospital DBA Change Proposal: Exact-Note JSONB Write-Back Procedure (`sp_update_opemrnotes_nlp_ai_extraction_v2`)

> **STATUS: REVIEW-ONLY PROPOSAL — NOT DEPLOYED, NOT EXECUTED AGAINST ANY HOSPITAL DATABASE.**
>
> Live hospital write-back remains **DISABLED** (`ClinicalWorkspace:WriteBack:Enabled = false`) until the hospital database owner reviews, approves, and deploys an exact-note procedure meeting all safety, security, and clinical-integrity controls below.

---

## 1. Executive Summary

The hospital DBA supplied the following V1 update stored procedure targeting `ehis.opemrnotes_nlp`:

```sql
ehis.sp_update_opemrnotes_nlp_ai_extraction(
    IN p_opnumber varchar(50),
    IN p_ai_extraction_fields jsonb
)
```

Apollo's Stage 21 architecture audit and isolated synthetic PostgreSQL verification (`Stage21ProcedureTests.SectionA_SuppliedV1_ContractBinding_MultiRowHazard_UpdatedDateDrift_AndProductionRefusal`) confirmed **five blocking defects** in V1 that make it **unsafe for clinical note-level write-back**:

| # | Defect in Supplied V1 | Clinical & Data-Integrity Impact | Apollo Production Disposition |
|---|---|---|---|
| **1** | `WHERE opnumber = p_opnumber` updates **every row** matching the OP number | When an OP visit contains two or more rows in `ehis.opemrnotes_nlp`, writing note 1's extraction **silently overwrites note 2's `ai_extraction_fields`** with the wrong note's medications, investigations, and advice. | **Unconditionally refused in production** (`EhisClinicalExtractionStoredProcedureWriter.IsUnsafeSuppliedV1`). |
| **2** | `SET updateddate = CURRENT_TIMESTAMP` mutates the source note's clinical modification timestamp | Corrupts source version hashing (`EhisRecommendationSource.Version`), breaks Apollo `ExecutionId` idempotency, causes false `409 SOURCE_CHANGED` reloads, can trigger duplicate billable Microsoft Foundry inferences, and conflates clinician edits with AI write-back. | **Blocked**; V2 must NOT mutate `updateddate` (see Section 5 for timestamp options). |
| **3** | No structured `OUT` parameters (`RAISE NOTICE` only) | Caller cannot deterministically verify `affected_rows = 1`, stale-source rejection, idempotent replay (`AlreadySaved`), or conflict refusal (`SaveConflict`) inside the transaction. | **Replaced** in V2 with `OUT operation_status text, OUT affected_rows integer`. |
| **4** | Supplied script included `ALTER PROCEDURE ... OWNER TO ...` and `GRANT EXECUTE ... TO PUBLIC` | Violates least privilege; grants any database role permission to overwrite clinical JSONB fields; Apollo never executes ownership changes or `PUBLIC` grants. | **Rejected by runtime preflight**; V2 requires `REVOKE ALL ... FROM PUBLIC`, `SECURITY INVOKER`, and explicit grant to a dedicated restricted writer role only. |
| **5** | No per-note authorization, source concurrency check, or write-once guard | Allows blind overwrites of existing extractions, lacks per-note row locking (`FOR UPDATE`), and does not re-check entitlement (`ehis.apollo_clinical_access`) or payload identity binding inside the transaction. | **Enforced atomically** inside V2. |

---

## 2. Why Application-Side Pre-Checks Cannot Make V1 Safe

An application check such as `SELECT count(*) FROM ehis.opemrnotes_nlp WHERE opnumber = @op` before invoking V1 is **insufficient and clinically unsafe**:

1. **TOCTOU Race Window:** A second clinician note for the same `opnumber` can be inserted and committed between the pre-check and `CALL ehis.sp_update_opemrnotes_nlp_ai_extraction(...)`, causing V1's `WHERE opnumber = p_opnumber` to silently overwrite both rows.
2. **Multi-Note Encounters Are Normal in OP Care:** Outpatient visits routinely generate multiple notes under one `opnumber` (initial consultation, addendum, cross-specialty note, procedure note). Blocking or overwriting sibling notes is clinically unacceptable.
3. **No Exact-Row Lock:** V1 does not lock a specific `(id, opnumber)` row or verify `message` and `updateddate` before updating.

Therefore, **note identity (`id`) must be enforced inside the SQL `WHERE` clause of the stored procedure itself.**

---

## 3. Step 1 for Hospital DBA — Read-Only Catalog Preflight

Before finalizing V2, an authorized hospital DBA should run the read-only catalog inspection script in:

- [STAGE21__metadata_READ_ONLY.sql](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE21__metadata_READ_ONLY.sql)

It executes strictly inside `BEGIN READ ONLY; ... ROLLBACK;` against PostgreSQL system catalogs (`pg_attribute`, `pg_indexes`, `pg_trigger`, `pg_proc`) and reads **zero patient rows**. Please supply signed findings confirming:

1. Exact data type of `ehis.opemrnotes_nlp.id` (`text`, `varchar`, `int4`, `int8`, or `uuid`).
2. Exact data type of `ehis.opemrnotes_nlp.updateddate` (`timestamp` or `timestamptz`).
3. Presence and exact type (`jsonb`) of `ehis.opemrnotes_nlp.ai_extraction_fields`.
4. Primary key / unique index covering `(id)` or `(id, opnumber)`.
5. All non-internal triggers on `ehis.opemrnotes_nlp` (especially any `BEFORE/AFTER UPDATE` trigger that mutates `updateddate` or `message` on column updates).
6. Existing definitions, `prosecdef`, `proacl`, and SHA-256 hashes of `sp_get_opemrnotes_nlp` and any existing extraction update procedures.

---

## 4. Step 2 for Hospital DBA — Proposed Exact-Note V2 Contract

The proposed review-only DDL is stored in:

- [STAGE21__exact_note_v2_REVIEW_ONLY.sql](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE21__exact_note_v2_REVIEW_ONLY.sql)

### 4.1 Exact Signature

```sql
CREATE PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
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
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = pg_catalog
```

*(Note: PostgreSQL resolves `%TYPE` at `CREATE PROCEDURE` time to the table's native `id` and `updateddate` column types. Apollo inspects `pg_proc.proallargtypes`, `pg_proc.proargmodes`, `prokind = 'p'`, `NOT prosecdef`, ACLs, and `sha256(pg_get_functiondef(oid))` at runtime before every invocation and fails closed on any mismatch or overload.)*

### 4.2 Atomic Guarantees Enforced Inside V2

1. **Payload & Identity Validation:** Rejects non-object JSONB, wrong `schemaVersion` (must equal `apollo.clinical-extraction.export.v1`), missing `extraction.extractionId`, or mismatched `source.opNoteId` / `source.opNumber` / `source.uhid`.
2. **Exact-Row Locking:** Executes `SELECT * INTO selected FROM ehis.opemrnotes_nlp WHERE id = p_note_id AND opnumber = p_opnumber FOR UPDATE`.
3. **In-Transaction Entitlement Check:** Verifies `SELECT count(*) FROM ehis.apollo_clinical_access WHERE subject_id = p_subject AND uhid = p_uhid AND opnumber = p_opnumber AND opnote_id = p_note_id::text = 1`.
4. **Source Freshness Guard:** Returns `operation_status = 'SourceChanged', affected_rows = 0` if `selected.message IS DISTINCT FROM p_expected_message OR selected.updateddate IS DISTINCT FROM p_expected_updated`.
5. **Idempotency & No-Overwrite Guard:**
   - If `selected.ai_extraction_fields = p_document` → returns `operation_status = 'AlreadySaved', affected_rows = 0` (issues no `UPDATE`).
   - If `selected.ai_extraction_fields IS NOT NULL` (different payload) → returns `operation_status = 'SaveConflict', affected_rows = 0` (never overwrites).
6. **Single-Row Conditional Update:** Updates **only** `ai_extraction_fields` where `id = p_note_id AND opnumber = p_opnumber AND ai_extraction_fields IS NULL AND message IS NOT DISTINCT FROM p_expected_message AND updateddate IS NOT DISTINCT FROM p_expected_updated`, asserts `GET DIAGNOSTICS affected_rows = ROW_COUNT; IF affected_rows <> 1 THEN RAISE EXCEPTION ...`, and returns `operation_status = 'Saved', affected_rows = 1`.

---

## 5. Timestamp & Audit Policy Options (`updateddate`)

Because Apollo's source concurrency identity (`EhisRecommendationSource.Version`) hashes `(SystemName, storeIdentity, id, opnumber, sha256(message), updateddate)`:

- **Option A — Recommended (Implemented in V2 Proposal):** `sp_update_opemrnotes_nlp_ai_extraction_v2` updates **only** `ai_extraction_fields` and does **not** touch `updateddate`. The AI write-back timestamp is already recorded inside `ai_extraction_fields.exportMetadata.exportedAt` and `extraction.extractedAt`, plus Apollo's PostgreSQL persistence audit tables.
- **Option B — Optional Dedicated AI Timestamp Column:** If hospital audit policy requires a top-level relational timestamp on `ehis.opemrnotes_nlp`, add a separate column (e.g., `ai_extraction_updateddate timestamptz`) or an append-only hospital AI write-back audit table rather than modifying `updateddate`.
- **Option C — Existing Table Trigger Modifies `updateddate`:** If the read-only preflight reveals an existing `BEFORE UPDATE` trigger on `ehis.opemrnotes_nlp` that unconditionally overwrites `updateddate` on any column update, the trigger must either skip `updateddate` changes when only `ai_extraction_fields` changes, or Apollo and the hospital DBA must approve an explicit split-version contract (separate `note_updateddate` vs `ai_updateddate`) before activation.

---

## 6. Least-Privilege Roles, Grants, and SHA-256 Pinning

Apollo requires **two distinct, non-superuser, `NOBYPASSRLS` PostgreSQL roles**:

1. **Read-Only Role (`ClinicalWorkspace:Ehis:ExpectedReadRole`):**
   - `USAGE` on schema `ehis`
   - `EXECUTE` on `ehis.sp_get_opemrnotes_nlp(varchar, refcursor)` (with `REVOKE ALL ... FROM PUBLIC`)
   - `SELECT` on `ehis.apollo_clinical_access` and `ehis.opemrnotes_nlp` (or catalog-verified minimum read grant)
   - **Zero** `UPDATE`, `INSERT`, `DELETE`, `TRUNCATE`, or write-procedure privileges
2. **Restricted Writer Role (`ClinicalWorkspace:WriteBack:ExpectedWriteRole` — distinct from read role):**
   - `USAGE` on schema `ehis`
   - `SELECT` on `ehis.opemrnotes_nlp` and `ehis.apollo_clinical_access`
   - **Column-level `UPDATE(ai_extraction_fields)` ONLY** on `ehis.opemrnotes_nlp` (Apollo verifies at runtime via `has_column_privilege` that the role has `UPDATE` on `ai_extraction_fields` and **NO** `UPDATE` privilege on `message`, `updateddate`, `id`, `opnumber`, or any other column, and **NO** `INSERT`, `DELETE`, or `TRUNCATE` privilege)
   - `REVOKE ALL ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(...) FROM PUBLIC;`
   - `GRANT EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(...) TO <restricted_writer_role>;`
3. **Procedure Fingerprint Pinning:**
   - After DBA installation, compute the canonical SHA-256 digest using `STAGE21__metadata_READ_ONLY.sql`:
     ```sql
     SELECT encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex')
     FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
     WHERE n.nspname = 'ehis' AND p.proname = 'sp_update_opemrnotes_nlp_ai_extraction_v2';
     ```
   - Supply that 64-character hex digest for `ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256`. Any unauthorized DDL edit or overload automatically fails closed.

---

## 7. Note on Alternative OP-Level Aggregation

If the hospital intentionally wants a **single OP-level aggregated JSON document** spanning multiple notes under one `opnumber`, that represents a fundamentally different clinical data model (requiring multi-note provenance, conflict resolution across addenda, and a dedicated OP-keyed table — see [STAGE20__alternative_results_table_PROPOSAL.md](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE20__alternative_results_table_PROPOSAL.md)). Updating every note row in `ehis.opemrnotes_nlp` with a single note's extraction via V1 is never acceptable for either model.

---

## 8. DBA & Governance Sign-Off Checklist (Required Before Production Activation)

- [ ] Read-only metadata preflight (`STAGE21__metadata_READ_ONLY.sql`) executed and signed findings provided.
- [ ] Confirmed no table trigger mutates `message` or `updateddate` during `ai_extraction_fields` updates (or approved mitigation documented).
- [ ] `ehis.apollo_clinical_access` entitlement view schema/mapping reviewed and approved (`ClinicalWorkspace:Ehis:MappingApproved`, `ProcedureReadOnlyApproved`, `ApprovalReference`).
- [ ] `ehis.sp_update_opemrnotes_nlp_ai_extraction_v2` reviewed, installed in non-production staging first, and verified with `SECURITY INVOKER` and `REVOKE ALL ... FROM PUBLIC`.
- [ ] Separate restricted reader and writer roles provisioned with column-level `UPDATE(ai_extraction_fields)` only.
- [ ] Approved 64-hex `ApprovedDefinitionSha256` and `DbaApprovalReference` issued for staging and production separately.
- [ ] Institutional cloud-processing authorization (`ClinicalWorkspace:CloudProcessingApproved`, `CloudApprovalReference`) signed for live Microsoft Foundry PHI transmission.
- [ ] Configuration template reference: [STAGE21__configuration_DISABLED.example.json](file:///d:/AI%20Extraction/backend/db/hospital-proposals/STAGE21__configuration_DISABLED.example.json).
