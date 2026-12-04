-- Rollback script for DEPLOY__ehis_exact_note_v2.sql.
-- Drops ehis.sp_update_opemrnotes_nlp_ai_extraction_v2 and revokes grants from the dedicated writer role.
-- Does NOT modify ehis.sp_get_opemrnotes_nlp, ehis.sp_update_opemrnotes_nlp_ai_extraction (v1),
-- ehis.opemrnotes_nlp data, or any existing clinical rows.
--
-- Usage (psql):
--   psql -h <host> -p 5432 -U <authorized_deployer> -d ehishyd \
--        -v apollo_write_role=apollo_nlp_writer \
--        -f backend/db/hospital-proposals/ROLLBACK__ehis_exact_note_v2.sql

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

DROP PROCEDURE IF EXISTS ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
    integer, varchar, uuid, text, text, timestamp, jsonb, OUT text, OUT integer
);

REVOKE UPDATE (ai_extraction_fields, updateddate) ON ehis.opemrnotes_nlp FROM :"apollo_write_role";
REVOKE SELECT ON ehis.opemrnotes_nlp FROM :"apollo_write_role";
REVOKE SELECT ON ehis.apollo_clinical_access FROM :"apollo_write_role";
REVOKE USAGE ON SCHEMA ehis FROM :"apollo_write_role";

COMMIT;
