# Stage 21.2 — EHIS UAT DBA Technical Review (`ehis.sp_list_opemrnotes_nlp`)

**Target:** UAT database `ehishyd`, schema `ehis`  
**Status:** Review-only proposal — NOT deployed to any hospital database.

## Validation Checklist (11 Items Addressed)

| # | Review Area | Resolution in Stage 21.2 | Remaining DBA Confirmation |
|---|---|---|---|
| 1 | **Subject Identity (`p_subject`)** | Backend derives `p_subject` strictly from authenticated `EmrAuth.Doctor(http.User)` via institutional subject mapping. Browser query parameters (`subject`, `p_subject`) are ignored. | Institutional IdP → `subject_id` UUID mapping approval. |
| 2 | **Authorization Mapping (`ehis.apollo_clinical_access`)** | `EHIS_UAT_DBA_DEPLOYMENT.sql` preflight fails closed if `ehis.apollo_clinical_access` or any of `(subject_id, uhid, opnumber, opnote_id, visit_date)` is missing. | Confirm view/table exists in `ehishyd`, verify actual column types and mapping semantics. |
| 3 | **Row-Level Security (RLS)** | Procedure header and review docs explicitly clarify that `sp_list_opemrnotes_nlp` is `SECURITY INVOKER` and respects table-level RLS, but does **not** enable or configure RLS itself. | Verify `relrowsecurity`, `relforcerowsecurity`, and policies on `ehis.opemrnotes_nlp` and `ehis.apollo_clinical_access` via `EHIS_UAT_VERIFICATION.sql`. |
| 4 | **Invoker Permissions** | Executes as `SECURITY INVOKER` with `SET search_path = pg_catalog`. Backend verifies connected role equals `ExpectedReadRole`, is non-superuser, non-`BYPASSRLS`, and has zero `INSERT`/`DELETE`/`TRUNCATE` or source-column `UPDATE` privileges. | Confirm `<APPROVED_READ_ONLY_ROLE>` has `USAGE` on `ehis`, `SELECT` on `opemrnotes_nlp` & `apollo_clinical_access`, and `EXECUTE` on `sp_get_opemrnotes_nlp` & `sp_list_opemrnotes_nlp`. |
| 5 | **PUBLIC Privilege Revocation** | Deployment script executes `REVOKE ALL ... FROM PUBLIC` and `GRANT EXECUTE ... TO <APPROVED_READ_ONLY_ROLE>`. Backend enforces `NOT EXISTS (... aclexplode(...) WHERE grantee=0 AND privilege_type='EXECUTE')`. | Verify `aclexplode` output in `EHIS_UAT_VERIFICATION.sql` shows no `PUBLIC` execute grant. |
| 6 | **Timestamp Semantics (`createddate`)** | Backend uses EHIS database clock (`SELECT CURRENT_TIMESTAMP`) for 1h/5h/24h windows and half-open interval `createddate >= p_from AND createddate < p_to` (never `updateddate`). If `createddate` is `timestamp without time zone`, backend fails closed (`EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED`) unless `ClinicalWorkspace:Ehis:CreatedDateTimezone` is explicitly set to DBA-confirmed `"UTC"` or `"Asia/Kolkata"`. | Confirm `ehis.opemrnotes_nlp.createddate` column type (`timestamptz` vs `timestamp without time zone`) and stored timezone convention. |
| 7 | **Preview Length Alignment** | Aligned consistently to **320 characters** in SQL (`left(COALESCE(n.message::text, ''), 320)`) and documentation; backend further normalizes/unwraps JSONB envelopes to a 180-character UI preview. Full note loads only on explicit Open. | None (resolved in SQL & backend). |
| 8 | **Pagination & Empty-Page `total_count`** | Procedure computes `count(*) OVER ()::bigint AS total_count`. When an out-of-range offset returns 0 rows, `EhisRecommendationSource` issues a single 1-row count probe (`limit=1, offset=0`) via the same approved procedure inside the same `READ ONLY` transaction to preserve exact `totalCount`. | None (verified on real PostgreSQL). |
| 9 | **Duplicate Access Mappings** | Procedure deduplicates `ehis.apollo_clinical_access` per `(opnumber, opnote_id)` via `WITH entitled AS (... GROUP BY a.opnumber::text, a.opnote_id::text)`. Under `V0014` forced RLS (`count(*)=1`), ambiguous duplicate mappings fail closed. | Confirm whether `apollo_clinical_access` enforces uniqueness on `(subject_id, opnumber, opnote_id)`. |
| 10 | **Parameterized Search & No PHI Logging** | Search is parameterized (`NpgsqlDbType.Varchar`), length-capped (`<= 128`), and escapes `\`, `%`, and `_` before `ILIKE ... ESCAPE '\'`. Full clinical text and UHIDs are never logged. | None (verified on real PostgreSQL). |
| 11 | **Index Recommendations** | `CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_opemrnotes_nlp_createddate_id ON ehis.opemrnotes_nlp (createddate DESC, id DESC)` documented outside transaction block, plus composite index on `(subject_id, opnumber, opnote_id)` for entitlement backing tables. | Run `EXPLAIN (ANALYZE, BUFFERS)` on UAT volumes before creating indexes. |

## Write-Back Safety Notice

`ehis.sp_update_opemrnotes_nlp_ai_extraction` updates **all rows** for an `opnumber` and is **never** called by Multiple Notes queue retrieval, Refresh, or Open. Write-back remains disabled (`ClinicalWorkspace:WriteBack:Enabled = false`).
