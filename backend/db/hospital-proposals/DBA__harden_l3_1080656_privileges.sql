-- Final DBA Privilege-Hardening Script for Shared Single-Role EHIS Access (l3_1080656)
-- Target Database: ehishyd
-- Run As:          DBA / schema & procedure owner (e.g., "AHAzSiTHYDPGDB01")
-- Prerequisite:    DEPLOY__ehis_exact_note_v2.sql deployed on ehishyd.
--
-- Usage (psql):
--   psql -h <host> -p 5432 -U "AHAzSiTHYDPGDB01" -d ehishyd \
--        -f backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql
--
-- Enforced Security Boundaries:
--   1. Revokes broad table-level DML (INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER) from l3_1080656.
--   2. Grants USAGE on schema ehis and SELECT ONLY on approved columns of ehis.opemrnotes_nlp.
--   3. Grants UPDATE ONLY on (ai_extraction_fields, updateddate) — source clinical columns remain immutable.
--   4. Revokes PUBLIC EXECUTE on legacy OP-wide v1 (ehis.sp_update_opemrnotes_nlp_ai_extraction).
--   5. Grants EXECUTE on ehis.sp_get_opemrnotes_nlp and exact-note v2 (with PUBLIC revoked on v2).
--   6. Grants SELECT on ehis.apollo_clinical_access once the entitlement view exists.

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

DO $$
DECLARE
    v_super boolean;
    v_bypass boolean;
BEGIN
    IF to_regclass('ehis.opemrnotes_nlp') IS NULL THEN
        RAISE EXCEPTION 'Precondition failed: ehis.opemrnotes_nlp does not exist.';
    END IF;
    SELECT rolsuper, rolbypassrls INTO v_super, v_bypass
    FROM pg_catalog.pg_roles WHERE rolname = 'l3_1080656';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Precondition failed: role l3_1080656 does not exist.';
    END IF;
    IF v_super OR v_bypass THEN
        RAISE EXCEPTION 'Security precondition failed: l3_1080656 must not be SUPERUSER or BYPASSRLS.';
    END IF;
END $$;

-- 1. Revoke broad table-level privileges from l3_1080656.
REVOKE ALL ON TABLE ehis.opemrnotes_nlp FROM l3_1080656;

-- 2. Grant schema USAGE, required column-level SELECT, and output-only column-level UPDATE.
GRANT USAGE ON SCHEMA ehis TO l3_1080656;
GRANT SELECT (id, opnumber, message, createddate, updateddate, ai_extraction_fields)
    ON ehis.opemrnotes_nlp TO l3_1080656;
GRANT UPDATE (ai_extraction_fields, updateddate)
    ON ehis.opemrnotes_nlp TO l3_1080656;

-- 3. Revoke PUBLIC EXECUTE from legacy OP-wide v1 (if present) so it cannot be invoked unintentionally.
DO $$
BEGIN
    IF to_regprocedure('ehis.sp_update_opemrnotes_nlp_ai_extraction(varchar, jsonb)') IS NOT NULL THEN
        REVOKE EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction(varchar, jsonb) FROM PUBLIC;
    END IF;
END $$;

-- 4. Grant EXECUTE on read procedure and exact-note v2 procedure (keeping PUBLIC revoked on v2).
GRANT EXECUTE ON PROCEDURE ehis.sp_get_opemrnotes_nlp(varchar, refcursor) TO l3_1080656;
REVOKE ALL ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
    integer, varchar, uuid, text, text, timestamp, jsonb
) FROM PUBLIC;
GRANT EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
    integer, varchar, uuid, text, text, timestamp, jsonb
) TO l3_1080656;

-- 5. Grant SELECT on ehis.apollo_clinical_access once provisioned.
DO $$
BEGIN
    IF to_regclass('ehis.apollo_clinical_access') IS NOT NULL THEN
        GRANT SELECT ON ehis.apollo_clinical_access TO l3_1080656;
    ELSE
        RAISE NOTICE 'ehis.apollo_clinical_access does not exist yet. Provision the view and run: GRANT SELECT ON ehis.apollo_clinical_access TO l3_1080656;';
    END IF;
