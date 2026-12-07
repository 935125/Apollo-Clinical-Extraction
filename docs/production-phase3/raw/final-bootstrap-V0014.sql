\set VERBOSITY verbose
-- DISPOSABLE DEPLOYMENT-CONTRACT ONLY. Not an institutional migration.
-- Render identifier tokens only after fixture target/marker verification.
-- foundry_test_13b89e181eb94e83ad67427a52be136f_ehis, foundry_test_13b89e181eb94e83ad67427a52be136f_user, foundry_test_13b89e181eb94e83ad67427a52be136f_owner, foundry_test_13b89e181eb94e83ad67427a52be136f_guard, foundry_test_13b89e181eb94e83ad67427a52be136f_writer, d41523288b94491262384339db6179600fbf9e93b4e572eb6c9d3d9e084158d1.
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
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('foundry_test_13b89e181eb94e83ad67427a52be136f_user','foundry_test_13b89e181eb94e83ad67427a52be136f_owner','foundry_test_13b89e181eb94e83ad67427a52be136f_guard','foundry_test_13b89e181eb94e83ad67427a52be136f_writer')
               AND (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication))
       OR (SELECT count(*) FROM pg_roles WHERE rolname IN ('foundry_test_13b89e181eb94e83ad67427a52be136f_user','foundry_test_13b89e181eb94e83ad67427a52be136f_owner','foundry_test_13b89e181eb94e83ad67427a52be136f_guard','foundry_test_13b89e181eb94e83ad67427a52be136f_writer')) <> 4
       OR EXISTS (SELECT 1 FROM pg_auth_members WHERE member IN
           (SELECT oid FROM pg_roles WHERE rolname IN ('foundry_test_13b89e181eb94e83ad67427a52be136f_user','foundry_test_13b89e181eb94e83ad67427a52be136f_owner','foundry_test_13b89e181eb94e83ad67427a52be136f_guard','foundry_test_13b89e181eb94e83ad67427a52be136f_writer')))
       OR EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('foundry_test_13b89e181eb94e83ad67427a52be136f_owner','foundry_test_13b89e181eb94e83ad67427a52be136f_guard','foundry_test_13b89e181eb94e83ad67427a52be136f_writer') AND rolcanlogin) THEN
        RAISE EXCEPTION 'Invalid disposable authorization roles' USING ERRCODE='42501';
    END IF;
END $preflight$;

CREATE TABLE IF NOT EXISTS "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_database_principals(
    login_oid oid PRIMARY KEY,
    subject_id uuid NOT NULL CHECK (subject_id <> '00000000-0000-0000-0000-000000000000'),
    active boolean NOT NULL DEFAULT false
);
CREATE TABLE IF NOT EXISTS "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_security_migrations(
    version text PRIMARY KEY,
    sha256 text NOT NULL CHECK(length(sha256)=64),
    applied_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
);
DO $receipt$
BEGIN
    IF EXISTS (SELECT 1 FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_security_migrations
               WHERE version='V0014' AND sha256 <> 'd41523288b94491262384339db6179600fbf9e93b4e572eb6c9d3d9e084158d1') THEN
        RAISE EXCEPTION 'V0014 checksum mismatch';
    END IF;
END $receipt$;
ALTER TABLE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_database_principals OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_guard";
ALTER TABLE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_security_migrations OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";
ALTER TABLE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";
REVOKE ALL ON SCHEMA "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis" FROM PUBLIC, "foundry_test_13b89e181eb94e83ad67427a52be136f_user";
GRANT USAGE ON SCHEMA "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis" TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user", "foundry_test_13b89e181eb94e83ad67427a52be136f_guard", "foundry_test_13b89e181eb94e83ad67427a52be136f_writer", "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";
REVOKE ALL ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_database_principals, "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_security_migrations FROM PUBLIC, "foundry_test_13b89e181eb94e83ad67427a52be136f_user";
GRANT SELECT ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_security_migrations TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user";
GRANT SELECT, UPDATE(active) ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_database_principals TO "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";
GRANT SELECT ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access TO "foundry_test_13b89e181eb94e83ad67427a52be136f_guard", "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";
-- Required solely for FOR SHARE locking on the approved updatable entitlement view.
GRANT UPDATE ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access TO "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";
REVOKE ALL ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp FROM PUBLIC, "foundry_test_13b89e181eb94e83ad67427a52be136f_user", "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";
GRANT SELECT(id,opnumber,message,createddate,updateddate,ai_extraction_fields),
      UPDATE(ai_extraction_fields,updateddate) ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user", "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";

CREATE OR REPLACE FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_bound_subject() RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $subject$
    SELECT subject_id FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_database_principals
    WHERE login_oid=SESSION_USER::regrole::oid AND active
$subject$;
ALTER FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_bound_subject() OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_guard";
REVOKE ALL ON FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_bound_subject() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_bound_subject() TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user", "foundry_test_13b89e181eb94e83ad67427a52be136f_writer", "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";

-- Preserve the original approved five-column entitlement contract behind a filtered view.
-- The disposable fixture owns this view. An institutional view requires separate DBA approval.
DO $view$
BEGIN
    IF to_regclass('"foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access_source') IS NULL THEN
        ALTER VIEW "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access RENAME TO apollo_clinical_access_source;
    END IF;
END $view$;
REVOKE ALL ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access_source FROM PUBLIC,"foundry_test_13b89e181eb94e83ad67427a52be136f_user";
GRANT SELECT,UPDATE ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access_source TO "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";
CREATE OR REPLACE VIEW "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access WITH(security_barrier=true) AS
    SELECT subject_id,uhid,opnumber,opnote_id,visit_date FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access_source
    WHERE subject_id="foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_bound_subject();
