-- ============================================================================
-- APOLLO STAGE 21.2 — EHIS UAT DBA DEPLOYMENT SCRIPT (REVIEW ONLY)
-- ============================================================================
-- TARGET DATABASE : ehishyd (UAT ONLY — NEVER RUN AUTOMATICALLY)
-- TARGET SCHEMA   : ehis
-- OBJECT CREATED  : PROCEDURE ehis.sp_list_opemrnotes_nlp(...)
-- CLINICAL DATA   : READ-ONLY ROUTINE — ZERO MODIFICATIONS TO SOURCE RECORDS
--
-- EXECUTION INSTRUCTIONS FOR AUTHORIZED DBA (ON HOSPITAL VPN):
--   1. Replace <APPROVED_SCHEMA_OWNER> and <APPROVED_READ_ONLY_ROLE> below.
--   2. Inspect ehis.opemrnotes_nlp.createddate type & timezone (see EHIS_UAT_DBA_REVIEW.md).
--      If createddate is timestamp without time zone stored in Asia/Kolkata, confirm
--      and set ClinicalWorkspace:Ehis:CreatedDateTimezone = "Asia/Kolkata" (or "UTC").
--   3. Run on hospital VPN with verified TLS:
--      psql "host=<EHIS_UAT_HOST> port=5432 dbname=ehishyd user=<DBA_ADMIN_ROLE> sslmode=verify-full sslrootcert=<ROOT_CA_PEM>" \
--           -v ON_ERROR_STOP=1 -f docs/stage21-evidence/ehis-uat/EHIS_UAT_DBA_DEPLOYMENT.sql
--   4. Run the optional CONCURRENTLY index statement (Section B below) OUTSIDE any
--      transaction block after checking existing indexes via EHIS_UAT_VERIFICATION.sql.
--   5. Run EHIS_UAT_VERIFICATION.sql and deliver the signed SHA-256 fingerprint.
-- ============================================================================

BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '30s';

-- ============================================================================
-- SECTION A.1: PREREQUISITE PREFLIGHT CHECKS (FAIL CLOSED)
-- ============================================================================
DO $preflight$
DECLARE
    v_missing_source_cols integer;
    v_missing_access_cols integer;
    v_has_unique_id       boolean;
BEGIN
    IF current_database() <> 'ehishyd' THEN
        RAISE EXCEPTION 'Target database must be ehishyd (connected to: %)', current_database();
    END IF;

    IF to_regnamespace('ehis') IS NULL THEN
        RAISE EXCEPTION 'Required schema ehis does not exist in database %', current_database();
    END IF;

    IF to_regclass('ehis.opemrnotes_nlp') IS NULL THEN
        RAISE EXCEPTION 'Required table ehis.opemrnotes_nlp does not exist.';
    END IF;

    SELECT count(*) INTO v_missing_source_cols
    FROM unnest(ARRAY['id','opnumber','message','createddate','updateddate']) req(col)
    WHERE NOT EXISTS (
        SELECT 1
        FROM information_schema.columns c
        WHERE c.table_schema = 'ehis'
          AND c.table_name = 'opemrnotes_nlp'
          AND c.column_name = req.col
    );
    IF v_missing_source_cols > 0 THEN
        RAISE EXCEPTION 'ehis.opemrnotes_nlp is missing % required column(s).', v_missing_source_cols;
    END IF;

    SELECT EXISTS (
        SELECT 1
        FROM pg_index i
        JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attname = 'id'
        WHERE i.indrelid = to_regclass('ehis.opemrnotes_nlp')
          AND i.indisunique
          AND i.indisvalid
          AND i.indpred IS NULL
          AND i.indexprs IS NULL
          AND i.indnkeyatts = 1
          AND i.indkey[0] = a.attnum
    ) INTO v_has_unique_id;
    IF NOT v_has_unique_id THEN
        RAISE EXCEPTION 'ehis.opemrnotes_nlp requires a valid single-column unique index on id.';
    END IF;

    -- Prerequisite check for the approved clinician authorization mapping view/table.
    IF to_regclass('ehis.apollo_clinical_access') IS NULL THEN
        RAISE EXCEPTION 'Prerequisite missing: ehis.apollo_clinical_access does not exist. Deploy and approve the entitlement view before deploying sp_list_opemrnotes_nlp.';
    END IF;

    SELECT count(*) INTO v_missing_access_cols
    FROM unnest(ARRAY['subject_id','uhid','opnumber','opnote_id','visit_date']) req(col)
    WHERE NOT EXISTS (
        SELECT 1
        FROM information_schema.columns c
        WHERE c.table_schema = 'ehis'
          AND c.table_name = 'apollo_clinical_access'
          AND c.column_name = req.col
    );
    IF v_missing_access_cols > 0 THEN
        RAISE EXCEPTION 'ehis.apollo_clinical_access is missing % required column(s): expected (subject_id, uhid, opnumber, opnote_id, visit_date).', v_missing_access_cols;
    END IF;
