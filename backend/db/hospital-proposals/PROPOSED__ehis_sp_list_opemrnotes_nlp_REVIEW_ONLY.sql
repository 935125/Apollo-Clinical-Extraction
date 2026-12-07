-- ============================================================================
-- DBA REVIEW PROPOSAL ONLY — DO NOT AUTO-RUN ON HOSPITAL DATABASES
-- ============================================================================
-- ROUTINE NAME:   ehis.sp_list_opemrnotes_nlp
-- PURPOSE:        Read-only incoming clinical recommendations queue procedure
--                 for Apollo Clinical Extraction (Multiple Notes mode).
--
-- WHY REQUIRED:
--   1. Existing ehis.sp_get_opemrnotes_nlp(p_opnumber, p_cursor) retrieves
--      rows for ONE OP number only and cannot list incoming recommendations
--      across all OP numbers within a time window.
--   2. Existing ehis.sp_update_opemrnotes_nlp_ai_extraction updates ALL rows
--      matching an OP number and MUST NOT be invoked by queue retrieval or
--      single-note open flows.
--   3. Queue filtering MUST use createddate (arrival/creation timestamp),
--      NEVER updateddate (which extraction write-back mutates).
--
-- SECURITY & DATA INTEGRITY CONTRACT:
--   - SECURITY INVOKER + SET search_path = pg_catalog (executes strictly under
--     the caller's constrained read-only role and any table-level RLS policies;
--     note: this procedure does NOT enable or configure RLS itself — DBA must
--     separately verify table RLS/FORCE ROW LEVEL SECURITY policies).
--   - Mandatory deduplicated entitlement join against ehis.apollo_clinical_access
--     scoped to p_subject (GROUP BY opnumber, opnote_id) so duplicate access
--     mappings cannot duplicate clinical notes or inflate total_count.
--   - Parameterized inputs only; LIKE wildcards (\, %, _) are escaped.
--   - Half-open time window: createddate >= p_from AND createddate < p_to
--     (max 31-day span), bounded limit (1..100), bounded offset (0..100000).
--   - Returns a truncated 320-character message_preview so full clinical text
--     is loaded only on explicit Open via ehis.sp_get_opemrnotes_nlp.
--   - REVOKE ALL FROM PUBLIC; GRANT EXECUTE ONLY to the approved read role.
--
-- PREREQUISITES FOR DBA REVIEW BEFORE DEPLOYMENT:
--   1. Confirm ehis.opemrnotes_nlp.createddate data type and timezone convention:
--      - If createddate is timestamptz, comparisons against p_from/p_to are
--        unambiguously UTC-safe regardless of session timezone.
--      - If createddate is timestamp without time zone stored in UTC, the
--        caller sets SET LOCAL TIME ZONE 'UTC' before CALL so cross-type
--        timestamp <-> timestamptz comparisons stay UTC-consistent and
--        index-eligible. If hospital storage uses Asia/Kolkata wall-clock
--        time, DBA must explicitly adjust the boundary conversion before
--        approving deployment (e.g., p_from AT TIME ZONE 'Asia/Kolkata').
--   2. Confirm ehis.apollo_clinical_access columns and uniqueness:
--      (subject_id uuid, uhid text, opnumber text, opnote_id text, visit_date timestamptz).
--   3. Confirm index support on (createddate DESC, id DESC) and inspect
--      EXPLAIN (ANALYZE, BUFFERS) on representative hospital volumes.
-- ============================================================================

-- Recommended composite index (review with DBA before creating on production):
-- CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_opemrnotes_nlp_createddate_id
--     ON ehis.opemrnotes_nlp (createddate DESC, id DESC);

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
-- Version 1.2 :   07-Dec-2026 --- Half-open [p_from, p_to) interval, explicit
--                                 RLS note, deduplicated join, 320-char preview.
-- ============================================================================
DECLARE
    v_limit        integer;
    v_offset       integer;
    v_search       text;
    v_search_like  text;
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
                a.opnumber::text AS opnumber,
                a.opnote_id::text AS opnote_id,
                min(a.uhid::text) AS uhid
            FROM ehis.apollo_clinical_access a
            WHERE a.subject_id = p_subject
              AND a.opnumber IS NOT NULL
              AND a.opnote_id IS NOT NULL
            GROUP BY a.opnumber::text, a.opnote_id::text
        )
        SELECT
            n.id::text                                      AS id,
            n.opnumber::text                                AS opnumber,
            e.uhid                                          AS uhid,
            left(COALESCE(n.message::text, ''), 320)        AS message_preview,
            n.createddate::timestamptz                      AS createddate,
            count(*) OVER ()::bigint                        AS total_count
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
-- DBA PRIVILEGE HARDENING (EXECUTE ONLY AFTER APPROVAL; REPLACE ROLE NAME)
-- ============================================================================
-- REVOKE ALL ON PROCEDURE ehis.sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor) FROM PUBLIC;
-- GRANT EXECUTE ON PROCEDURE ehis.sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor) TO <approved_read_only_role>;

-- ============================================================================
-- POST-DEPLOYMENT READ-ONLY CATALOG FINGERPRINT QUERY (FOR CONFIG PINNING)
-- ============================================================================
-- SELECT p.oid::regprocedure,
--        p.prokind,
--        p.prosecdef,
--        p.proconfig,
--        encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex') AS approved_list_procedure_sha256
-- FROM pg_proc p
-- JOIN pg_namespace n ON n.oid = p.pronamespace
-- WHERE n.nspname = 'ehis' AND p.proname = 'sp_list_opemrnotes_nlp';
