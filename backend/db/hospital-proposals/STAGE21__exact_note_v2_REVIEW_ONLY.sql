-- DBA proposal only. No migrations, ownership changes or grants. Install only on isolated test fixtures.
-- PostgreSQL resolves %TYPE from local metadata. Entitlement view and clinical timestamp semantics require approval.
CREATE PROCEDURE ehis.sp_update_opemrnotes_nlp_ai_extraction_v2(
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
    selected ehis.opemrnotes_nlp%ROWTYPE;
BEGIN
    affected_rows := 0;
    operation_status := 'Rejected';
    IF jsonb_typeof(p_document) IS DISTINCT FROM 'object'
       OR p_document->>'schemaVersion' IS DISTINCT FROM 'apollo.clinical-extraction.export.v1'
       OR p_document #>> '{source,opNoteId}' IS DISTINCT FROM p_note_id::text
       OR p_document #>> '{source,opNumber}' IS DISTINCT FROM p_opnumber
       OR p_document #>> '{source,uhid}' IS DISTINCT FROM p_uhid
       OR p_document #>> '{extraction,extractionId}' IS NULL THEN
        RETURN;
    END IF;
    SELECT * INTO selected FROM ehis.opemrnotes_nlp
      WHERE id = p_note_id AND opnumber = p_opnumber FOR UPDATE;
    IF NOT FOUND OR (SELECT count(*) FROM ehis.apollo_clinical_access
        WHERE subject_id = p_subject AND uhid = p_uhid AND opnumber = p_opnumber AND opnote_id = p_note_id::text) <> 1 THEN
        RETURN;
    END IF;
    IF selected.message IS DISTINCT FROM p_expected_message OR selected.updateddate IS DISTINCT FROM p_expected_updated THEN
        operation_status := 'SourceChanged';
    ELSIF selected.ai_extraction_fields = p_document THEN
        operation_status := 'AlreadySaved';
    ELSIF selected.ai_extraction_fields IS NOT NULL THEN
        operation_status := 'SaveConflict';
    ELSE
        UPDATE ehis.opemrnotes_nlp SET ai_extraction_fields = p_document
          WHERE id = p_note_id AND opnumber = p_opnumber AND ai_extraction_fields IS NULL
            AND message IS NOT DISTINCT FROM p_expected_message AND updateddate IS NOT DISTINCT FROM p_expected_updated;
        GET DIAGNOSTICS affected_rows = ROW_COUNT;
        IF affected_rows <> 1 THEN RAISE EXCEPTION 'Unexpected exact-note update count'; END IF;
        operation_status := 'Saved';
    END IF;
END
$body$;
