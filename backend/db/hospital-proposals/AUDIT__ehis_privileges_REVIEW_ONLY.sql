-- REVIEW ONLY. This proposal was NOT executed against a hospital database.
-- Owner in the supplied contract: "AHAzSiTHYDPGDB01".
-- Preflight: capture pg_proc/proacl, pg_default_acl, table/column/schema ACLs, effective memberships,
-- security mode and pg_get_functiondef for BOTH supplied procedures. Resolve all current consumers.
-- psql variables must name NEW dedicated non-owner, non-superuser, non-BYPASSRLS roles.
-- Do not substitute digital_hprod or wards_hprod without reviewing their other business permissions.
-- The app's access view and its clinician/UHID mapping require separate hospital approval.
\if :{?APPROVED_EHIS_PRIVILEGE_REVIEW}
\else
\echo 'STOP: reviewed hospital approval and preflight evidence are required. No SQL executed.'
\quit 3
\endif

BEGIN;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';
REVOKE EXECUTE ON PROCEDURE ehis.sp_get_opemrnotes_nlp(varchar,refcursor) FROM PUBLIC;
REVOKE EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction(varchar,jsonb) FROM PUBLIC;
GRANT USAGE ON SCHEMA ehis TO :"apollo_read_role", :"apollo_write_role";
GRANT SELECT(id,opnumber,message,createddate,updateddate) ON ehis.opemrnotes_nlp TO :"apollo_read_role";
GRANT SELECT(id,opnumber,message,createddate,updateddate,ai_extraction_fields) ON ehis.opemrnotes_nlp TO :"apollo_write_role";
GRANT SELECT ON ehis.apollo_clinical_access TO :"apollo_read_role", :"apollo_write_role";
-- The supplied procedure changes updateddate as well as JSONB. A JSONB-only grant cannot execute it.
GRANT UPDATE(ai_extraction_fields,updateddate) ON ehis.opemrnotes_nlp TO :"apollo_write_role";
GRANT EXECUTE ON PROCEDURE ehis.sp_get_opemrnotes_nlp(varchar,refcursor) TO :"apollo_read_role";
GRANT EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction(varchar,jsonb) TO :"apollo_write_role";
-- Review future-object defaults separately, for the ACTUAL creating role:
-- ALTER DEFAULT PRIVILEGES FOR ROLE "AHAzSiTHYDPGDB01" IN SCHEMA ehis REVOKE EXECUTE ON ROUTINES FROM PUBLIC;
COMMIT;

-- Rollback: restore the EXACT captured ACLs/default privileges and memberships with the original grantors.
-- Do not restore blanket table UPDATE or PUBLIC execution without re-approving affected consumers.
-- This proposal changes no procedure body, source note, history row, or existing JSONB document.
-- Note-specific V2 remains a separate contract change: STAGE21__exact_note_v2_REVIEW_ONLY.sql.
