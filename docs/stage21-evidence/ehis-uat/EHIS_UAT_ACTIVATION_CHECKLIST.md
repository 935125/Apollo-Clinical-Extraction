# Stage 21.2 — EHIS UAT Multiple Notes Activation Checklist

Multiple Notes mode **must remain fail-closed** until every gate below is independently verified and signed off.

## 1. Network & Transport Security
- [ ] Workstation / UAT host is connected to the approved hospital VPN/network and resolves `<EHIS_UAT_HOST>:5432`.
- [ ] Hospital/DBA TLS root CA certificate is installed in the OS Trusted Root Certification Authorities store.
- [ ] Connection string enforces `SSL Mode=VerifyFull` (no `Trust Server Certificate=true`, no `Root Certificate=`).
- [ ] `ConnectionStrings:HospitalReadOnly` targets UAT `ehishyd` (never Apollo's `cx_platform` database, never `ConnectionStrings:HospitalWriteBack`).

## 2. Database Schema, Procedure & Privileges (DBA Owned)
- [ ] DBA has confirmed `ehis.opemrnotes_nlp.createddate` type (`timestamptz` vs `timestamp without time zone`) and timezone convention (`UTC` vs `Asia/Kolkata`).
- [ ] DBA has confirmed `ehis.apollo_clinical_access` exists with columns `(subject_id, uhid, opnumber, opnote_id, visit_date)` and documented uniqueness/deduplication guarantees.
- [ ] DBA has reviewed and executed `EHIS_UAT_DBA_DEPLOYMENT.sql` against UAT `ehishyd`.
- [ ] DBA has reviewed `EXPLAIN (ANALYZE, BUFFERS)` and created recommended indexes (`CREATE INDEX CONCURRENTLY`) outside a transaction block if required.
- [ ] DBA has executed `EHIS_UAT_VERIFICATION.sql` and confirmed:
  - `sp_list_opemrnotes_nlp` is `SECURITY INVOKER` (`prosecdef = false`) with `search_path = pg_catalog`.
  - `public_has_execute = false` on `sp_list_opemrnotes_nlp` and `sp_get_opemrnotes_nlp`.
  - `<APPROVED_READ_ONLY_ROLE>` has `rolsuper = false`, `rolbypassrls = false`, `can_insert = false`, `can_delete = false`, `can_truncate = false`, `has_forbidden_source_update = false`.
  - Exact 64-character `definition_sha256` recorded for `ClinicalWorkspace:Ehis:ListProcedureSha256`.
  - Table RLS / `FORCE ROW LEVEL SECURITY` policy posture reviewed and documented.

## 3. Identity, Authorization & Clinical Governance
- [ ] Institutional identity-to-`subject_id` UUID mapping is approved (`Security:ClinicalSubjectMapping`).
- [ ] Institutional clinical-data access approval is recorded (`ClinicalWorkspace:Ehis:ApprovalReference` & `ListProcedureApprovalReference`).
- [ ] Cloud Microsoft Foundry clinical processing approval is separately verified (`ClinicalWorkspace:CloudProcessingApproved` remains `false` until approved).
- [ ] Hospital write-back remains disabled (`ClinicalWorkspace:WriteBack:Enabled = false`); OP-wide `ehis.sp_update_opemrnotes_nlp_ai_extraction` is never invoked.

## 4. Post-Activation Smoke Checks (Read-Only)
- [ ] `GET /api/v1/emr/clinical-workspace/source-health` returns `status: "Connected"`, `queueConfigured: true`, with `Cache-Control: no-store`.
- [ ] Multiple Notes loads 1-hour, 5-hour, and 24-hour windows using database time (`createddate`), ordered newest-first, with masked UHIDs and truncated previews.
- [ ] Clicking **Open** on an OP with multiple notes loads the exact selected `opNoteId` via `ehis.sp_get_opemrnotes_nlp` without writing to EHIS or calling Foundry.
- [ ] Single Note mode continues working identically without regression.