ALTER VIEW "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";
REVOKE ALL ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access FROM PUBLIC,"foundry_test_13b89e181eb94e83ad67427a52be136f_user";
GRANT SELECT ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user","foundry_test_13b89e181eb94e83ad67427a52be136f_guard","foundry_test_13b89e181eb94e83ad67427a52be136f_writer";
GRANT UPDATE ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access TO "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";

CREATE OR REPLACE FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(chosen_op text,chosen_note text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $scope$
    SELECT count(*)=1 FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access
    WHERE subject_id="foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_bound_subject() AND opnumber=chosen_op AND opnote_id=chosen_note
$scope$;
ALTER FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(text,text) OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_guard";
REVOKE ALL ON FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(text,text) TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user", "foundry_test_13b89e181eb94e83ad67427a52be136f_writer", "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";

ALTER TABLE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp ENABLE ROW LEVEL SECURITY;
ALTER TABLE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS apollo_note_read ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp;
DROP POLICY IF EXISTS apollo_note_write ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp;
CREATE POLICY apollo_note_read ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp FOR SELECT
    USING ("foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(opnumber::text,id::text));
CREATE POLICY apollo_note_write ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp FOR UPDATE
    USING ("foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(opnumber::text,id::text))
    WITH CHECK ("foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_note_authorized(opnumber::text,id::text));

CREATE OR REPLACE FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_output_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $immutable$
BEGIN
    IF current_user='foundry_test_13b89e181eb94e83ad67427a52be136f_writer' THEN
        IF (to_jsonb(NEW)-'ai_extraction_fields'-'updateddate')
               IS DISTINCT FROM (to_jsonb(OLD)-'ai_extraction_fields'-'updateddate')
           OR OLD.ai_extraction_fields IS NOT NULL AND NEW.ai_extraction_fields IS DISTINCT FROM OLD.ai_extraction_fields THEN
            RAISE EXCEPTION 'Immutable clinical source or existing extraction' USING ERRCODE='42501';
        END IF;
    ELSIF NOT pg_has_role(current_user,'foundry_test_13b89e181eb94e83ad67427a52be136f_owner','MEMBER') THEN
        RAISE EXCEPTION 'Output mutation requires the approved routine' USING ERRCODE='42501';
    END IF;
    RETURN NEW;
END $immutable$;
ALTER FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_output_guard() OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_owner";
REVOKE ALL ON FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_output_guard() FROM PUBLIC;
DROP TRIGGER IF EXISTS apollo_output_guard ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp;
CREATE TRIGGER apollo_output_guard BEFORE UPDATE ON "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp
    FOR EACH ROW EXECUTE FUNCTION "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_output_guard();

CREATE OR REPLACE PROCEDURE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".sp_update_opemrnotes_nlp_ai_extraction_v2(
    IN p_note_id "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp.id %TYPE, IN p_opnumber varchar(50),
    IN p_subject uuid, IN p_uhid text, IN p_expected_message text,
    IN p_expected_updated "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp.updateddate %TYPE, IN p_document jsonb,
    OUT operation_status text, OUT affected_rows integer
) LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $write$
DECLARE selected record; binding uuid; access_count integer;
BEGIN
    affected_rows:=0; operation_status:='Rejected';
    -- Lock the protected mapping, not a caller-controlled GUC. Role OIDs prevent name reuse.
    SELECT subject_id INTO binding FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_database_principals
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
        SELECT 1 FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_clinical_access
        WHERE subject_id=binding AND uhid=p_uhid AND opnumber=p_opnumber AND opnote_id=p_note_id::text
        FOR SHARE
    ) authorized;
    IF access_count<>1 THEN RETURN; END IF;
    SELECT message::text AS message,updateddate,ai_extraction_fields INTO selected
    FROM "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp WHERE id=p_note_id AND opnumber=p_opnumber FOR UPDATE;
    IF NOT FOUND THEN RETURN; END IF;
    IF selected.message IS DISTINCT FROM p_expected_message OR selected.updateddate IS DISTINCT FROM p_expected_updated THEN
        operation_status:='SourceChanged';
    ELSIF selected.ai_extraction_fields=p_document THEN operation_status:='AlreadySaved';
    ELSIF selected.ai_extraction_fields IS NOT NULL THEN operation_status:='SaveConflict';
    ELSE
        UPDATE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".opemrnotes_nlp SET ai_extraction_fields=p_document,updateddate=CURRENT_TIMESTAMP
        WHERE id=p_note_id AND opnumber=p_opnumber AND ai_extraction_fields IS NULL
          AND message::text IS NOT DISTINCT FROM p_expected_message AND updateddate IS NOT DISTINCT FROM p_expected_updated;
        GET DIAGNOSTICS affected_rows=ROW_COUNT;
        IF affected_rows<>1 THEN RAISE EXCEPTION 'Unexpected exact-note update count'; END IF;
        operation_status:='Saved';
    END IF;
END $write$;
ALTER PROCEDURE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".sp_update_opemrnotes_nlp_ai_extraction_v2 OWNER TO "foundry_test_13b89e181eb94e83ad67427a52be136f_writer";
REVOKE ALL ON PROCEDURE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".sp_update_opemrnotes_nlp_ai_extraction_v2 FROM PUBLIC;
GRANT EXECUTE ON PROCEDURE "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".sp_update_opemrnotes_nlp_ai_extraction_v2 TO "foundry_test_13b89e181eb94e83ad67427a52be136f_user";
INSERT INTO "foundry_test_13b89e181eb94e83ad67427a52be136f_ehis".apollo_security_migrations(version,sha256) VALUES('V0014','d41523288b94491262384339db6179600fbf9e93b4e572eb6c9d3d9e084158d1') ON CONFLICT(version) DO NOTHING;
COMMIT;
