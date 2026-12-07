-- DISPOSABLE DEPLOYMENT-CONTRACT ONLY. Not an institutional migration.
-- Render identifier tokens only after fixture target/marker verification.
-- __schema__, __runtime__, __owner__, __guard__, __writer__, __checksum__.
-- Existing V0001-V0013 and hospital deployment proposals remain historical evidence.
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '20s';
DO $preflight$
BEGIN
    IF left(current_database(),length('cx_audit_test')) <> 'cx_audit_test'
       OR inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet AND inet_server_addr() IS DISTINCT FROM '::1'::inet
       OR (SELECT shobj_description(oid,'pg_database') FROM pg_database WHERE datname=current_database())
           IS DISTINCT FROM 'apollo-disposable-synthetic-test-only' THEN
        RAISE EXCEPTION 'V0014 is restricted to marked disposable deployment contracts' USING ERRCODE='42501';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('__runtime__','__owner__','__guard__','__writer__')
               AND (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication))
       OR (SELECT count(*) FROM pg_roles WHERE rolname IN ('__runtime__','__owner__','__guard__','__writer__')) <> 4
       OR EXISTS (SELECT 1 FROM pg_auth_members WHERE member IN
           (SELECT oid FROM pg_roles WHERE rolname IN ('__runtime__','__owner__','__guard__','__writer__')))
       OR EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('__owner__','__guard__','__writer__') AND rolcanlogin) THEN
        RAISE EXCEPTION 'Invalid disposable authorization roles' USING ERRCODE='42501';
    END IF;
END $preflight$;

CREATE TABLE IF NOT EXISTS "__schema__".apollo_database_principals(
    login_oid oid PRIMARY KEY,
    subject_id uuid NOT NULL CHECK (subject_id <> '00000000-0000-0000-0000-000000000000'),
    active boolean NOT NULL DEFAULT false
);
CREATE TABLE IF NOT EXISTS "__schema__".apollo_security_migrations(
    version text PRIMARY KEY,
    sha256 text NOT NULL CHECK(length(sha256)=64),
    applied_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
);
DO $receipt$
BEGIN
    IF EXISTS (SELECT 1 FROM "__schema__".apollo_security_migrations
               WHERE version='V0014' AND sha256 <> '__checksum__') THEN
        RAISE EXCEPTION 'V0014 checksum mismatch';
    END IF;
END $receipt$;
ALTER TABLE "__schema__".apollo_database_principals OWNER TO "__guard__";
ALTER TABLE "__schema__".apollo_security_migrations OWNER TO "__owner__";
ALTER TABLE "__schema__".opemrnotes_nlp OWNER TO "__owner__";
REVOKE ALL ON SCHEMA "__schema__" FROM PUBLIC, "__runtime__";
GRANT USAGE ON SCHEMA "__schema__" TO "__runtime__", "__guard__", "__writer__", "__owner__";
REVOKE ALL ON "__schema__".apollo_database_principals, "__schema__".apollo_security_migrations FROM PUBLIC, "__runtime__";
GRANT SELECT ON "__schema__".apollo_security_migrations TO "__runtime__";
GRANT SELECT, UPDATE(active) ON "__schema__".apollo_database_principals TO "__writer__";
GRANT SELECT ON "__schema__".apollo_clinical_access TO "__guard__", "__writer__";
-- Required solely for FOR SHARE locking on the approved updatable entitlement view.
GRANT UPDATE ON "__schema__".apollo_clinical_access TO "__writer__";
REVOKE ALL ON "__schema__".opemrnotes_nlp FROM PUBLIC, "__runtime__", "__writer__";
GRANT SELECT(id,opnumber,message,createddate,updateddate,ai_extraction_fields),
      UPDATE(ai_extraction_fields,updateddate) ON "__schema__".opemrnotes_nlp TO "__runtime__", "__writer__";

CREATE OR REPLACE FUNCTION "__schema__".apollo_bound_subject() RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $subject$
    SELECT subject_id FROM "__schema__".apollo_database_principals
    WHERE login_oid=SESSION_USER::regrole::oid AND active
$subject$;
ALTER FUNCTION "__schema__".apollo_bound_subject() OWNER TO "__guard__";
REVOKE ALL ON FUNCTION "__schema__".apollo_bound_subject() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION "__schema__".apollo_bound_subject() TO "__runtime__", "__writer__", "__owner__";