END $$;

COMMIT;

-- ============================================================================
-- POST-EXECUTION VALIDATION QUERIES
-- Every boolean below must evaluate to 't' before enabling write-back.
-- ============================================================================

-- Validation 1: Summary security-boundary checks
SELECT
    'l3_1080656' AS role_name,
    (NOT r.rolsuper AND NOT r.rolbypassrls) AS non_privileged_role,
    (
        has_column_privilege('l3_1080656', 'ehis.opemrnotes_nlp', 'ai_extraction_fields', 'UPDATE')
        AND has_column_privilege('l3_1080656', 'ehis.opemrnotes_nlp', 'updateddate', 'UPDATE')
        AND NOT EXISTS (
            SELECT 1 FROM pg_catalog.pg_attribute a
            WHERE a.attrelid = to_regclass('ehis.opemrnotes_nlp')
              AND a.attnum > 0 AND NOT a.attisdropped
              AND a.attname NOT IN ('ai_extraction_fields', 'updateddate')
              AND has_column_privilege('l3_1080656', 'ehis.opemrnotes_nlp', a.attnum, 'UPDATE')
        )
        AND NOT has_table_privilege('l3_1080656', 'ehis.opemrnotes_nlp', 'INSERT,DELETE,TRUNCATE')
    ) AS column_update_boundary_passes,
    (
        SELECT coalesce(bool_and(NOT has_function_privilege('public', p.oid, 'EXECUTE')), true)
        FROM pg_catalog.pg_proc p
        JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'ehis' AND p.proname = 'sp_update_opemrnotes_nlp_ai_extraction'
    ) AS v1_public_execute_revoked,
    (
        SELECT count(*) = 1
           AND bool_and(
               NOT p.prosecdef
               AND NOT has_function_privilege('public', p.oid, 'EXECUTE')
               AND has_function_privilege('l3_1080656', p.oid, 'EXECUTE')
           )
        FROM pg_catalog.pg_proc p
        JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'ehis' AND p.proname = 'sp_update_opemrnotes_nlp_ai_extraction_v2'
    ) AS v2_execute_boundary_passes,
    (
        to_regclass('ehis.apollo_clinical_access') IS NOT NULL
        AND has_table_privilege('l3_1080656', 'ehis.apollo_clinical_access', 'SELECT')
    ) AS entitlement_view_ready
FROM pg_catalog.pg_roles r
WHERE r.rolname = 'l3_1080656';

-- Validation 2: Exact list of writable columns on ehis.opemrnotes_nlp for l3_1080656
-- Expected result: ONLY updateddate and ai_extraction_fields (2 rows)
SELECT a.attname AS writable_column
FROM pg_catalog.pg_attribute a
WHERE a.attrelid = to_regclass('ehis.opemrnotes_nlp')
  AND a.attnum > 0 AND NOT a.attisdropped
  AND has_column_privilege('l3_1080656', 'ehis.opemrnotes_nlp', a.attnum, 'UPDATE')
ORDER BY a.attnum;

-- Validation 3: Procedure ACL & SHA-256 audit for v1 and v2
SELECT p.oid::regprocedure AS procedure_signature,
       pg_get_userbyid(p.proowner) AS owner,
       p.prosecdef AS is_security_definer,
       has_function_privilege('public', p.oid, 'EXECUTE') AS public_can_execute,
       has_function_privilege('l3_1080656', p.oid, 'EXECUTE') AS l3_can_execute,
       encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex') AS definition_sha256
FROM pg_catalog.pg_proc p
JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'ehis'
  AND p.proname IN (
      'sp_get_opemrnotes_nlp',
      'sp_update_opemrnotes_nlp_ai_extraction',
      'sp_update_opemrnotes_nlp_ai_extraction_v2'
  )
ORDER BY p.proname;