END
$preflight$;

-- ============================================================================
-- SECTION A.2: READ-ONLY INCOMING QUEUE PROCEDURE
-- ============================================================================
CREATE OR REPLACE PROCEDURE ehis.sp_list_opemrnotes_nlp(
    IN    p_subject uuid,
    IN    p_from    timestamptz,
    IN    p_to      timestamptz,
    IN    p_search  varchar(128) DEFAULT NULL,
    IN    p_limit   integer      DEFAULT 25,
    IN    p_offset  integer      DEFAULT 0,
    INOUT p_cursor  refcursor    DEFAULT 'opemrnotes_nlp_list_cursor'
)
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = pg_catalog
AS $body$
-- ============================================================================
-- ROUTINE NAME:   ehis.sp_list_opemrnotes_nlp()
-- DESCRIPTION:    Read-only paginated listing of incoming clinical notes in
--                 ehis.opemrnotes_nlp received in half-open [p_from, p_to)
--                 (using createddate, max 31-day span), restricted to
--                 deduplicated encounters authorized for p_subject in
--                 ehis.apollo_clinical_access. Ordered newest-first by
--                 (createddate DESC, id DESC). Returns a 320-character preview.
-- SECURITY NOTES:
--   - SECURITY INVOKER: executes with caller's privileges and respects any
--     table-level RLS / FORCE ROW LEVEL SECURITY policies on ehis tables.
--     This procedure does NOT enable or configure RLS itself.
--   - p_subject is derived strictly by the authenticated Apollo backend;
--     never accepted as an untrusted client value.
--   - Deduplicated entitled CTE prevents duplicate notes and inflated totals.
-- Version 1.2 :   07-Dec-2026 --- Stage 21.2 UAT DBA deployment script
-- ============================================================================
DECLARE
    v_limit       integer;
    v_offset      integer;
    v_search      text;
    v_search_like text;