-- Preserve the original approved five-column entitlement contract behind a filtered view.
-- The disposable fixture owns this view. An institutional view requires separate DBA approval.
DO $view$
BEGIN
    IF to_regclass('"__schema__".apollo_clinical_access_source') IS NULL THEN
        ALTER VIEW "__schema__".apollo_clinical_access RENAME TO apollo_clinical_access_source;
    END IF;
END $view$;
REVOKE ALL ON "__schema__".apollo_clinical_access_source FROM PUBLIC,"__runtime__";
GRANT SELECT,UPDATE ON "__schema__".apollo_clinical_access_source TO "__owner__";
CREATE OR REPLACE VIEW "__schema__".apollo_clinical_access WITH(security_barrier=true) AS
    SELECT subject_id,uhid,opnumber,opnote_id,visit_date FROM "__schema__".apollo_clinical_access_source
    WHERE subject_id="__schema__".apollo_bound_subject();
ALTER VIEW "__schema__".apollo_clinical_access OWNER TO "__owner__";
REVOKE ALL ON "__schema__".apollo_clinical_access FROM PUBLIC,"__runtime__";
GRANT SELECT ON "__schema__".apollo_clinical_access TO "__runtime__","__guard__","__writer__";
GRANT UPDATE ON "__schema__".apollo_clinical_access TO "__writer__";

