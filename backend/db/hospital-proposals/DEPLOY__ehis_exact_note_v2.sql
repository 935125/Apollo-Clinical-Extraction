-- Repeatable deployment script for exact-note v2 writeback on ehishyd.
-- Provenance: adapted from STAGE21__exact_note_v2_REVIEW_ONLY.sql to update both
-- ai_extraction_fields (jsonb) and updateddate (CURRENT_TIMESTAMP) for exactly one
-- (id, opnumber) row while preserving all other columns and sibling OP rows.
--
-- Usage (psql):
--   psql -h <host> -p 5432 -U l3_1080656 -d ehishyd \
--        -f backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql
--
-- Preconditions verified before DDL:
--   1. Schema ehis and table ehis.opemrnotes_nlp exist.
--   2. Unique single-column index exists on ehis.opemrnotes_nlp(id).
--   3. ai_extraction_fields is jsonb; updateddate is timestamp/timestamptz.
--   4. Does NOT modify v1 (sp_update_opemrnotes_nlp_ai_extraction), sp_get_opemrnotes_nlp, or any clinical rows.

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

DO $$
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
    IN p_note_id ehis.opemrnotes_nlp.id %TYPE,
    IN p_opnumber varchar(50),
    IN p_subject uuid,
    IN p_uhid text,
    IN p_expected_message text,
    IN p_expected_updated ehis.opemrnotes_nlp.updateddate %TYPE,
    IN p_document jsonb,
    OUT operation_status text,
    OUT affected_rows integer
) LANGUAGE plpgsql SECURITY INVOKER
SET search_path = pg_catalog AS $body$
-- ============================================================================
-- ROUTINE NAME:   ehis.sp_update_opemrnotes_nlp_ai_extraction_v2()
-- DESCRIPTION:    Exact-note stored procedure updating ai_extraction_fields
--                 (jsonb) and updateddate for exactly one (id, opnumber) row
--                 in ehis.opemrnotes_nlp, aligned with ehis.sp_get_opemrnotes_nlp.
--                 Enforces ehis.apollo_clinical_access when present.
-- Version 2   :   04-Dec-2026 --- Exact-note update with conditional access view
-- ============================================================================
DECLARE
    selected record;
    v_access_count integer;
BEGIN
    affected_rows := 0;
    operation_status := 'Rejected';
    IF p_note_id IS NULL OR nullif(btrim(p_note_id::text), '') IS NULL
        OR p_opnumber IS NULL OR nullif(btrim(p_opnumber), '') IS NULL
        OR char_length(p_opnumber) > 50 OR p_subject IS NULL
        OR p_uhid IS NULL OR nullif(btrim(p_uhid), '') IS NULL
        OR jsonb_typeof(p_document) IS DISTINCT FROM 'object'
        OR p_document->>'schemaVersion' IS DISTINCT FROM 'apollo.clinical-extraction.export.v1'
        OR p_document#>>'{source,sourceSystem}' IS DISTINCT FROM 'ehis.opemrnotes_nlp'
        OR p_document#>>'{source,opNoteId}' IS DISTINCT FROM p_note_id::text
        OR p_document#>>'{source,opNumber}' IS DISTINCT FROM p_opnumber
        OR p_document#>>'{source,uhid}' IS DISTINCT FROM p_uhid
        OR nullif(btrim(p_document#>>'{extraction,extractionId}'), '') IS NULL THEN
        RETURN;
    END IF;

    SELECT message::text AS message, updateddate, ai_extraction_fields INTO selected
    FROM ehis.opemrnotes_nlp
    WHERE id = p_note_id AND opnumber = p_opnumber
    FOR UPDATE;
    IF NOT FOUND THEN
        RETURN;
    END IF;

    IF to_regclass('ehis.apollo_clinical_access') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM ehis.apollo_clinical_access WHERE subject_id = $1 AND uhid = $2 AND opnumber = $3 AND opnote_id = $4'
            INTO v_access_count
            USING p_subject, p_uhid, p_opnumber, p_note_id::text;
        IF v_access_count <> 1 THEN
            RETURN;
        END IF;
    END IF;

    IF selected.message::text IS DISTINCT FROM p_expected_message
        OR selected.updateddate IS DISTINCT FROM p_expected_updated THEN
        operation_status := 'SourceChanged';
    ELSIF selected.ai_extraction_fields = p_document THEN
        operation_status := 'AlreadySaved';
    ELSIF selected.ai_extraction_fields IS NOT NULL THEN
        operation_status := 'SaveConflict';
    ELSE
        UPDATE ehis.opemrnotes_nlp
        SET ai_extraction_fields = p_document,
            updateddate = CURRENT_TIMESTAMP
        WHERE id = p_note_id AND opnumber = p_opnumber
            AND ai_extraction_fields IS NULL
            AND message::text IS NOT DISTINCT FROM p_expected_message
            AND updateddate IS NOT DISTINCT FROM p_expected_updated;
        GET DIAGNOSTICS affected_rows = ROW_COUNT;
        IF affected_rows <> 1 THEN
            RAISE EXCEPTION 'Unexpected exact-note update count';
        END IF;
        operation_status := 'Saved';
    END IF;
END $body$;

REVOKE ALL ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2 FROM PUBLIC;
GRANT EXECUTE ON PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2 TO CURRENT_USER;

COMMIT;

-- Verify procedure metadata and output exact SHA-256 expected by ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256
SELECT p.oid::regprocedure AS procedure_signature,
       pg_get_userbyid(p.proowner) AS owner,
       p.prosecdef AS is_security_definer,
       p.proacl,
       encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex') AS approved_definition_sha256
FROM pg_proc p
JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'ehis' AND p.proname = 'sp_update_opemrnotes_nlp_ai_extraction_v2';
