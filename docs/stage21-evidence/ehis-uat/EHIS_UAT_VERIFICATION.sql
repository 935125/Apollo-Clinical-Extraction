-- ============================================================================
-- APOLLO STAGE 21.2 — EHIS UAT READ-ONLY CATALOG VERIFICATION SCRIPT
-- ============================================================================
-- PURPOSE : Read-only inspection of schema, column types, timezone semantics,
--           indexes, RLS policies, role privileges, and deployed procedure
--           signature + SHA-256 fingerprint. Queries system catalogs ONLY —
--           reads ZERO clinical rows and performs ZERO mutations.
--
-- RUN COMMAND (ON HOSPITAL VPN):
--   psql "host=<EHIS_UAT_HOST> port=5432 dbname=ehishyd user=<APPROVED_READ_ONLY_ROLE> sslmode=verify-full sslrootcert=<ROOT_CA_PEM>" \
--        -v ON_ERROR_STOP=1 -f docs/stage21-evidence/ehis-uat/EHIS_UAT_VERIFICATION.sql
-- ============================================================================

BEGIN TRANSACTION READ ONLY;

-- 1. Connected database, role, server time, and session timezone
SELECT current_database() AS database_name,
       current_user       AS connected_role,
       session_user       AS session_role,
       CURRENT_TIMESTAMP  AS db_current_timestamp,
       current_setting('TimeZone') AS session_timezone,
       r.rolsuper,
       r.rolbypassrls,
       r.rolcreatedb,
       r.rolcreaterole
FROM pg_roles r
WHERE r.rolname = current_user;

-- 2. Verify ehis.opemrnotes_nlp columns and exact data types (especially createddate & message)
SELECT a.attname AS column_name,
       format_type(a.atttypid, a.atttypmod) AS formatted_type,
       t.typname AS udt_name,
       a.attnotnull AS not_null
FROM pg_attribute a
JOIN pg_type t ON t.oid = a.atttypid
WHERE a.attrelid = to_regclass('ehis.opemrnotes_nlp')
  AND a.attnum > 0
  AND NOT a.attisdropped
ORDER BY a.attnum;

-- 3. Verify existing indexes on ehis.opemrnotes_nlp (unique id + createddate coverage)
SELECT indexname, indexdef
FROM pg_indexes
WHERE schemaname = 'ehis'
  AND tablename = 'opemrnotes_nlp'
ORDER BY indexname;

-- 4. Verify RLS enablement and policies on ehis.opemrnotes_nlp and ehis.apollo_clinical_access
SELECT c.relname AS object_name,
       c.relkind AS object_kind,
       pg_get_userbyid(c.relowner) AS owner_role,
       c.relrowsecurity AS rls_enabled,
       c.relforcerowsecurity AS rls_forced
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'ehis'
  AND c.relname IN ('opemrnotes_nlp', 'apollo_clinical_access')
ORDER BY c.relname;

SELECT schemaname, tablename, policyname, permissive, roles, cmd, qual, with_check
FROM pg_policies
WHERE schemaname = 'ehis'
  AND tablename IN ('opemrnotes_nlp', 'apollo_clinical_access')
ORDER BY tablename, policyname;

-- 5. Verify ehis.apollo_clinical_access required 5 columns
SELECT column_name, data_type, udt_name
FROM information_schema.columns
WHERE table_schema = 'ehis'
  AND table_name = 'apollo_clinical_access'
ORDER BY ordinal_position;

-- 6. Verify least-privilege grants on ehis.opemrnotes_nlp for current_user
SELECT has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'SELECT')   AS can_select,
       has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'INSERT')   AS can_insert,
       has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'DELETE')   AS can_delete,
       has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'TRUNCATE') AS can_truncate,
       EXISTS (
           SELECT 1
           FROM pg_attribute a
           WHERE a.attrelid = to_regclass('ehis.opemrnotes_nlp')
             AND a.attnum > 0
             AND NOT a.attisdropped
             AND a.attname NOT IN ('ai_extraction_fields', 'updateddate')
             AND has_column_privilege(current_user, 'ehis.opemrnotes_nlp', a.attnum, 'UPDATE')
       ) AS has_forbidden_source_update;

-- 7. Verify deployed procedures (sp_get_opemrnotes_nlp and sp_list_opemrnotes_nlp),
--    non-PUBLIC ACLs, SECURITY INVOKER, search_path, and exact SHA-256 fingerprint
SELECT p.proname AS procedure_name,
       p.oid::regprocedure AS full_signature,
       p.prokind,
       p.prosecdef AS is_security_definer,
       pg_get_userbyid(p.proowner) AS owner_role,
       p.proconfig,
       has_function_privilege(current_user, p.oid, 'EXECUTE') AS current_user_can_execute,
       EXISTS (
           SELECT 1
           FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
           WHERE a.grantee = 0 AND a.privilege_type = 'EXECUTE'
       ) AS public_has_execute,
       encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex') AS definition_sha256
FROM pg_proc p
JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'ehis'
  AND p.proname IN ('sp_get_opemrnotes_nlp', 'sp_list_opemrnotes_nlp', 'sp_update_opemrnotes_nlp_ai_extraction', 'sp_update_opemrnotes_nlp_ai_extraction_v2')
ORDER BY p.proname, p.oid;

ROLLBACK;