CREATE OR REPLACE FUNCTION "__schema__".apollo_note_authorized(chosen_op text,chosen_note text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $scope$
    SELECT count(*)=1 FROM "__schema__".apollo_clinical_access
    WHERE subject_id="__schema__".apollo_bound_subject() AND opnumber=chosen_op AND opnote_id=chosen_note
$scope$;
ALTER FUNCTION "__schema__".apollo_note_authorized(text,text) OWNER TO "__guard__";
REVOKE ALL ON FUNCTION "__schema__".apollo_note_authorized(text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION "__schema__".apollo_note_authorized(text,text) TO "__runtime__", "__writer__", "__owner__";

ALTER TABLE "__schema__".opemrnotes_nlp ENABLE ROW LEVEL SECURITY;
ALTER TABLE "__schema__".opemrnotes_nlp FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS apollo_note_read ON "__schema__".opemrnotes_nlp;
DROP POLICY IF EXISTS apollo_note_write ON "__schema__".opemrnotes_nlp;
CREATE POLICY apollo_note_read ON "__schema__".opemrnotes_nlp FOR SELECT
    USING ("__schema__".apollo_note_authorized(opnumber::text,id::text));
CREATE POLICY apollo_note_write ON "__schema__".opemrnotes_nlp FOR UPDATE
    USING ("__schema__".apollo_note_authorized(opnumber::text,id::text))
    WITH CHECK ("__schema__".apollo_note_authorized(opnumber::text,id::text));

CREATE OR REPLACE FUNCTION "__schema__".apollo_output_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $immutable$
BEGIN
    IF current_user='__writer__' THEN
        IF (to_jsonb(NEW)-'ai_extraction_fields'-'updateddate')
               IS DISTINCT FROM (to_jsonb(OLD)-'ai_extraction_fields'-'updateddate')
           OR OLD.ai_extraction_fields IS NOT NULL AND NEW.ai_extraction_fields IS DISTINCT FROM OLD.ai_extraction_fields THEN
            RAISE EXCEPTION 'Immutable clinical source or existing extraction' USING ERRCODE='42501';
        END IF;
    ELSIF NOT pg_has_role(current_user,'__owner__','MEMBER') THEN
        RAISE EXCEPTION 'Output mutation requires the approved routine' USING ERRCODE='42501';
    END IF;
    RETURN NEW;
END $immutable$;
ALTER FUNCTION "__schema__".apollo_output_guard() OWNER TO "__owner__";
REVOKE ALL ON FUNCTION "__schema__".apollo_output_guard() FROM PUBLIC;
DROP TRIGGER IF EXISTS apollo_output_guard ON "__schema__".opemrnotes_nlp;
CREATE TRIGGER apollo_output_guard BEFORE UPDATE ON "__schema__".opemrnotes_nlp
    FOR EACH ROW EXECUTE FUNCTION "__schema__".apollo_output_guard();

CREATE OR REPLACE PROCEDURE "__schema__".sp_update_opemrnotes_nlp_ai_extraction_v2(
    IN p_note_id "__schema__".opemrnotes_nlp.id %TYPE, IN p_opnumber varchar(50),
    IN p_subject uuid, IN p_uhid text, IN p_expected_message text,
    IN p_expected_updated "__schema__".opemrnotes_nlp.updateddate %TYPE, IN p_document jsonb,
    OUT operation_status text, OUT affected_rows integer
) LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $write$
DECLARE selected record; binding uuid; access_count integer;
BEGIN
    affected_rows:=0; operation_status:='Rejected';
    -- Lock the protected mapping, not a caller-controlled GUC. Role OIDs prevent name reuse.
    SELECT subject_id INTO binding FROM "__schema__".apollo_database_principals
    WHERE login_oid=SESSION_USER::regrole::oid AND active FOR SHARE;
    IF binding IS NULL OR binding IS DISTINCT FROM p_subject THEN RETURN; END IF;
    IF p_note_id IS NULL OR nullif(btrim(p_note_id::text),'') IS NULL
       OR p_opnumber IS NULL OR nullif(btrim(p_opnumber),'') IS NULL OR char_length(p_opnumber)>50
       OR p_uhid IS NULL OR nullif(btrim(p_uhid),'') IS NULL
       OR jsonb_typeof(p_document) IS DISTINCT FROM 'object'
       OR p_document->>'schemaVersion' IS DISTINCT FROM 'apollo.clinical-extraction.export.v1'
       OR p_document#>>'{source,sourceSystem}' IS DISTINCT FROM 'ehis.opemrnotes_nlp'
       OR p_document#>>'{source,opNoteId}' IS DISTINCT FROM p_note_id::text
       OR p_document#>>'{source,opNumber}' IS DISTINCT FROM p_opnumber
       OR p_document#>>'{source,uhid}' IS DISTINCT FROM p_uhid
       OR nullif(btrim(p_document#>>'{extraction,extractionId}'),'') IS NULL THEN RETURN; END IF;
    SELECT count(*) INTO access_count FROM (
        SELECT 1 FROM "__schema__".apollo_clinical_access
        WHERE subject_id=binding AND uhid=p_uhid AND opnumber=p_opnumber AND opnote_id=p_note_id::text
        FOR SHARE
    ) authorized;
    IF access_count<>1 THEN RETURN; END IF;
    SELECT message::text AS message,updateddate,ai_extraction_fields INTO selected
    FROM "__schema__".opemrnotes_nlp WHERE id=p_note_id AND opnumber=p_opnumber FOR UPDATE;
    IF NOT FOUND THEN RETURN; END IF;
    IF selected.message IS DISTINCT FROM p_expected_message OR selected.updateddate IS DISTINCT FROM p_expected_updated THEN
        operation_status:='SourceChanged';
    ELSIF selected.ai_extraction_fields=p_document THEN operation_status:='AlreadySaved';
    ELSIF selected.ai_extraction_fields IS NOT NULL THEN operation_status:='SaveConflict';
    ELSE
        UPDATE "__schema__".opemrnotes_nlp SET ai_extraction_fields=p_document,updateddate=CURRENT_TIMESTAMP
        WHERE id=p_note_id AND opnumber=p_opnumber AND ai_extraction_fields IS NULL
          AND message::text IS NOT DISTINCT FROM p_expected_message AND updateddate IS NOT DISTINCT FROM p_expected_updated;
        GET DIAGNOSTICS affected_rows=ROW_COUNT;
        IF affected_rows<>1 THEN RAISE EXCEPTION 'Unexpected exact-note update count'; END IF;
        operation_status:='Saved';
    END IF;
END $write$;
ALTER PROCEDURE "__schema__".sp_update_opemrnotes_nlp_ai_extraction_v2 OWNER TO "__writer__";
REVOKE ALL ON PROCEDURE "__schema__".sp_update_opemrnotes_nlp_ai_extraction_v2 FROM PUBLIC;
GRANT EXECUTE ON PROCEDURE "__schema__".sp_update_opemrnotes_nlp_ai_extraction_v2 TO "__runtime__";
INSERT INTO "__schema__".apollo_security_migrations(version,sha256) VALUES('V0014','__checksum__') ON CONFLICT(version) DO NOTHING;
COMMIT;
