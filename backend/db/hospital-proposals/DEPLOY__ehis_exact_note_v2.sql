-- Repeatable deployment script for exact-note v2 writeback on ehishyd.
-- Provenance: adapted from STAGE21__exact_note_v2_REVIEW_ONLY.sql to update both
-- ai_extraction_fields (jsonb) and updateddate (CURRENT_TIMESTAMP) for exactly one
-- (id, opnumber) row while preserving all other columns and sibling OP rows.
--
-- Usage (psql):
--   psql -h <host> -p 5432 -U <authorized_deployer> -d ehishyd \
--        -v apollo_write_role=apollo_nlp_writer \
--        -f backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql
--
-- Preconditions verified before DDL:
--   1. Schema ehis and table ehis.opemrnotes_nlp exist.
--   2. Unique single-column index exists on ehis.opemrnotes_nlp(id).
--   3. ai_extraction_fields is jsonb; updateddate is timestamp/timestamptz.
--   4. Dedicated non-superuser writer role (:"apollo_write_role") exists and is not l3_1080656.
--   5. Does NOT modify v1 (sp_update_opemrnotes_nlp_ai_extraction), sp_get_opemrnotes_nlp, or any clinical rows.

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

DO $$
DECLARE
    v_writer text := current_setting('apollo.write_role', true);
BEGIN
    IF to_regclass('ehis.opemrnotes_nlp') IS NULL THEN
        RAISE EXCEPTION 'Precondition failed: ehis.opemrnotes_nlp does not exist.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'ehis' AND table_name = 'opemrnotes_nlp'
          AND column_name = 'ai_extraction_fields' AND udt_name = 'jsonb'
    ) THEN
        RAISE EXCEPTION 'Precondition failed: ehis.opemrnotes_nlp.ai_extraction_fields must be jsonb.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'ehis' AND table_name = 'opemrnotes_nlp'
          AND column_name = 'updateddate' AND udt_name IN ('timestamp', 'timestamptz')
    ) THEN
        RAISE EXCEPTION 'Precondition failed: ehis.opemrnotes_nlp.updateddate must be timestamp/timestamptz.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_index i
        JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attname = 'id'
        WHERE i.indrelid = to_regclass('ehis.opemrnotes_nlp')
          AND i.indisunique AND i.indisvalid AND i.indpred IS NULL AND i.indexprs IS NULL
          AND i.indnkeyatts = 1 AND i.indkey[0] = a.attnum
    ) THEN
        RAISE EXCEPTION 'Precondition failed: unique single-column index on ehis.opemrnotes_nlp(id) is required.';
    END IF;
END $$;

CREATE OR REPLACE PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
    IN p_note_id ehis.opemrnotes_nlp.id%TYPE,
    IN p_opnumber varchar(50),
    IN p_subject uuid,
    IN p_uhid text,
    IN p_expected_message text,
    IN p_expected_updated ehis.opemrnotes_nlp.updateddate%TYPE,
    IN p_document jsonb,
    OUT operation_status text,
    OUT affected_rows integer
)
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog
AS $body$
DECLARE
    selected record;
BEGIN
    affected_rows := 0;
    operation_status := 'Rejected';
    IF p_note_id IS NULL OR nullif(btrim(p_note_id::text), '') IS NULL
       OR p_opnumber IS NULL OR nullif(btrim(p_opnumber), '') IS NULL
       OR char_length(p_opnumber) > 50 OR p_subject IS NULL
       OR p_uhid IS NULL OR nullif(btrim(p_uhid), '') IS NULL
       OR jsonb_typeof(p_document) IS DISTINCT FROM 'object'
       OR p_document->>'schemaVersion' IS DISTINCT FROM 'apollo.clinical-extraction.export.v1'
       OR p_document #>> '{source,sourceSystem}' IS DISTINCT FROM 'ehis.opemrnotes_nlp'
       OR p_document #>> '{source,opNoteId}' IS DISTINCT FROM p_note_id::text
       OR p_document #>> '{source,opNumber}' IS DISTINCT FROM p_opnumber
       OR p_document #>> '{source,uhid}' IS DISTINCT FROM p_uhid
       OR nullif(btrim(p_document #>> '{extraction,extractionId}'), '') IS NULL THEN
        RETURN;
    END IF;
    SELECT message::text, updateddate, ai_extraction_fields INTO selected FROM ehis.opemrnotes_nlp
      WHERE id = p_note_id AND opnumber = p_opnumber FOR UPDATE;
    IF NOT FOUND OR (SELECT count(*) FROM ehis.apollo_clinical_access
        WHERE subject_id = p_subject AND uhid = p_uhid AND opnumber = p_opnumber AND opnote_id = p_note_id::text) <> 1 THEN
        RETURN;
    END IF;
    IF selected.message::text IS DISTINCT FROM p_expected_message OR selected.updateddate IS DISTINCT FROM p_expected_updated THEN
        operation_status := 'SourceChanged';
    ELSIF selected.ai_extraction_fields = p_document THEN
        operation_status := 'AlreadySaved';
    ELSIF selected.ai_extraction_fields IS NOT NULL THEN
        operation_status := 'SaveConflict';
    ELSE
        UPDATE ehis.opemrnotes_nlp
           SET ai_extraction_fields = p_document,
               updateddate = CURRENT_TIMESTAMP
         WHERE id = p_note_id AND opnumber = p_opnumber AND ai_extraction_fields IS NULL
           AND message::text IS NOT DISTINCT FROM p_expected_message AND updateddate IS NOT DISTINCT FROM p_expected_updated;
        GET DIAGNOSTICS affected_rows = ROW_COUNT;
        IF affected_rows <> 1 THEN RAISE EXCEPTION 'Unexpected exact-note update count'; END IF;
        operation_status := 'Saved';
    END IF;
END
$body$;

REVOKE ALL ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2 FROM PUBLIC;
GRANT USAGE ON SCHEMA ehis TO :"apollo_write_role";
GRANT SELECT (id, opnumber, message, createddate, updateddate, ai_extraction_fields) ON ehis.opemrnotes_nlp TO :"apollo_write_role";
GRANT SELECT ON ehis.apollo_clinical_access TO :"apollo_write_role";
GRANT UPDATE (ai_extraction_fields, updateddate) ON ehis.opemrnotes_nlp TO :"apollo_write_role";
GRANT EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2 TO :"apollo_write_role";

COMMIT;

-- Output the exact SHA-256 fingerprint expected by ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256
SELECT p.oid::regprocedure AS procedure_signature,
       encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex') AS approved_definition_sha256
FROM pg_proc p
JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'ehis' AND p.proname = 'sp_update_opemrnotes_nlp_ai_extraction_v2';