BEGIN
    IF p_subject IS NULL
        OR p_from IS NULL
        OR p_to IS NULL
        OR p_from > p_to
        OR (p_to - p_from) > interval '31 days' THEN
        OPEN p_cursor FOR
            SELECT
                NULL::text        AS id,
                NULL::text        AS opnumber,
                NULL::text        AS uhid,
                NULL::text        AS message_preview,
                NULL::timestamptz AS createddate,
                0::bigint         AS total_count
            WHERE FALSE;
        RETURN;
    END IF;

    v_limit  := GREATEST(1, LEAST(COALESCE(p_limit, 25), 100));
    v_offset := GREATEST(0, LEAST(COALESCE(p_offset, 0), 100000));
    v_search := nullif(btrim(COALESCE(p_search, '')), '');

    IF v_search IS NOT NULL THEN
        v_search_like := '%' || replace(replace(replace(v_search, '\', '\\'), '%', '\%'), '_', '\_') || '%';
    END IF;

    OPEN p_cursor FOR
        WITH entitled AS (
            SELECT
                a.opnumber::text  AS opnumber,
                a.opnote_id::text AS opnote_id,
                min(a.uhid::text) AS uhid
            FROM ehis.apollo_clinical_access a
            WHERE a.subject_id = p_subject
              AND a.opnumber IS NOT NULL
              AND a.opnote_id IS NOT NULL
            GROUP BY a.opnumber::text, a.opnote_id::text
        )
        SELECT
            n.id::text                               AS id,
            n.opnumber::text                         AS opnumber,
            e.uhid                                   AS uhid,
            left(COALESCE(n.message::text, ''), 320) AS message_preview,
            n.createddate::timestamptz               AS createddate,
            count(*) OVER ()::bigint                 AS total_count
        FROM ehis.opemrnotes_nlp n
        INNER JOIN entitled e
            ON e.opnote_id = n.id::text
           AND e.opnumber  = n.opnumber::text
        WHERE n.createddate >= p_from
          AND n.createddate <  p_to
          AND (
              v_search_like IS NULL
              OR e.uhid                       ILIKE v_search_like ESCAPE '\'
              OR n.opnumber::text             ILIKE v_search_like ESCAPE '\'
              OR n.id::text                   ILIKE v_search_like ESCAPE '\'
              OR COALESCE(n.message::text,'') ILIKE v_search_like ESCAPE '\'
          )
        ORDER BY n.createddate DESC, n.id DESC
        LIMIT v_limit
        OFFSET v_offset;
END;
$body$;

-- ============================================================================
-- SECTION A.3: OWNERSHIP & RESTRICTED GRANTS (REPLACE PLACEHOLDERS BEFORE RUN)
-- ============================================================================
-- Do NOT grant EXECUTE to PUBLIC. Grant solely to the approved read-only role.
ALTER PROCEDURE ehis.sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor)
    OWNER TO "<APPROVED_SCHEMA_OWNER>";

REVOKE ALL ON PROCEDURE ehis.sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor)
    FROM PUBLIC;

GRANT EXECUTE ON PROCEDURE ehis.sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor)
    TO "<APPROVED_READ_ONLY_ROLE>";

-- Confirm least-privilege invoker prerequisites (DBA to verify rather than broaden grants):
--   GRANT USAGE  ON SCHEMA ehis TO "<APPROVED_READ_ONLY_ROLE>";
--   GRANT SELECT ON ehis.opemrnotes_nlp, ehis.apollo_clinical_access TO "<APPROVED_READ_ONLY_ROLE>";
--   GRANT EXECUTE ON PROCEDURE ehis.sp_get_opemrnotes_nlp(varchar, refcursor) TO "<APPROVED_READ_ONLY_ROLE>";
--   (NEVER grant INSERT, DELETE, TRUNCATE, or UPDATE on source columns to the read-only role.)

COMMIT;

-- ============================================================================
-- SECTION B: RECOMMENDED INDEXES (EXECUTE OUTSIDE ANY TRANSACTION BLOCK)
-- ============================================================================
-- PostgreSQL forbids CREATE INDEX CONCURRENTLY inside BEGIN ... COMMIT.
-- DBA must inspect existing indexes via EHIS_UAT_VERIFICATION.sql and evaluate
-- EXPLAIN (ANALYZE, BUFFERS) before creating:
--
-- CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_opemrnotes_nlp_createddate_id
--     ON ehis.opemrnotes_nlp (createddate DESC, id DESC);
--
-- If ehis.apollo_clinical_access is backed by a base assignment table, ensure
-- a supporting composite index exists on:
--   (subject_id, opnumber, opnote_id)

-- ============================================================================
-- SECTION C: ROLLBACK GUIDANCE (IF REQUIRED)
-- ============================================================================
-- BEGIN;
-- DROP PROCEDURE IF EXISTS ehis.sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor);
-- COMMIT;
-- -- Optional (outside transaction block, only if created by Section B):
-- -- DROP INDEX CONCURRENTLY IF EXISTS ehis.idx_opemrnotes_nlp_createddate_id;
