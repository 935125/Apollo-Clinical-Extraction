--
-- PostgreSQL database dump
--

\restrict 0F8r5r5hHDOvotjACb8E4zLA16pIzN2a9UgIod3t1JRWrHkPv1AqDpCAfYPaa90

-- Dumped from database version 18.7
-- Dumped by pg_dump version 18.7

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: audit; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA audit;


ALTER SCHEMA audit OWNER TO postgres;

--
-- Name: cx; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA cx;


ALTER SCHEMA cx OWNER TO postgres;

--
-- Name: terminology; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA terminology;


ALTER SCHEMA terminology OWNER TO postgres;

--
-- Name: pg_trgm; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;


--
-- Name: EXTENSION pg_trgm; Type: COMMENT; Schema: -; Owner: 
--

COMMENT ON EXTENSION pg_trgm IS 'text similarity measurement and index searching based on trigrams';


--
-- Name: vector; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS vector WITH SCHEMA public;


--
-- Name: EXTENSION vector; Type: COMMENT; Schema: -; Owner: 
--

COMMENT ON EXTENSION vector IS 'vector data type and ivfflat and hnsw access methods';


--
-- Name: ensure_partitions(integer); Type: FUNCTION; Schema: audit; Owner: postgres
--

CREATE FUNCTION audit.ensure_partitions(months_ahead integer DEFAULT 3) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE
  m date;
  part_name text;
BEGIN
  FOR i IN 0..months_ahead LOOP
    m := (date_trunc('month', now() AT TIME ZONE 'UTC') + make_interval(months => i))::date;
    part_name := format('audit_event_%s', to_char(m, 'YYYYMM'));
    IF to_regclass(format('audit.%I', part_name)) IS NULL THEN
      EXECUTE format(
        'CREATE TABLE audit.%I PARTITION OF audit.audit_event FOR VALUES FROM (%L) TO (%L)',
        part_name, m::timestamptz, (m + interval '1 month')::timestamptz);
    END IF;
  END LOOP;
END $$;


ALTER FUNCTION audit.ensure_partitions(months_ahead integer) OWNER TO postgres;

--
-- Name: emr_reject_immutable_change(); Type: FUNCTION; Schema: public; Owner: cx_admin
--

CREATE FUNCTION public.emr_reject_immutable_change() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN RAISE EXCEPTION 'EMR audit snapshots are immutable' USING ERRCODE='23514'; END $$;


ALTER FUNCTION public.emr_reject_immutable_change() OWNER TO cx_admin;

SET default_tablespace = '';

--
-- Name: audit_event; Type: TABLE; Schema: audit; Owner: postgres
--

CREATE TABLE audit.audit_event (
    audit_event_id uuid DEFAULT uuidv7() NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() NOT NULL,
    actor_type text NOT NULL,
    actor_id text NOT NULL,
    actor_roles text[] DEFAULT '{}'::text[] NOT NULL,
    action text NOT NULL,
    outcome text NOT NULL,
    resource_type text NOT NULL,
    resource_id text NOT NULL,
    source_system text,
    patient_id text,
    encounter_id text,
    correlation_id text NOT NULL,
    client_address inet,
    details jsonb DEFAULT '{}'::jsonb NOT NULL,
    CONSTRAINT audit_event_actor_type_check CHECK ((actor_type = ANY (ARRAY['user'::text, 'service'::text, 'system'::text]))),
    CONSTRAINT audit_event_outcome_check CHECK ((outcome = ANY (ARRAY['success'::text, 'denied'::text, 'failure'::text])))
)
PARTITION BY RANGE (occurred_at);


ALTER TABLE audit.audit_event OWNER TO postgres;

SET default_table_access_method = heap;

--
-- Name: audit_event_202611; Type: TABLE; Schema: audit; Owner: postgres
--

CREATE TABLE audit.audit_event_202611 (
    audit_event_id uuid DEFAULT uuidv7() CONSTRAINT audit_event_audit_event_id_not_null NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() CONSTRAINT audit_event_occurred_at_not_null NOT NULL,
    actor_type text CONSTRAINT audit_event_actor_type_not_null NOT NULL,
    actor_id text CONSTRAINT audit_event_actor_id_not_null NOT NULL,
    actor_roles text[] DEFAULT '{}'::text[] CONSTRAINT audit_event_actor_roles_not_null NOT NULL,
    action text CONSTRAINT audit_event_action_not_null NOT NULL,
    outcome text CONSTRAINT audit_event_outcome_not_null NOT NULL,
    resource_type text CONSTRAINT audit_event_resource_type_not_null NOT NULL,
    resource_id text CONSTRAINT audit_event_resource_id_not_null NOT NULL,
    source_system text,
    patient_id text,
    encounter_id text,
    correlation_id text CONSTRAINT audit_event_correlation_id_not_null NOT NULL,
    client_address inet,
    details jsonb DEFAULT '{}'::jsonb CONSTRAINT audit_event_details_not_null NOT NULL,
    CONSTRAINT audit_event_actor_type_check CHECK ((actor_type = ANY (ARRAY['user'::text, 'service'::text, 'system'::text]))),
    CONSTRAINT audit_event_outcome_check CHECK ((outcome = ANY (ARRAY['success'::text, 'denied'::text, 'failure'::text])))
);


ALTER TABLE audit.audit_event_202611 OWNER TO postgres;

--
-- Name: audit_event_202612; Type: TABLE; Schema: audit; Owner: postgres
--

CREATE TABLE audit.audit_event_202612 (
    audit_event_id uuid DEFAULT uuidv7() CONSTRAINT audit_event_audit_event_id_not_null NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() CONSTRAINT audit_event_occurred_at_not_null NOT NULL,
    actor_type text CONSTRAINT audit_event_actor_type_not_null NOT NULL,
    actor_id text CONSTRAINT audit_event_actor_id_not_null NOT NULL,
    actor_roles text[] DEFAULT '{}'::text[] CONSTRAINT audit_event_actor_roles_not_null NOT NULL,
    action text CONSTRAINT audit_event_action_not_null NOT NULL,
    outcome text CONSTRAINT audit_event_outcome_not_null NOT NULL,
    resource_type text CONSTRAINT audit_event_resource_type_not_null NOT NULL,
    resource_id text CONSTRAINT audit_event_resource_id_not_null NOT NULL,
    source_system text,
    patient_id text,
    encounter_id text,
    correlation_id text CONSTRAINT audit_event_correlation_id_not_null NOT NULL,
    client_address inet,
    details jsonb DEFAULT '{}'::jsonb CONSTRAINT audit_event_details_not_null NOT NULL,
    CONSTRAINT audit_event_actor_type_check CHECK ((actor_type = ANY (ARRAY['user'::text, 'service'::text, 'system'::text]))),
    CONSTRAINT audit_event_outcome_check CHECK ((outcome = ANY (ARRAY['success'::text, 'denied'::text, 'failure'::text])))
);


ALTER TABLE audit.audit_event_202612 OWNER TO postgres;

--
-- Name: audit_event_202701; Type: TABLE; Schema: audit; Owner: postgres
--

CREATE TABLE audit.audit_event_202701 (
    audit_event_id uuid DEFAULT uuidv7() CONSTRAINT audit_event_audit_event_id_not_null NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() CONSTRAINT audit_event_occurred_at_not_null NOT NULL,
    actor_type text CONSTRAINT audit_event_actor_type_not_null NOT NULL,
    actor_id text CONSTRAINT audit_event_actor_id_not_null NOT NULL,
    actor_roles text[] DEFAULT '{}'::text[] CONSTRAINT audit_event_actor_roles_not_null NOT NULL,
    action text CONSTRAINT audit_event_action_not_null NOT NULL,
    outcome text CONSTRAINT audit_event_outcome_not_null NOT NULL,
    resource_type text CONSTRAINT audit_event_resource_type_not_null NOT NULL,
    resource_id text CONSTRAINT audit_event_resource_id_not_null NOT NULL,
    source_system text,
    patient_id text,
    encounter_id text,
    correlation_id text CONSTRAINT audit_event_correlation_id_not_null NOT NULL,
    client_address inet,
    details jsonb DEFAULT '{}'::jsonb CONSTRAINT audit_event_details_not_null NOT NULL,
    CONSTRAINT audit_event_actor_type_check CHECK ((actor_type = ANY (ARRAY['user'::text, 'service'::text, 'system'::text]))),
    CONSTRAINT audit_event_outcome_check CHECK ((outcome = ANY (ARRAY['success'::text, 'denied'::text, 'failure'::text])))
);


ALTER TABLE audit.audit_event_202701 OWNER TO postgres;

--
-- Name: audit_event_202702; Type: TABLE; Schema: audit; Owner: postgres
--

CREATE TABLE audit.audit_event_202702 (
    audit_event_id uuid DEFAULT uuidv7() CONSTRAINT audit_event_audit_event_id_not_null NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() CONSTRAINT audit_event_occurred_at_not_null NOT NULL,
    actor_type text CONSTRAINT audit_event_actor_type_not_null NOT NULL,
    actor_id text CONSTRAINT audit_event_actor_id_not_null NOT NULL,
    actor_roles text[] DEFAULT '{}'::text[] CONSTRAINT audit_event_actor_roles_not_null NOT NULL,
    action text CONSTRAINT audit_event_action_not_null NOT NULL,
    outcome text CONSTRAINT audit_event_outcome_not_null NOT NULL,
    resource_type text CONSTRAINT audit_event_resource_type_not_null NOT NULL,
    resource_id text CONSTRAINT audit_event_resource_id_not_null NOT NULL,
    source_system text,
    patient_id text,
    encounter_id text,
    correlation_id text CONSTRAINT audit_event_correlation_id_not_null NOT NULL,
    client_address inet,
    details jsonb DEFAULT '{}'::jsonb CONSTRAINT audit_event_details_not_null NOT NULL,
    CONSTRAINT audit_event_actor_type_check CHECK ((actor_type = ANY (ARRAY['user'::text, 'service'::text, 'system'::text]))),
    CONSTRAINT audit_event_outcome_check CHECK ((outcome = ANY (ARRAY['success'::text, 'denied'::text, 'failure'::text])))
);


ALTER TABLE audit.audit_event_202702 OWNER TO postgres;

--
-- Name: backfill_batch; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.backfill_batch (
    backfill_job_id uuid NOT NULL,
    batch_number integer NOT NULL,
    cursor_from jsonb,
    cursor_to jsonb NOT NULL,
    enqueued_count integer NOT NULL,
    skipped_count integer NOT NULL,
    committed_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT backfill_batch_batch_number_check CHECK ((batch_number >= 1))
);


ALTER TABLE cx.backfill_batch OWNER TO postgres;

--
-- Name: backfill_job; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.backfill_job (
    backfill_job_id uuid DEFAULT uuidv7() NOT NULL,
    job_name text NOT NULL,
    source_description text NOT NULL,
    filter_criteria jsonb NOT NULL,
    pipeline_profile text NOT NULL,
    status text NOT NULL,
    batch_size integer NOT NULL,
    max_notes_per_minute integer NOT NULL,
    cursor_position jsonb,
    notes_enqueued bigint DEFAULT 0 NOT NULL,
    notes_skipped bigint DEFAULT 0 NOT NULL,
    created_by text NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    started_at timestamp with time zone,
    completed_at timestamp with time zone,
    last_heartbeat_at timestamp with time zone,
    row_version bigint DEFAULT 1 NOT NULL,
    CONSTRAINT backfill_job_batch_size_check CHECK (((batch_size >= 1) AND (batch_size <= 10000))),
    CONSTRAINT backfill_job_max_notes_per_minute_check CHECK ((max_notes_per_minute > 0)),
    CONSTRAINT backfill_job_status_check CHECK ((status = ANY (ARRAY['created'::text, 'running'::text, 'paused'::text, 'completed'::text, 'failed'::text, 'cancelled'::text])))
);


ALTER TABLE cx.backfill_job OWNER TO postgres;

--
-- Name: clinical_note_content; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.clinical_note_content (
    note_reference_id uuid NOT NULL,
    note_text text NOT NULL,
    char_length integer NOT NULL,
    content_sha256 bytea NOT NULL,
    stored_at timestamp with time zone DEFAULT now() NOT NULL,
    purge_after timestamp with time zone NOT NULL,
    CONSTRAINT clinical_note_content_char_length_check CHECK ((char_length >= 0)),
    CONSTRAINT clinical_note_content_content_sha256_check CHECK ((octet_length(content_sha256) = 32))
);


ALTER TABLE cx.clinical_note_content OWNER TO postgres;

--
-- Name: clinical_note_head; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.clinical_note_head (
    source_system text NOT NULL,
    note_id text NOT NULL,
    latest_version integer NOT NULL,
    latest_note_reference_id uuid NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


ALTER TABLE cx.clinical_note_head OWNER TO postgres;

--
-- Name: clinical_note_reference; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.clinical_note_reference (
    note_reference_id uuid DEFAULT uuidv7() NOT NULL,
    source_system text NOT NULL,
    patient_id text NOT NULL,
    encounter_id text NOT NULL,
    note_id text NOT NULL,
    note_version integer NOT NULL,
    content_sha256 bytea NOT NULL,
    note_type text NOT NULL,
    specialty_code text,
    facility_id text NOT NULL,
    authored_by text,
    note_committed_at timestamp with time zone NOT NULL,
    first_event_id uuid NOT NULL,
    received_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT clinical_note_reference_content_sha256_check CHECK ((octet_length(content_sha256) = 32)),
    CONSTRAINT clinical_note_reference_note_version_check CHECK ((note_version >= 1))
);


ALTER TABLE cx.clinical_note_reference OWNER TO postgres;

--
-- Name: extraction_run; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.extraction_run (
    extraction_run_id uuid DEFAULT uuidv7() NOT NULL,
    note_reference_id uuid NOT NULL,
    pipeline_profile text NOT NULL,
    trigger text NOT NULL,
    dedup_key bytea NOT NULL,
    status text NOT NULL,
    attempt_count integer DEFAULT 0 NOT NULL,
    lease_token bigint DEFAULT 0 NOT NULL,
    lease_owner text,
    lease_expires_at timestamp with time zone,
    next_attempt_at timestamp with time zone,
    source_event_id uuid NOT NULL,
    correlation_id text NOT NULL,
    backfill_job_id uuid,
    preprocessor_version text,
    prompt_version text,
    prompt_sha256 bytea,
    output_schema_version text,
    model_deployment text,
    model_version text,
    terminology_release_id uuid,
    error_code text,
    error_detail text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    started_at timestamp with time zone,
    completed_at timestamp with time zone,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_extraction_run_lease CHECK (((lease_owner IS NULL) = (lease_expires_at IS NULL))),
    CONSTRAINT extraction_run_attempt_count_check CHECK ((attempt_count >= 0)),
    CONSTRAINT extraction_run_dedup_key_check CHECK ((octet_length(dedup_key) = 32)),
    CONSTRAINT extraction_run_status_check CHECK ((status = ANY (ARRAY['received'::text, 'processing'::text, 'succeeded'::text, 'failed_retryable'::text, 'failed_terminal'::text, 'superseded'::text]))),
    CONSTRAINT extraction_run_trigger_check CHECK ((trigger = ANY (ARRAY['realtime'::text, 'backfill'::text, 'reprocess'::text])))
);


ALTER TABLE cx.extraction_run OWNER TO postgres;

--
-- Name: note_extraction; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.note_extraction (
    note_extraction_id uuid DEFAULT uuidv7() NOT NULL,
    extraction_run_id uuid NOT NULL,
    note_reference_id uuid NOT NULL,
    source_system text NOT NULL,
    patient_id text NOT NULL,
    encounter_id text NOT NULL,
    facility_id text NOT NULL,
    specialty_code text,
    is_active boolean DEFAULT true NOT NULL,
    review_state text NOT NULL,
    medication_count integer NOT NULL,
    investigation_count integer NOT NULL,
    pending_item_count integer NOT NULL,
    structured_output jsonb NOT NULL,
    raw_model_output jsonb,
    validation_summary jsonb NOT NULL,
    input_tokens integer,
    output_tokens integer,
    llm_latency_ms integer,
    model_response_id text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    row_version bigint DEFAULT 1 NOT NULL,
    CONSTRAINT note_extraction_investigation_count_check CHECK ((investigation_count >= 0)),
    CONSTRAINT note_extraction_medication_count_check CHECK ((medication_count >= 0)),
    CONSTRAINT note_extraction_pending_item_count_check CHECK ((pending_item_count >= 0)),
    CONSTRAINT note_extraction_review_state_check CHECK ((review_state = ANY (ARRAY['pending'::text, 'in_review'::text, 'completed'::text, 'superseded'::text, 'no_items'::text])))
);


ALTER TABLE cx.note_extraction OWNER TO postgres;

--
-- Name: note_investigation; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.note_investigation (
    note_investigation_id uuid DEFAULT uuidv7() NOT NULL,
    note_extraction_id uuid NOT NULL,
    item_index smallint NOT NULL,
    name_text text NOT NULL,
    specimen_text text,
    specimen_code text,
    timing_text text,
    assertion_status text NOT NULL,
    evidence_text text NOT NULL,
    evidence_start integer,
    evidence_end integer,
    evidence_verified boolean NOT NULL,
    section_code text,
    normalization_status text NOT NULL,
    matched_investigation_master_id uuid,
    quality_score numeric(5,4),
    quality_flags text[] DEFAULT '{}'::text[] NOT NULL,
    validation_findings jsonb DEFAULT '[]'::jsonb NOT NULL,
    review_status text DEFAULT 'pending'::text NOT NULL,
    latest_review_decision_id uuid,
    row_version bigint DEFAULT 1 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_note_investigation_match CHECK (((normalization_status = 'matched'::text) = (matched_investigation_master_id IS NOT NULL))),
    CONSTRAINT ck_note_investigation_span CHECK ((((evidence_start IS NULL) AND (evidence_end IS NULL)) OR ((evidence_start >= 0) AND (evidence_end > evidence_start)))),
    CONSTRAINT ck_note_investigation_verified CHECK (((NOT evidence_verified) OR (evidence_start IS NOT NULL))),
    CONSTRAINT note_investigation_assertion_status_check CHECK ((assertion_status = ANY (ARRAY['new_order'::text, 'historical'::text, 'negated'::text, 'suggested'::text, 'conditional'::text, 'uncertain'::text]))),
    CONSTRAINT note_investigation_item_index_check CHECK ((item_index >= 0)),
    CONSTRAINT note_investigation_normalization_status_check CHECK ((normalization_status = ANY (ARRAY['matched'::text, 'ambiguous'::text, 'unmatched'::text, 'not_attempted'::text]))),
    CONSTRAINT note_investigation_quality_score_check CHECK (((quality_score >= (0)::numeric) AND (quality_score <= (1)::numeric))),
    CONSTRAINT note_investigation_review_status_check CHECK ((review_status = ANY (ARRAY['pending'::text, 'confirmed'::text, 'corrected'::text, 'rejected'::text, 'superseded'::text])))
);


ALTER TABLE cx.note_investigation OWNER TO postgres;

--
-- Name: note_medication; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.note_medication (
    note_medication_id uuid DEFAULT uuidv7() NOT NULL,
    note_extraction_id uuid NOT NULL,
    item_index smallint NOT NULL,
    name_text text NOT NULL,
    strength_text text,
    strength_value numeric(14,4),
    strength_unit text,
    dose_text text,
    dose_value numeric(14,4),
    dose_unit text,
    route_text text,
    route_code text,
    frequency_text text,
    frequency_code text,
    duration_text text,
    duration_value numeric(10,2),
    duration_unit text,
    formulation_text text,
    formulation_code text,
    instructions_text text,
    assertion_status text NOT NULL,
    evidence_text text NOT NULL,
    evidence_start integer,
    evidence_end integer,
    evidence_verified boolean NOT NULL,
    section_code text,
    normalization_status text NOT NULL,
    matched_drug_master_id uuid,
    quality_score numeric(5,4),
    quality_flags text[] DEFAULT '{}'::text[] NOT NULL,
    validation_findings jsonb DEFAULT '[]'::jsonb NOT NULL,
    review_status text DEFAULT 'pending'::text NOT NULL,
    latest_review_decision_id uuid,
    row_version bigint DEFAULT 1 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_note_medication_match CHECK (((normalization_status = 'matched'::text) = (matched_drug_master_id IS NOT NULL))),
    CONSTRAINT ck_note_medication_span CHECK ((((evidence_start IS NULL) AND (evidence_end IS NULL)) OR ((evidence_start >= 0) AND (evidence_end > evidence_start)))),
    CONSTRAINT ck_note_medication_verified CHECK (((NOT evidence_verified) OR (evidence_start IS NOT NULL))),
    CONSTRAINT note_medication_assertion_status_check CHECK ((assertion_status = ANY (ARRAY['new_order'::text, 'current_medication'::text, 'historical'::text, 'discontinued'::text, 'negated'::text, 'suggested'::text, 'conditional'::text, 'uncertain'::text]))),
    CONSTRAINT note_medication_item_index_check CHECK ((item_index >= 0)),
    CONSTRAINT note_medication_normalization_status_check CHECK ((normalization_status = ANY (ARRAY['matched'::text, 'ambiguous'::text, 'unmatched'::text, 'not_attempted'::text]))),
    CONSTRAINT note_medication_quality_score_check CHECK (((quality_score >= (0)::numeric) AND (quality_score <= (1)::numeric))),
    CONSTRAINT note_medication_review_status_check CHECK ((review_status = ANY (ARRAY['pending'::text, 'confirmed'::text, 'corrected'::text, 'rejected'::text, 'superseded'::text])))
);


ALTER TABLE cx.note_medication OWNER TO postgres;

--
-- Name: review_decision; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.review_decision (
    review_decision_id uuid DEFAULT uuidv7() NOT NULL,
    note_extraction_id uuid NOT NULL,
    note_medication_id uuid,
    note_investigation_id uuid,
    decision text NOT NULL,
    corrected_values jsonb,
    selected_drug_master_id uuid,
    selected_investigation_master_id uuid,
    reason_code text,
    reason_text text,
    reviewer_user_id text NOT NULL,
    reviewer_role text NOT NULL,
    note_version_at_decision integer NOT NULL,
    item_row_version_at_decision bigint NOT NULL,
    supersedes_review_decision_id uuid,
    correlation_id text NOT NULL,
    decided_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_review_alternative CHECK (((decision <> 'select_alternative'::text) OR (num_nonnulls(selected_drug_master_id, selected_investigation_master_id) = 1))),
    CONSTRAINT ck_review_correct CHECK (((decision <> 'correct'::text) OR (corrected_values IS NOT NULL))),
    CONSTRAINT ck_review_master_type CHECK ((((selected_drug_master_id IS NULL) OR (note_medication_id IS NOT NULL)) AND ((selected_investigation_master_id IS NULL) OR (note_investigation_id IS NOT NULL)))),
    CONSTRAINT ck_review_one_entity CHECK ((num_nonnulls(note_medication_id, note_investigation_id) = 1)),
    CONSTRAINT ck_review_reject CHECK (((decision <> 'reject'::text) OR (reason_code IS NOT NULL))),
    CONSTRAINT review_decision_decision_check CHECK ((decision = ANY (ARRAY['confirm'::text, 'correct'::text, 'reject'::text, 'select_alternative'::text]))),
    CONSTRAINT review_decision_reason_code_check CHECK ((reason_code = ANY (ARRAY['not_in_note'::text, 'wrong_assertion'::text, 'wrong_attributes'::text, 'duplicate'::text, 'not_clinically_appropriate'::text, 'other'::text]))),
    CONSTRAINT review_decision_reason_text_check CHECK ((char_length(reason_text) <= 1000))
);


ALTER TABLE cx.review_decision OWNER TO postgres;

--
-- Name: terminology_candidate; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.terminology_candidate (
    terminology_candidate_id uuid DEFAULT uuidv7() NOT NULL,
    note_medication_id uuid,
    note_investigation_id uuid,
    drug_master_id uuid,
    investigation_master_id uuid,
    match_method text NOT NULL,
    retrieval_score numeric(8,4),
    candidate_rank smallint NOT NULL,
    attribute_check text NOT NULL,
    attribute_conflicts text[] DEFAULT '{}'::text[] NOT NULL,
    is_auto_selected boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_candidate_auto_compatible CHECK (((NOT is_auto_selected) OR (attribute_check = 'compatible'::text))),
    CONSTRAINT ck_candidate_one_entity CHECK ((num_nonnulls(note_medication_id, note_investigation_id) = 1)),
    CONSTRAINT ck_candidate_type_match CHECK ((((note_medication_id IS NOT NULL) AND (drug_master_id IS NOT NULL) AND (investigation_master_id IS NULL)) OR ((note_investigation_id IS NOT NULL) AND (investigation_master_id IS NOT NULL) AND (drug_master_id IS NULL)))),
    CONSTRAINT terminology_candidate_attribute_check_check CHECK ((attribute_check = ANY (ARRAY['compatible'::text, 'incompatible'::text, 'not_evaluable'::text]))),
    CONSTRAINT terminology_candidate_candidate_rank_check CHECK ((candidate_rank >= 1)),
    CONSTRAINT terminology_candidate_match_method_check CHECK ((match_method = ANY (ARRAY['exact_code'::text, 'alias'::text, 'keyword'::text, 'vector'::text])))
);


ALTER TABLE cx.terminology_candidate OWNER TO postgres;

--
-- Name: writeback_item; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.writeback_item (
    writeback_item_id uuid DEFAULT uuidv7() NOT NULL,
    writeback_operation_id uuid NOT NULL,
    review_decision_id uuid NOT NULL,
    note_medication_id uuid,
    note_investigation_id uuid,
    source_system text NOT NULL,
    encounter_id text NOT NULL,
    master_item_code text NOT NULL,
    emr_idempotency_key uuid NOT NULL,
    order_payload jsonb NOT NULL,
    status text NOT NULL,
    attempt_count integer DEFAULT 0 NOT NULL,
    lease_token bigint DEFAULT 0 NOT NULL,
    lease_owner text,
    lease_expires_at timestamp with time zone,
    next_attempt_at timestamp with time zone,
    emr_order_id text,
    emr_response_code text,
    last_error_code text,
    last_error_detail text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    completed_at timestamp with time zone,
    CONSTRAINT ck_writeback_item_one_entity CHECK ((num_nonnulls(note_medication_id, note_investigation_id) = 1)),
    CONSTRAINT ck_writeback_item_success CHECK (((status <> 'succeeded'::text) OR (emr_order_id IS NOT NULL))),
    CONSTRAINT writeback_item_status_check CHECK ((status = ANY (ARRAY['pending'::text, 'submitting'::text, 'succeeded'::text, 'unknown_outcome'::text, 'failed_retryable'::text, 'failed_terminal'::text, 'rejected_by_emr'::text])))
);


ALTER TABLE cx.writeback_item OWNER TO postgres;

--
-- Name: writeback_operation; Type: TABLE; Schema: cx; Owner: postgres
--

CREATE TABLE cx.writeback_operation (
    writeback_operation_id uuid DEFAULT uuidv7() NOT NULL,
    client_idempotency_key text NOT NULL,
    requested_by text NOT NULL,
    request_fingerprint bytea NOT NULL,
    note_extraction_id uuid NOT NULL,
    note_reference_id uuid NOT NULL,
    source_system text NOT NULL,
    encounter_id text NOT NULL,
    expected_note_version integer NOT NULL,
    status text NOT NULL,
    correlation_id text NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    completed_at timestamp with time zone,
    row_version bigint DEFAULT 1 NOT NULL,
    CONSTRAINT writeback_operation_client_idempotency_key_check CHECK (((char_length(client_idempotency_key) >= 16) AND (char_length(client_idempotency_key) <= 128))),
    CONSTRAINT writeback_operation_request_fingerprint_check CHECK ((octet_length(request_fingerprint) = 32)),
    CONSTRAINT writeback_operation_status_check CHECK ((status = ANY (ARRAY['pending'::text, 'in_progress'::text, 'completed'::text, 'partially_failed'::text, 'failed'::text])))
);


ALTER TABLE cx.writeback_operation OWNER TO postgres;

--
-- Name: emr_attachments; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_attachments (
    id uuid NOT NULL,
    note_id uuid NOT NULL,
    file_name text NOT NULL,
    content bytea NOT NULL,
    content_hash text NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT emr_attachments_content_check CHECK ((octet_length(content) <= 20971520))
);


ALTER TABLE public.emr_attachments OWNER TO cx_admin;

--
-- Name: emr_doctors; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_doctors (
    id uuid NOT NULL,
    login text NOT NULL,
    display_name text NOT NULL,
    role text NOT NULL,
    password_hash text NOT NULL,
    failed_attempts integer DEFAULT 0 NOT NULL,
    locked_until timestamp with time zone,
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT emr_doctors_role_check CHECK ((role = ANY (ARRAY['Doctor'::text, 'ClinicalReviewer'::text, 'Administrator'::text])))
);


ALTER TABLE public.emr_doctors OWNER TO cx_admin;

--
-- Name: emr_encounter_assignments; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_encounter_assignments (
    encounter_id uuid NOT NULL,
    doctor_id uuid NOT NULL
);


ALTER TABLE public.emr_encounter_assignments OWNER TO cx_admin;

--
-- Name: emr_encounters; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_encounters (
    id uuid NOT NULL,
    reference text NOT NULL,
    patient_id uuid NOT NULL,
    encounter_date timestamp with time zone NOT NULL,
    context text NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


ALTER TABLE public.emr_encounters OWNER TO cx_admin;

--
-- Name: emr_extraction_links; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_extraction_links (
    note_id uuid NOT NULL,
    note_version integer NOT NULL,
    event_id uuid NOT NULL,
    extraction_id uuid NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


ALTER TABLE public.emr_extraction_links OWNER TO cx_admin;

--
-- Name: emr_note_versions; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_note_versions (
    note_id uuid NOT NULL,
    version integer NOT NULL,
    author_id uuid NOT NULL,
    encounter_id uuid NOT NULL,
    source_text text NOT NULL,
    source_hash text NOT NULL,
    signed_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT emr_note_versions_source_hash_check CHECK ((length(source_hash) = 64)),
    CONSTRAINT emr_note_versions_source_text_check CHECK (((length(source_text) >= 1) AND (length(source_text) <= 65536))),
    CONSTRAINT emr_note_versions_version_check CHECK ((version > 0))
);


ALTER TABLE public.emr_note_versions OWNER TO cx_admin;

--
-- Name: emr_notes; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_notes (
    id uuid NOT NULL,
    encounter_id uuid NOT NULL,
    author_id uuid NOT NULL,
    current_version integer NOT NULL,
    status text NOT NULL,
    draft_text text NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT emr_notes_current_version_check CHECK ((current_version > 0)),
    CONSTRAINT emr_notes_draft_text_check CHECK (((length(draft_text) >= 1) AND (length(draft_text) <= 65536))),
    CONSTRAINT emr_notes_status_check CHECK ((status = ANY (ARRAY['Draft'::text, 'Signed'::text])))
);


ALTER TABLE public.emr_notes OWNER TO cx_admin;

--
-- Name: emr_outbox_events; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_outbox_events (
    event_id uuid NOT NULL,
    event_type text NOT NULL,
    schema_version integer NOT NULL,
    note_id uuid NOT NULL,
    note_version integer NOT NULL,
    correlation_id uuid NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() NOT NULL,
    publication_status text DEFAULT 'Pending Publication'::text NOT NULL,
    attempt_count integer DEFAULT 0 NOT NULL,
    next_retry_at timestamp with time zone DEFAULT now() NOT NULL,
    lease_id uuid,
    lease_until timestamp with time zone,
    last_error text,
    published_at timestamp with time zone,
    processing_status text DEFAULT 'Pending Publication'::text NOT NULL,
    processing_attempts integer DEFAULT 0 NOT NULL,
    processing_error text,
    CONSTRAINT emr_outbox_events_event_type_check CHECK ((event_type = 'ClinicalNoteSigned'::text)),
    CONSTRAINT emr_outbox_events_processing_status_check CHECK ((processing_status = ANY (ARRAY['Pending Publication'::text, 'Queued'::text, 'Processing'::text, 'Needs Review'::text, 'Completed'::text, 'Failed'::text]))),
    CONSTRAINT emr_outbox_events_publication_status_check CHECK ((publication_status = ANY (ARRAY['Pending Publication'::text, 'Publishing'::text, 'Published'::text, 'Failed'::text]))),
    CONSTRAINT emr_outbox_events_schema_version_check CHECK ((schema_version = 1))
);


ALTER TABLE public.emr_outbox_events OWNER TO cx_admin;

--
-- Name: emr_patients; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_patients (
    id uuid NOT NULL,
    reference text NOT NULL,
    synthetic boolean NOT NULL,
    CONSTRAINT emr_patients_synthetic_check CHECK ((synthetic = true))
);


ALTER TABLE public.emr_patients OWNER TO cx_admin;

--
-- Name: emr_processed_messages; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_processed_messages (
    event_id uuid NOT NULL,
    completed_at timestamp with time zone DEFAULT now() NOT NULL
);


ALTER TABLE public.emr_processed_messages OWNER TO cx_admin;

--
-- Name: emr_security_events; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_security_events (
    id uuid NOT NULL,
    doctor_id uuid,
    event_type text NOT NULL,
    occurred_at timestamp with time zone DEFAULT now() NOT NULL
);


ALTER TABLE public.emr_security_events OWNER TO cx_admin;

--
-- Name: emr_sessions; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_sessions (
    id uuid NOT NULL,
    doctor_id uuid NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    revoked_at timestamp with time zone
);


ALTER TABLE public.emr_sessions OWNER TO cx_admin;

--
-- Name: emr_version_attachments; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.emr_version_attachments (
    note_id uuid NOT NULL,
    version integer NOT NULL,
    attachment_id uuid NOT NULL
);


ALTER TABLE public.emr_version_attachments OWNER TO cx_admin;

--
-- Name: entity_review_audit; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.entity_review_audit (
    review_id uuid NOT NULL,
    extraction_id uuid NOT NULL,
    entity_type text NOT NULL,
    entity_index integer NOT NULL,
    review_status text NOT NULL,
    original_json jsonb NOT NULL,
    corrected_json jsonb,
    evidence_json jsonb NOT NULL,
    review_action text NOT NULL,
    reviewer_identity text NOT NULL,
    auth_mode text NOT NULL,
    review_comment text,
    reviewed_at timestamp with time zone DEFAULT now() NOT NULL,
    version_number integer DEFAULT 1 NOT NULL
);


ALTER TABLE public.entity_review_audit OWNER TO cx_admin;

--
-- Name: extracted_investigations; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.extracted_investigations (
    investigation_id uuid NOT NULL,
    extraction_id uuid NOT NULL,
    name text NOT NULL,
    timing text,
    specimen text,
    assertion_status text NOT NULL,
    status text DEFAULT 'preliminary'::text NOT NULL,
    evidence_quote text NOT NULL,
    evidence_verified boolean DEFAULT true NOT NULL,
    evidence_start integer,
    evidence_end integer,
    normalization_status text NOT NULL,
    matched_code text,
    display_name text,
    confidence double precision DEFAULT 0 NOT NULL,
    quality_flags_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    findings_json jsonb DEFAULT '[]'::jsonb NOT NULL
);


ALTER TABLE public.extracted_investigations OWNER TO cx_admin;

--
-- Name: extracted_medications; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.extracted_medications (
    medication_id uuid NOT NULL,
    extraction_id uuid NOT NULL,
    name text NOT NULL,
    strength text,
    dose text,
    route text,
    frequency text,
    duration text,
    formulation text,
    instructions text,
    assertion_status text NOT NULL,
    evidence_quote text NOT NULL,
    evidence_verified boolean DEFAULT true NOT NULL,
    evidence_start integer,
    evidence_end integer,
    normalization_status text NOT NULL,
    matched_code text,
    display_name text,
    confidence double precision DEFAULT 0 NOT NULL,
    quality_flags_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    findings_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    dose_unit text,
    action text
);


ALTER TABLE public.extracted_medications OWNER TO cx_admin;

--
-- Name: extraction_runs; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.extraction_runs (
    extraction_id uuid NOT NULL,
    correlation_id text NOT NULL,
    patient_id text,
    encounter_id text,
    note_text text,
    source_type text DEFAULT 'text'::text NOT NULL,
    source_file_name text,
    saved_at timestamp with time zone,
    char_length integer DEFAULT 0 NOT NULL,
    schema_version text DEFAULT '1.0.0'::text NOT NULL,
    extracted_at timestamp with time zone DEFAULT now() NOT NULL,
    execution_duration_ms double precision DEFAULT 0 NOT NULL,
    adapter_type text NOT NULL,
    model_deployment text NOT NULL,
    prompt_version text NOT NULL,
    prompt_tokens integer,
    completion_tokens integer,
    total_tokens integer,
    estimated_cost_usd double precision,
    has_errors boolean DEFAULT false NOT NULL,
    error_count integer DEFAULT 0 NOT NULL,
    warning_count integer DEFAULT 0 NOT NULL,
    sections_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    safety_alerts_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    note_embedding public.vector(64),
    provider_metadata jsonb
);


ALTER TABLE public.extraction_runs OWNER TO cx_admin;

--
-- Name: oov_quarantine_items; Type: TABLE; Schema: public; Owner: cx_admin
--

CREATE TABLE public.oov_quarantine_items (
    quarantine_id uuid NOT NULL,
    extraction_id uuid,
    category text NOT NULL,
    mention text NOT NULL,
    normalized_mention text NOT NULL,
    confidence double precision DEFAULT 0 NOT NULL,
    reason text DEFAULT 'fail_closed_oov'::text NOT NULL,
    start_char integer,
    end_char integer,
    scrubbed_context text NOT NULL,
    review_status text DEFAULT 'pending'::text NOT NULL,
    mapped_code text,
    mapped_display text,
    reviewer_notes text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    reviewed_at timestamp with time zone,
    CONSTRAINT oov_quarantine_items_review_status_check CHECK ((review_status = ANY (ARRAY['pending'::text, 'approved'::text, 'rejected'::text])))
);


ALTER TABLE public.oov_quarantine_items OWNER TO cx_admin;

--
-- Name: drug_alias; Type: TABLE; Schema: terminology; Owner: postgres
--

CREATE TABLE terminology.drug_alias (
    drug_alias_id uuid DEFAULT uuidv7() NOT NULL,
    drug_master_id uuid NOT NULL,
    alias_text text NOT NULL,
    alias_normalized text NOT NULL,
    alias_type text NOT NULL,
    CONSTRAINT drug_alias_alias_type_check CHECK ((alias_type = ANY (ARRAY['brand'::text, 'abbreviation'::text, 'synonym'::text, 'misspelling'::text, 'local'::text])))
);


ALTER TABLE terminology.drug_alias OWNER TO postgres;

--
-- Name: drug_master; Type: TABLE; Schema: terminology; Owner: postgres
--

CREATE TABLE terminology.drug_master (
    drug_master_id uuid DEFAULT uuidv7() NOT NULL,
    terminology_release_id uuid NOT NULL,
    hospital_drug_code text NOT NULL,
    display_name text NOT NULL,
    generic_name text NOT NULL,
    brand_name text,
    strength_text text,
    strength_value numeric(14,4),
    strength_unit text,
    formulation_code text NOT NULL,
    route_code text NOT NULL,
    is_orderable boolean NOT NULL,
    is_active boolean NOT NULL,
    rxnorm_rxcui text,
    snomed_ct_id text,
    search_document tsvector GENERATED ALWAYS AS (to_tsvector('simple'::regconfig, ((((COALESCE(display_name, ''::text) || ' '::text) || COALESCE(generic_name, ''::text)) || ' '::text) || COALESCE(brand_name, ''::text)))) STORED
);


ALTER TABLE terminology.drug_master OWNER TO postgres;

--
-- Name: investigation_alias; Type: TABLE; Schema: terminology; Owner: postgres
--

CREATE TABLE terminology.investigation_alias (
    investigation_alias_id uuid DEFAULT uuidv7() NOT NULL,
    investigation_master_id uuid NOT NULL,
    alias_text text NOT NULL,
    alias_normalized text NOT NULL,
    alias_type text NOT NULL,
    CONSTRAINT investigation_alias_alias_type_check CHECK ((alias_type = ANY (ARRAY['abbreviation'::text, 'synonym'::text, 'misspelling'::text, 'local'::text])))
);


ALTER TABLE terminology.investigation_alias OWNER TO postgres;

--
-- Name: investigation_master; Type: TABLE; Schema: terminology; Owner: postgres
--

CREATE TABLE terminology.investigation_master (
    investigation_master_id uuid DEFAULT uuidv7() NOT NULL,
    terminology_release_id uuid NOT NULL,
    hospital_test_code text NOT NULL,
    display_name text NOT NULL,
    specimen_code text,
    method_text text,
    department_code text NOT NULL,
    is_panel boolean DEFAULT false NOT NULL,
    is_orderable boolean NOT NULL,
    is_active boolean NOT NULL,
    loinc_code text,
    snomed_ct_id text,
    search_document tsvector GENERATED ALWAYS AS (to_tsvector('simple'::regconfig, COALESCE(display_name, ''::text))) STORED
);


ALTER TABLE terminology.investigation_master OWNER TO postgres;

--
-- Name: terminology_release; Type: TABLE; Schema: terminology; Owner: postgres
--

CREATE TABLE terminology.terminology_release (
    terminology_release_id uuid DEFAULT uuidv7() NOT NULL,
    release_label text NOT NULL,
    source_description text NOT NULL,
    content_sha256 bytea NOT NULL,
    status text NOT NULL,
    loaded_at timestamp with time zone DEFAULT now() NOT NULL,
    activated_at timestamp with time zone,
    retired_at timestamp with time zone,
    loaded_by text NOT NULL,
    CONSTRAINT terminology_release_content_sha256_check CHECK ((octet_length(content_sha256) = 32)),
    CONSTRAINT terminology_release_status_check CHECK ((status = ANY (ARRAY['staged'::text, 'active'::text, 'retired'::text])))
);


ALTER TABLE terminology.terminology_release OWNER TO postgres;

--
-- Name: audit_event_202611; Type: TABLE ATTACH; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event ATTACH PARTITION audit.audit_event_202611 FOR VALUES FROM ('2026-11-01 00:00:00+05:30') TO ('2026-12-01 00:00:00+05:30');


--
-- Name: audit_event_202612; Type: TABLE ATTACH; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event ATTACH PARTITION audit.audit_event_202612 FOR VALUES FROM ('2026-12-01 00:00:00+05:30') TO ('2027-01-01 00:00:00+05:30');


--
-- Name: audit_event_202701; Type: TABLE ATTACH; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event ATTACH PARTITION audit.audit_event_202701 FOR VALUES FROM ('2027-01-01 00:00:00+05:30') TO ('2027-02-01 00:00:00+05:30');


--
-- Name: audit_event_202702; Type: TABLE ATTACH; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event ATTACH PARTITION audit.audit_event_202702 FOR VALUES FROM ('2027-02-01 00:00:00+05:30') TO ('2027-03-01 00:00:00+05:30');


--
-- Name: audit_event audit_event_pkey; Type: CONSTRAINT; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event
    ADD CONSTRAINT audit_event_pkey PRIMARY KEY (audit_event_id, occurred_at);


--
-- Name: audit_event_202611 audit_event_202611_pkey; Type: CONSTRAINT; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event_202611
    ADD CONSTRAINT audit_event_202611_pkey PRIMARY KEY (audit_event_id, occurred_at);


--
-- Name: audit_event_202612 audit_event_202612_pkey; Type: CONSTRAINT; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event_202612
    ADD CONSTRAINT audit_event_202612_pkey PRIMARY KEY (audit_event_id, occurred_at);


--
-- Name: audit_event_202701 audit_event_202701_pkey; Type: CONSTRAINT; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event_202701
    ADD CONSTRAINT audit_event_202701_pkey PRIMARY KEY (audit_event_id, occurred_at);


--
-- Name: audit_event_202702 audit_event_202702_pkey; Type: CONSTRAINT; Schema: audit; Owner: postgres
--

ALTER TABLE ONLY audit.audit_event_202702
    ADD CONSTRAINT audit_event_202702_pkey PRIMARY KEY (audit_event_id, occurred_at);


--
-- Name: backfill_batch backfill_batch_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.backfill_batch
    ADD CONSTRAINT backfill_batch_pkey PRIMARY KEY (backfill_job_id, batch_number);


--
-- Name: backfill_job backfill_job_job_name_key; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.backfill_job
    ADD CONSTRAINT backfill_job_job_name_key UNIQUE (job_name);


--
-- Name: backfill_job backfill_job_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.backfill_job
    ADD CONSTRAINT backfill_job_pkey PRIMARY KEY (backfill_job_id);


--
-- Name: clinical_note_content clinical_note_content_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.clinical_note_content
    ADD CONSTRAINT clinical_note_content_pkey PRIMARY KEY (note_reference_id);


--
-- Name: clinical_note_head clinical_note_head_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.clinical_note_head
    ADD CONSTRAINT clinical_note_head_pkey PRIMARY KEY (source_system, note_id);


--
-- Name: clinical_note_reference clinical_note_reference_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.clinical_note_reference
    ADD CONSTRAINT clinical_note_reference_pkey PRIMARY KEY (note_reference_id);


--
-- Name: extraction_run extraction_run_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.extraction_run
    ADD CONSTRAINT extraction_run_pkey PRIMARY KEY (extraction_run_id);


--
-- Name: note_extraction note_extraction_extraction_run_id_key; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_extraction
    ADD CONSTRAINT note_extraction_extraction_run_id_key UNIQUE (extraction_run_id);


--
-- Name: note_extraction note_extraction_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_extraction
    ADD CONSTRAINT note_extraction_pkey PRIMARY KEY (note_extraction_id);


--
-- Name: note_investigation note_investigation_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_investigation
    ADD CONSTRAINT note_investigation_pkey PRIMARY KEY (note_investigation_id);


--
-- Name: note_medication note_medication_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_medication
    ADD CONSTRAINT note_medication_pkey PRIMARY KEY (note_medication_id);


--
-- Name: review_decision review_decision_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_pkey PRIMARY KEY (review_decision_id);


--
-- Name: terminology_candidate terminology_candidate_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.terminology_candidate
    ADD CONSTRAINT terminology_candidate_pkey PRIMARY KEY (terminology_candidate_id);


--
-- Name: extraction_run uq_extraction_run_dedup; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.extraction_run
    ADD CONSTRAINT uq_extraction_run_dedup UNIQUE (dedup_key);


--
-- Name: note_investigation uq_note_investigation_index; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_investigation
    ADD CONSTRAINT uq_note_investigation_index UNIQUE (note_extraction_id, item_index);


--
-- Name: note_medication uq_note_medication_index; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_medication
    ADD CONSTRAINT uq_note_medication_index UNIQUE (note_extraction_id, item_index);


--
-- Name: clinical_note_reference uq_note_reference_version; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.clinical_note_reference
    ADD CONSTRAINT uq_note_reference_version UNIQUE (source_system, note_id, note_version);


--
-- Name: writeback_operation uq_writeback_client_key; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_operation
    ADD CONSTRAINT uq_writeback_client_key UNIQUE (requested_by, client_idempotency_key);


--
-- Name: writeback_item writeback_item_emr_idempotency_key_key; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_item
    ADD CONSTRAINT writeback_item_emr_idempotency_key_key UNIQUE (emr_idempotency_key);


--
-- Name: writeback_item writeback_item_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_item
    ADD CONSTRAINT writeback_item_pkey PRIMARY KEY (writeback_item_id);


--
-- Name: writeback_operation writeback_operation_pkey; Type: CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_operation
    ADD CONSTRAINT writeback_operation_pkey PRIMARY KEY (writeback_operation_id);


--
-- Name: emr_attachments emr_attachments_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_attachments
    ADD CONSTRAINT emr_attachments_pkey PRIMARY KEY (id);


--
-- Name: emr_doctors emr_doctors_login_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_doctors
    ADD CONSTRAINT emr_doctors_login_key UNIQUE (login);


--
-- Name: emr_doctors emr_doctors_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_doctors
    ADD CONSTRAINT emr_doctors_pkey PRIMARY KEY (id);


--
-- Name: emr_encounter_assignments emr_encounter_assignments_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_encounter_assignments
    ADD CONSTRAINT emr_encounter_assignments_pkey PRIMARY KEY (encounter_id, doctor_id);


--
-- Name: emr_encounters emr_encounters_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_encounters
    ADD CONSTRAINT emr_encounters_pkey PRIMARY KEY (id);


--
-- Name: emr_encounters emr_encounters_reference_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_encounters
    ADD CONSTRAINT emr_encounters_reference_key UNIQUE (reference);


--
-- Name: emr_extraction_links emr_extraction_links_event_id_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_extraction_links
    ADD CONSTRAINT emr_extraction_links_event_id_key UNIQUE (event_id);


--
-- Name: emr_extraction_links emr_extraction_links_extraction_id_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_extraction_links
    ADD CONSTRAINT emr_extraction_links_extraction_id_key UNIQUE (extraction_id);


--
-- Name: emr_extraction_links emr_extraction_links_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_extraction_links
    ADD CONSTRAINT emr_extraction_links_pkey PRIMARY KEY (note_id, note_version);


--
-- Name: emr_note_versions emr_note_versions_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_note_versions
    ADD CONSTRAINT emr_note_versions_pkey PRIMARY KEY (note_id, version);


--
-- Name: emr_notes emr_notes_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_notes
    ADD CONSTRAINT emr_notes_pkey PRIMARY KEY (id);


--
-- Name: emr_outbox_events emr_outbox_events_correlation_id_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_outbox_events
    ADD CONSTRAINT emr_outbox_events_correlation_id_key UNIQUE (correlation_id);


--
-- Name: emr_outbox_events emr_outbox_events_note_id_note_version_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_outbox_events
    ADD CONSTRAINT emr_outbox_events_note_id_note_version_key UNIQUE (note_id, note_version);


--
-- Name: emr_outbox_events emr_outbox_events_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_outbox_events
    ADD CONSTRAINT emr_outbox_events_pkey PRIMARY KEY (event_id);


--
-- Name: emr_patients emr_patients_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_patients
    ADD CONSTRAINT emr_patients_pkey PRIMARY KEY (id);


--
-- Name: emr_patients emr_patients_reference_key; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_patients
    ADD CONSTRAINT emr_patients_reference_key UNIQUE (reference);


--
-- Name: emr_processed_messages emr_processed_messages_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_processed_messages
    ADD CONSTRAINT emr_processed_messages_pkey PRIMARY KEY (event_id);


--
-- Name: emr_security_events emr_security_events_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_security_events
    ADD CONSTRAINT emr_security_events_pkey PRIMARY KEY (id);


--
-- Name: emr_sessions emr_sessions_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_sessions
    ADD CONSTRAINT emr_sessions_pkey PRIMARY KEY (id);


--
-- Name: emr_version_attachments emr_version_attachments_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_version_attachments
    ADD CONSTRAINT emr_version_attachments_pkey PRIMARY KEY (note_id, version, attachment_id);


--
-- Name: entity_review_audit entity_review_audit_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.entity_review_audit
    ADD CONSTRAINT entity_review_audit_pkey PRIMARY KEY (review_id);


--
-- Name: extracted_investigations extracted_investigations_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.extracted_investigations
    ADD CONSTRAINT extracted_investigations_pkey PRIMARY KEY (investigation_id);


--
-- Name: extracted_medications extracted_medications_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.extracted_medications
    ADD CONSTRAINT extracted_medications_pkey PRIMARY KEY (medication_id);


--
-- Name: extraction_runs extraction_runs_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.extraction_runs
    ADD CONSTRAINT extraction_runs_pkey PRIMARY KEY (extraction_id);


--
-- Name: oov_quarantine_items oov_quarantine_items_pkey; Type: CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.oov_quarantine_items
    ADD CONSTRAINT oov_quarantine_items_pkey PRIMARY KEY (quarantine_id);


--
-- Name: drug_alias drug_alias_pkey; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.drug_alias
    ADD CONSTRAINT drug_alias_pkey PRIMARY KEY (drug_alias_id);


--
-- Name: drug_master drug_master_pkey; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.drug_master
    ADD CONSTRAINT drug_master_pkey PRIMARY KEY (drug_master_id);


--
-- Name: investigation_alias investigation_alias_pkey; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.investigation_alias
    ADD CONSTRAINT investigation_alias_pkey PRIMARY KEY (investigation_alias_id);


--
-- Name: investigation_master investigation_master_pkey; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.investigation_master
    ADD CONSTRAINT investigation_master_pkey PRIMARY KEY (investigation_master_id);


--
-- Name: terminology_release terminology_release_pkey; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.terminology_release
    ADD CONSTRAINT terminology_release_pkey PRIMARY KEY (terminology_release_id);


--
-- Name: terminology_release terminology_release_release_label_key; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.terminology_release
    ADD CONSTRAINT terminology_release_release_label_key UNIQUE (release_label);


--
-- Name: drug_alias uq_drug_alias; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.drug_alias
    ADD CONSTRAINT uq_drug_alias UNIQUE (drug_master_id, alias_normalized);


--
-- Name: drug_master uq_drug_master_code; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.drug_master
    ADD CONSTRAINT uq_drug_master_code UNIQUE (terminology_release_id, hospital_drug_code);


--
-- Name: investigation_alias uq_investigation_alias; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.investigation_alias
    ADD CONSTRAINT uq_investigation_alias UNIQUE (investigation_master_id, alias_normalized);


--
-- Name: investigation_master uq_investigation_master_code; Type: CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.investigation_master
    ADD CONSTRAINT uq_investigation_master_code UNIQUE (terminology_release_id, hospital_test_code);


--
-- Name: ix_audit_actor; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX ix_audit_actor ON ONLY audit.audit_event USING btree (actor_id, occurred_at DESC);


--
-- Name: audit_event_202611_actor_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202611_actor_id_occurred_at_idx ON audit.audit_event_202611 USING btree (actor_id, occurred_at DESC);


--
-- Name: ix_audit_resource; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX ix_audit_resource ON ONLY audit.audit_event USING btree (resource_type, resource_id, occurred_at DESC);


--
-- Name: audit_event_202611_resource_type_resource_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202611_resource_type_resource_id_occurred_at_idx ON audit.audit_event_202611 USING btree (resource_type, resource_id, occurred_at DESC);


--
-- Name: ix_audit_patient; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX ix_audit_patient ON ONLY audit.audit_event USING btree (source_system, patient_id, occurred_at DESC) WHERE (patient_id IS NOT NULL);


--
-- Name: audit_event_202611_source_system_patient_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202611_source_system_patient_id_occurred_at_idx ON audit.audit_event_202611 USING btree (source_system, patient_id, occurred_at DESC) WHERE (patient_id IS NOT NULL);


--
-- Name: audit_event_202612_actor_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202612_actor_id_occurred_at_idx ON audit.audit_event_202612 USING btree (actor_id, occurred_at DESC);


--
-- Name: audit_event_202612_resource_type_resource_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202612_resource_type_resource_id_occurred_at_idx ON audit.audit_event_202612 USING btree (resource_type, resource_id, occurred_at DESC);


--
-- Name: audit_event_202612_source_system_patient_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202612_source_system_patient_id_occurred_at_idx ON audit.audit_event_202612 USING btree (source_system, patient_id, occurred_at DESC) WHERE (patient_id IS NOT NULL);


--
-- Name: audit_event_202701_actor_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202701_actor_id_occurred_at_idx ON audit.audit_event_202701 USING btree (actor_id, occurred_at DESC);


--
-- Name: audit_event_202701_resource_type_resource_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202701_resource_type_resource_id_occurred_at_idx ON audit.audit_event_202701 USING btree (resource_type, resource_id, occurred_at DESC);


--
-- Name: audit_event_202701_source_system_patient_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202701_source_system_patient_id_occurred_at_idx ON audit.audit_event_202701 USING btree (source_system, patient_id, occurred_at DESC) WHERE (patient_id IS NOT NULL);


--
-- Name: audit_event_202702_actor_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202702_actor_id_occurred_at_idx ON audit.audit_event_202702 USING btree (actor_id, occurred_at DESC);


--
-- Name: audit_event_202702_resource_type_resource_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202702_resource_type_resource_id_occurred_at_idx ON audit.audit_event_202702 USING btree (resource_type, resource_id, occurred_at DESC);


--
-- Name: audit_event_202702_source_system_patient_id_occurred_at_idx; Type: INDEX; Schema: audit; Owner: postgres
--

CREATE INDEX audit_event_202702_source_system_patient_id_occurred_at_idx ON audit.audit_event_202702 USING btree (source_system, patient_id, occurred_at DESC) WHERE (patient_id IS NOT NULL);


--
-- Name: ix_candidate_investigation; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_candidate_investigation ON cx.terminology_candidate USING btree (note_investigation_id, candidate_rank) WHERE (note_investigation_id IS NOT NULL);


--
-- Name: ix_candidate_medication; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_candidate_medication ON cx.terminology_candidate USING btree (note_medication_id, candidate_rank) WHERE (note_medication_id IS NOT NULL);


--
-- Name: ix_extraction_run_active; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_extraction_run_active ON cx.extraction_run USING btree (status, updated_at) WHERE (status = ANY (ARRAY['received'::text, 'processing'::text, 'failed_retryable'::text]));


--
-- Name: ix_extraction_run_backfill; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_extraction_run_backfill ON cx.extraction_run USING btree (backfill_job_id, status) WHERE (backfill_job_id IS NOT NULL);


--
-- Name: ix_extraction_run_failed; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_extraction_run_failed ON cx.extraction_run USING btree (completed_at DESC) WHERE (status = 'failed_terminal'::text);


--
-- Name: ix_extraction_run_note; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_extraction_run_note ON cx.extraction_run USING btree (note_reference_id, created_at DESC);


--
-- Name: ix_note_content_purge; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_content_purge ON cx.clinical_note_content USING btree (purge_after);


--
-- Name: ix_note_extraction_encounter; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_extraction_encounter ON cx.note_extraction USING btree (source_system, encounter_id, created_at DESC);


--
-- Name: ix_note_extraction_review_queue; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_extraction_review_queue ON cx.note_extraction USING btree (facility_id, created_at, note_extraction_id) INCLUDE (specialty_code, encounter_id, pending_item_count) WHERE (is_active AND (review_state = ANY (ARRAY['pending'::text, 'in_review'::text])));


--
-- Name: ix_note_investigation_master; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_investigation_master ON cx.note_investigation USING btree (matched_investigation_master_id) WHERE (matched_investigation_master_id IS NOT NULL);


--
-- Name: ix_note_medication_master; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_medication_master ON cx.note_medication USING btree (matched_drug_master_id) WHERE (matched_drug_master_id IS NOT NULL);


--
-- Name: ix_note_reference_encounter; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_reference_encounter ON cx.clinical_note_reference USING btree (source_system, encounter_id, note_id, note_version DESC);


--
-- Name: ix_note_reference_patient; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_note_reference_patient ON cx.clinical_note_reference USING btree (source_system, patient_id, note_committed_at DESC);


--
-- Name: ix_review_decision_investigation; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_review_decision_investigation ON cx.review_decision USING btree (note_investigation_id, decided_at DESC) WHERE (note_investigation_id IS NOT NULL);


--
-- Name: ix_review_decision_medication; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_review_decision_medication ON cx.review_decision USING btree (note_medication_id, decided_at DESC) WHERE (note_medication_id IS NOT NULL);


--
-- Name: ix_review_decision_reviewer; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_review_decision_reviewer ON cx.review_decision USING btree (reviewer_user_id, decided_at DESC);


--
-- Name: ix_writeback_item_due; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_writeback_item_due ON cx.writeback_item USING btree (next_attempt_at) WHERE (status = ANY (ARRAY['pending'::text, 'failed_retryable'::text, 'unknown_outcome'::text]));


--
-- Name: ix_writeback_item_encounter_code; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_writeback_item_encounter_code ON cx.writeback_item USING btree (source_system, encounter_id, master_item_code) WHERE (status = ANY (ARRAY['pending'::text, 'submitting'::text, 'succeeded'::text, 'unknown_outcome'::text, 'failed_retryable'::text]));


--
-- Name: ix_writeback_item_operation; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_writeback_item_operation ON cx.writeback_item USING btree (writeback_operation_id);


--
-- Name: ix_writeback_operation_extraction; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE INDEX ix_writeback_operation_extraction ON cx.writeback_operation USING btree (note_extraction_id, created_at DESC);


--
-- Name: uq_note_extraction_active; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE UNIQUE INDEX uq_note_extraction_active ON cx.note_extraction USING btree (note_reference_id) WHERE is_active;


--
-- Name: uq_writeback_item_investigation_live; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE UNIQUE INDEX uq_writeback_item_investigation_live ON cx.writeback_item USING btree (note_investigation_id) WHERE ((note_investigation_id IS NOT NULL) AND (status <> ALL (ARRAY['failed_terminal'::text, 'rejected_by_emr'::text])));


--
-- Name: uq_writeback_item_medication_live; Type: INDEX; Schema: cx; Owner: postgres
--

CREATE UNIQUE INDEX uq_writeback_item_medication_live ON cx.writeback_item USING btree (note_medication_id) WHERE ((note_medication_id IS NOT NULL) AND (status <> ALL (ARRAY['failed_terminal'::text, 'rejected_by_emr'::text])));


--
-- Name: ix_emr_outbox_pending; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_emr_outbox_pending ON public.emr_outbox_events USING btree (next_retry_at) WHERE (published_at IS NULL);


--
-- Name: ix_emr_sessions_expiry; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_emr_sessions_expiry ON public.emr_sessions USING btree (expires_at);


--
-- Name: ix_entity_review_audit_extraction_id; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_entity_review_audit_extraction_id ON public.entity_review_audit USING btree (extraction_id, entity_type, entity_index, version_number);


--
-- Name: ix_extracted_investigations_extraction_id; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_extracted_investigations_extraction_id ON public.extracted_investigations USING btree (extraction_id);


--
-- Name: ix_extracted_medications_extraction_id; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_extracted_medications_extraction_id ON public.extracted_medications USING btree (extraction_id);


--
-- Name: ix_extraction_runs_embedding_hnsw; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_extraction_runs_embedding_hnsw ON public.extraction_runs USING hnsw (note_embedding public.vector_cosine_ops);


--
-- Name: ix_extraction_runs_extracted_at; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_extraction_runs_extracted_at ON public.extraction_runs USING btree (extracted_at DESC);


--
-- Name: ix_oov_quarantine_items_status; Type: INDEX; Schema: public; Owner: cx_admin
--

CREATE INDEX ix_oov_quarantine_items_status ON public.oov_quarantine_items USING btree (review_status, created_at DESC);


--
-- Name: ix_drug_alias_lookup; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE INDEX ix_drug_alias_lookup ON terminology.drug_alias USING btree (alias_normalized);


--
-- Name: ix_drug_master_search; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE INDEX ix_drug_master_search ON terminology.drug_master USING gin (search_document);


--
-- Name: ix_drug_master_trgm; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE INDEX ix_drug_master_trgm ON terminology.drug_master USING gin (lower(generic_name) public.gin_trgm_ops);


--
-- Name: ix_investigation_alias_lookup; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE INDEX ix_investigation_alias_lookup ON terminology.investigation_alias USING btree (alias_normalized);


--
-- Name: ix_investigation_master_search; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE INDEX ix_investigation_master_search ON terminology.investigation_master USING gin (search_document);


--
-- Name: ix_investigation_master_trgm; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE INDEX ix_investigation_master_trgm ON terminology.investigation_master USING gin (lower(display_name) public.gin_trgm_ops);


--
-- Name: uq_terminology_release_single_active; Type: INDEX; Schema: terminology; Owner: postgres
--

CREATE UNIQUE INDEX uq_terminology_release_single_active ON terminology.terminology_release USING btree (status) WHERE (status = 'active'::text);


--
-- Name: audit_event_202611_actor_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_actor ATTACH PARTITION audit.audit_event_202611_actor_id_occurred_at_idx;


--
-- Name: audit_event_202611_pkey; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.audit_event_pkey ATTACH PARTITION audit.audit_event_202611_pkey;


--
-- Name: audit_event_202611_resource_type_resource_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_resource ATTACH PARTITION audit.audit_event_202611_resource_type_resource_id_occurred_at_idx;


--
-- Name: audit_event_202611_source_system_patient_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_patient ATTACH PARTITION audit.audit_event_202611_source_system_patient_id_occurred_at_idx;


--
-- Name: audit_event_202612_actor_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_actor ATTACH PARTITION audit.audit_event_202612_actor_id_occurred_at_idx;


--
-- Name: audit_event_202612_pkey; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.audit_event_pkey ATTACH PARTITION audit.audit_event_202612_pkey;


--
-- Name: audit_event_202612_resource_type_resource_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_resource ATTACH PARTITION audit.audit_event_202612_resource_type_resource_id_occurred_at_idx;


--
-- Name: audit_event_202612_source_system_patient_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_patient ATTACH PARTITION audit.audit_event_202612_source_system_patient_id_occurred_at_idx;


--
-- Name: audit_event_202701_actor_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_actor ATTACH PARTITION audit.audit_event_202701_actor_id_occurred_at_idx;


--
-- Name: audit_event_202701_pkey; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.audit_event_pkey ATTACH PARTITION audit.audit_event_202701_pkey;


--
-- Name: audit_event_202701_resource_type_resource_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_resource ATTACH PARTITION audit.audit_event_202701_resource_type_resource_id_occurred_at_idx;


--
-- Name: audit_event_202701_source_system_patient_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_patient ATTACH PARTITION audit.audit_event_202701_source_system_patient_id_occurred_at_idx;


--
-- Name: audit_event_202702_actor_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_actor ATTACH PARTITION audit.audit_event_202702_actor_id_occurred_at_idx;


--
-- Name: audit_event_202702_pkey; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.audit_event_pkey ATTACH PARTITION audit.audit_event_202702_pkey;


--
-- Name: audit_event_202702_resource_type_resource_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_resource ATTACH PARTITION audit.audit_event_202702_resource_type_resource_id_occurred_at_idx;


--
-- Name: audit_event_202702_source_system_patient_id_occurred_at_idx; Type: INDEX ATTACH; Schema: audit; Owner: postgres
--

ALTER INDEX audit.ix_audit_patient ATTACH PARTITION audit.audit_event_202702_source_system_patient_id_occurred_at_idx;


--
-- Name: emr_attachments emr_attachments_immutable; Type: TRIGGER; Schema: public; Owner: cx_admin
--

CREATE TRIGGER emr_attachments_immutable BEFORE DELETE OR UPDATE ON public.emr_attachments FOR EACH ROW EXECUTE FUNCTION public.emr_reject_immutable_change();


--
-- Name: emr_extraction_links emr_extraction_links_immutable; Type: TRIGGER; Schema: public; Owner: cx_admin
--

CREATE TRIGGER emr_extraction_links_immutable BEFORE DELETE OR UPDATE ON public.emr_extraction_links FOR EACH ROW EXECUTE FUNCTION public.emr_reject_immutable_change();


--
-- Name: emr_note_versions emr_note_versions_immutable; Type: TRIGGER; Schema: public; Owner: cx_admin
--

CREATE TRIGGER emr_note_versions_immutable BEFORE DELETE OR UPDATE ON public.emr_note_versions FOR EACH ROW EXECUTE FUNCTION public.emr_reject_immutable_change();


--
-- Name: emr_processed_messages emr_processed_messages_immutable; Type: TRIGGER; Schema: public; Owner: cx_admin
--

CREATE TRIGGER emr_processed_messages_immutable BEFORE DELETE OR UPDATE ON public.emr_processed_messages FOR EACH ROW EXECUTE FUNCTION public.emr_reject_immutable_change();


--
-- Name: emr_security_events emr_security_events_immutable; Type: TRIGGER; Schema: public; Owner: cx_admin
--

CREATE TRIGGER emr_security_events_immutable BEFORE DELETE OR UPDATE ON public.emr_security_events FOR EACH ROW EXECUTE FUNCTION public.emr_reject_immutable_change();


--
-- Name: emr_version_attachments emr_version_attachments_immutable; Type: TRIGGER; Schema: public; Owner: cx_admin
--

CREATE TRIGGER emr_version_attachments_immutable BEFORE DELETE OR UPDATE ON public.emr_version_attachments FOR EACH ROW EXECUTE FUNCTION public.emr_reject_immutable_change();


--
-- Name: backfill_batch backfill_batch_backfill_job_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.backfill_batch
    ADD CONSTRAINT backfill_batch_backfill_job_id_fkey FOREIGN KEY (backfill_job_id) REFERENCES cx.backfill_job(backfill_job_id);


--
-- Name: clinical_note_content clinical_note_content_note_reference_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.clinical_note_content
    ADD CONSTRAINT clinical_note_content_note_reference_id_fkey FOREIGN KEY (note_reference_id) REFERENCES cx.clinical_note_reference(note_reference_id);


--
-- Name: clinical_note_head clinical_note_head_latest_note_reference_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.clinical_note_head
    ADD CONSTRAINT clinical_note_head_latest_note_reference_id_fkey FOREIGN KEY (latest_note_reference_id) REFERENCES cx.clinical_note_reference(note_reference_id);


--
-- Name: extraction_run extraction_run_note_reference_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.extraction_run
    ADD CONSTRAINT extraction_run_note_reference_id_fkey FOREIGN KEY (note_reference_id) REFERENCES cx.clinical_note_reference(note_reference_id);


--
-- Name: extraction_run extraction_run_terminology_release_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.extraction_run
    ADD CONSTRAINT extraction_run_terminology_release_id_fkey FOREIGN KEY (terminology_release_id) REFERENCES terminology.terminology_release(terminology_release_id);


--
-- Name: extraction_run fk_extraction_run_backfill_job; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.extraction_run
    ADD CONSTRAINT fk_extraction_run_backfill_job FOREIGN KEY (backfill_job_id) REFERENCES cx.backfill_job(backfill_job_id);


--
-- Name: note_investigation fk_note_investigation_latest_decision; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_investigation
    ADD CONSTRAINT fk_note_investigation_latest_decision FOREIGN KEY (latest_review_decision_id) REFERENCES cx.review_decision(review_decision_id);


--
-- Name: note_medication fk_note_medication_latest_decision; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_medication
    ADD CONSTRAINT fk_note_medication_latest_decision FOREIGN KEY (latest_review_decision_id) REFERENCES cx.review_decision(review_decision_id);


--
-- Name: note_extraction note_extraction_extraction_run_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_extraction
    ADD CONSTRAINT note_extraction_extraction_run_id_fkey FOREIGN KEY (extraction_run_id) REFERENCES cx.extraction_run(extraction_run_id);


--
-- Name: note_extraction note_extraction_note_reference_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_extraction
    ADD CONSTRAINT note_extraction_note_reference_id_fkey FOREIGN KEY (note_reference_id) REFERENCES cx.clinical_note_reference(note_reference_id);


--
-- Name: note_investigation note_investigation_matched_investigation_master_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_investigation
    ADD CONSTRAINT note_investigation_matched_investigation_master_id_fkey FOREIGN KEY (matched_investigation_master_id) REFERENCES terminology.investigation_master(investigation_master_id);


--
-- Name: note_investigation note_investigation_note_extraction_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_investigation
    ADD CONSTRAINT note_investigation_note_extraction_id_fkey FOREIGN KEY (note_extraction_id) REFERENCES cx.note_extraction(note_extraction_id);


--
-- Name: note_medication note_medication_matched_drug_master_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_medication
    ADD CONSTRAINT note_medication_matched_drug_master_id_fkey FOREIGN KEY (matched_drug_master_id) REFERENCES terminology.drug_master(drug_master_id);


--
-- Name: note_medication note_medication_note_extraction_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.note_medication
    ADD CONSTRAINT note_medication_note_extraction_id_fkey FOREIGN KEY (note_extraction_id) REFERENCES cx.note_extraction(note_extraction_id);


--
-- Name: review_decision review_decision_note_extraction_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_note_extraction_id_fkey FOREIGN KEY (note_extraction_id) REFERENCES cx.note_extraction(note_extraction_id);


--
-- Name: review_decision review_decision_note_investigation_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_note_investigation_id_fkey FOREIGN KEY (note_investigation_id) REFERENCES cx.note_investigation(note_investigation_id);


--
-- Name: review_decision review_decision_note_medication_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_note_medication_id_fkey FOREIGN KEY (note_medication_id) REFERENCES cx.note_medication(note_medication_id);


--
-- Name: review_decision review_decision_selected_drug_master_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_selected_drug_master_id_fkey FOREIGN KEY (selected_drug_master_id) REFERENCES terminology.drug_master(drug_master_id);


--
-- Name: review_decision review_decision_selected_investigation_master_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_selected_investigation_master_id_fkey FOREIGN KEY (selected_investigation_master_id) REFERENCES terminology.investigation_master(investigation_master_id);


--
-- Name: review_decision review_decision_supersedes_review_decision_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.review_decision
    ADD CONSTRAINT review_decision_supersedes_review_decision_id_fkey FOREIGN KEY (supersedes_review_decision_id) REFERENCES cx.review_decision(review_decision_id);


--
-- Name: terminology_candidate terminology_candidate_drug_master_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.terminology_candidate
    ADD CONSTRAINT terminology_candidate_drug_master_id_fkey FOREIGN KEY (drug_master_id) REFERENCES terminology.drug_master(drug_master_id);


--
-- Name: terminology_candidate terminology_candidate_investigation_master_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.terminology_candidate
    ADD CONSTRAINT terminology_candidate_investigation_master_id_fkey FOREIGN KEY (investigation_master_id) REFERENCES terminology.investigation_master(investigation_master_id);


--
-- Name: terminology_candidate terminology_candidate_note_investigation_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.terminology_candidate
    ADD CONSTRAINT terminology_candidate_note_investigation_id_fkey FOREIGN KEY (note_investigation_id) REFERENCES cx.note_investigation(note_investigation_id);


--
-- Name: terminology_candidate terminology_candidate_note_medication_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.terminology_candidate
    ADD CONSTRAINT terminology_candidate_note_medication_id_fkey FOREIGN KEY (note_medication_id) REFERENCES cx.note_medication(note_medication_id);


--
-- Name: writeback_item writeback_item_note_investigation_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_item
    ADD CONSTRAINT writeback_item_note_investigation_id_fkey FOREIGN KEY (note_investigation_id) REFERENCES cx.note_investigation(note_investigation_id);


--
-- Name: writeback_item writeback_item_note_medication_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_item
    ADD CONSTRAINT writeback_item_note_medication_id_fkey FOREIGN KEY (note_medication_id) REFERENCES cx.note_medication(note_medication_id);


--
-- Name: writeback_item writeback_item_review_decision_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_item
    ADD CONSTRAINT writeback_item_review_decision_id_fkey FOREIGN KEY (review_decision_id) REFERENCES cx.review_decision(review_decision_id);


--
-- Name: writeback_item writeback_item_writeback_operation_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_item
    ADD CONSTRAINT writeback_item_writeback_operation_id_fkey FOREIGN KEY (writeback_operation_id) REFERENCES cx.writeback_operation(writeback_operation_id);


--
-- Name: writeback_operation writeback_operation_note_extraction_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_operation
    ADD CONSTRAINT writeback_operation_note_extraction_id_fkey FOREIGN KEY (note_extraction_id) REFERENCES cx.note_extraction(note_extraction_id);


--
-- Name: writeback_operation writeback_operation_note_reference_id_fkey; Type: FK CONSTRAINT; Schema: cx; Owner: postgres
--

ALTER TABLE ONLY cx.writeback_operation
    ADD CONSTRAINT writeback_operation_note_reference_id_fkey FOREIGN KEY (note_reference_id) REFERENCES cx.clinical_note_reference(note_reference_id);


--
-- Name: emr_attachments emr_attachments_note_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_attachments
    ADD CONSTRAINT emr_attachments_note_id_fkey FOREIGN KEY (note_id) REFERENCES public.emr_notes(id);


--
-- Name: emr_encounter_assignments emr_encounter_assignments_doctor_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_encounter_assignments
    ADD CONSTRAINT emr_encounter_assignments_doctor_id_fkey FOREIGN KEY (doctor_id) REFERENCES public.emr_doctors(id);


--
-- Name: emr_encounter_assignments emr_encounter_assignments_encounter_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_encounter_assignments
    ADD CONSTRAINT emr_encounter_assignments_encounter_id_fkey FOREIGN KEY (encounter_id) REFERENCES public.emr_encounters(id);


--
-- Name: emr_encounters emr_encounters_patient_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_encounters
    ADD CONSTRAINT emr_encounters_patient_id_fkey FOREIGN KEY (patient_id) REFERENCES public.emr_patients(id);


--
-- Name: emr_extraction_links emr_extraction_links_event_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_extraction_links
    ADD CONSTRAINT emr_extraction_links_event_id_fkey FOREIGN KEY (event_id) REFERENCES public.emr_outbox_events(event_id);


--
-- Name: emr_extraction_links emr_extraction_links_extraction_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_extraction_links
    ADD CONSTRAINT emr_extraction_links_extraction_id_fkey FOREIGN KEY (extraction_id) REFERENCES public.extraction_runs(extraction_id);


--
-- Name: emr_extraction_links emr_extraction_links_note_id_note_version_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_extraction_links
    ADD CONSTRAINT emr_extraction_links_note_id_note_version_fkey FOREIGN KEY (note_id, note_version) REFERENCES public.emr_note_versions(note_id, version);


--
-- Name: emr_note_versions emr_note_versions_author_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_note_versions
    ADD CONSTRAINT emr_note_versions_author_id_fkey FOREIGN KEY (author_id) REFERENCES public.emr_doctors(id);


--
-- Name: emr_note_versions emr_note_versions_encounter_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_note_versions
    ADD CONSTRAINT emr_note_versions_encounter_id_fkey FOREIGN KEY (encounter_id) REFERENCES public.emr_encounters(id);


--
-- Name: emr_note_versions emr_note_versions_note_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_note_versions
    ADD CONSTRAINT emr_note_versions_note_id_fkey FOREIGN KEY (note_id) REFERENCES public.emr_notes(id);


--
-- Name: emr_notes emr_notes_author_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_notes
    ADD CONSTRAINT emr_notes_author_id_fkey FOREIGN KEY (author_id) REFERENCES public.emr_doctors(id);


--
-- Name: emr_notes emr_notes_encounter_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_notes
    ADD CONSTRAINT emr_notes_encounter_id_fkey FOREIGN KEY (encounter_id) REFERENCES public.emr_encounters(id);


--
-- Name: emr_outbox_events emr_outbox_events_note_id_note_version_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_outbox_events
    ADD CONSTRAINT emr_outbox_events_note_id_note_version_fkey FOREIGN KEY (note_id, note_version) REFERENCES public.emr_note_versions(note_id, version);


--
-- Name: emr_processed_messages emr_processed_messages_event_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_processed_messages
    ADD CONSTRAINT emr_processed_messages_event_id_fkey FOREIGN KEY (event_id) REFERENCES public.emr_outbox_events(event_id);


--
-- Name: emr_security_events emr_security_events_doctor_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_security_events
    ADD CONSTRAINT emr_security_events_doctor_id_fkey FOREIGN KEY (doctor_id) REFERENCES public.emr_doctors(id);


--
-- Name: emr_sessions emr_sessions_doctor_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_sessions
    ADD CONSTRAINT emr_sessions_doctor_id_fkey FOREIGN KEY (doctor_id) REFERENCES public.emr_doctors(id);


--
-- Name: emr_version_attachments emr_version_attachments_attachment_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_version_attachments
    ADD CONSTRAINT emr_version_attachments_attachment_id_fkey FOREIGN KEY (attachment_id) REFERENCES public.emr_attachments(id);


--
-- Name: emr_version_attachments emr_version_attachments_note_id_version_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.emr_version_attachments
    ADD CONSTRAINT emr_version_attachments_note_id_version_fkey FOREIGN KEY (note_id, version) REFERENCES public.emr_note_versions(note_id, version);


--
-- Name: entity_review_audit entity_review_audit_extraction_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.entity_review_audit
    ADD CONSTRAINT entity_review_audit_extraction_id_fkey FOREIGN KEY (extraction_id) REFERENCES public.extraction_runs(extraction_id) ON DELETE CASCADE;


--
-- Name: extracted_investigations extracted_investigations_extraction_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.extracted_investigations
    ADD CONSTRAINT extracted_investigations_extraction_id_fkey FOREIGN KEY (extraction_id) REFERENCES public.extraction_runs(extraction_id) ON DELETE CASCADE;


--
-- Name: extracted_medications extracted_medications_extraction_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.extracted_medications
    ADD CONSTRAINT extracted_medications_extraction_id_fkey FOREIGN KEY (extraction_id) REFERENCES public.extraction_runs(extraction_id) ON DELETE CASCADE;


--
-- Name: oov_quarantine_items oov_quarantine_items_extraction_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: cx_admin
--

ALTER TABLE ONLY public.oov_quarantine_items
    ADD CONSTRAINT oov_quarantine_items_extraction_id_fkey FOREIGN KEY (extraction_id) REFERENCES public.extraction_runs(extraction_id) ON DELETE CASCADE;


--
-- Name: drug_alias drug_alias_drug_master_id_fkey; Type: FK CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.drug_alias
    ADD CONSTRAINT drug_alias_drug_master_id_fkey FOREIGN KEY (drug_master_id) REFERENCES terminology.drug_master(drug_master_id);


--
-- Name: drug_master drug_master_terminology_release_id_fkey; Type: FK CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.drug_master
    ADD CONSTRAINT drug_master_terminology_release_id_fkey FOREIGN KEY (terminology_release_id) REFERENCES terminology.terminology_release(terminology_release_id);


--
-- Name: investigation_alias investigation_alias_investigation_master_id_fkey; Type: FK CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.investigation_alias
    ADD CONSTRAINT investigation_alias_investigation_master_id_fkey FOREIGN KEY (investigation_master_id) REFERENCES terminology.investigation_master(investigation_master_id);


--
-- Name: investigation_master investigation_master_terminology_release_id_fkey; Type: FK CONSTRAINT; Schema: terminology; Owner: postgres
--

ALTER TABLE ONLY terminology.investigation_master
    ADD CONSTRAINT investigation_master_terminology_release_id_fkey FOREIGN KEY (terminology_release_id) REFERENCES terminology.terminology_release(terminology_release_id);


--
-- Name: SCHEMA audit; Type: ACL; Schema: -; Owner: postgres
--

GRANT USAGE ON SCHEMA audit TO cx_worker_role;
GRANT USAGE ON SCHEMA audit TO cx_api_role;
GRANT USAGE ON SCHEMA audit TO cx_writeback_role;
GRANT USAGE ON SCHEMA audit TO cx_readonly_role;


--
-- Name: SCHEMA cx; Type: ACL; Schema: -; Owner: postgres
--

GRANT USAGE ON SCHEMA cx TO cx_worker_role;
GRANT USAGE ON SCHEMA cx TO cx_api_role;
GRANT USAGE ON SCHEMA cx TO cx_writeback_role;
GRANT USAGE ON SCHEMA cx TO cx_readonly_role;


--
-- Name: SCHEMA public; Type: ACL; Schema: -; Owner: pg_database_owner
--

GRANT ALL ON SCHEMA public TO cx_admin;
GRANT USAGE ON SCHEMA public TO cx_runtime;


--
-- Name: SCHEMA terminology; Type: ACL; Schema: -; Owner: postgres
--

GRANT USAGE ON SCHEMA terminology TO cx_worker_role;
GRANT USAGE ON SCHEMA terminology TO cx_api_role;
GRANT USAGE ON SCHEMA terminology TO cx_writeback_role;
GRANT USAGE ON SCHEMA terminology TO cx_readonly_role;


--
-- Name: TABLE audit_event; Type: ACL; Schema: audit; Owner: postgres
--

GRANT INSERT ON TABLE audit.audit_event TO cx_worker_role;
GRANT SELECT,INSERT ON TABLE audit.audit_event TO cx_api_role;
GRANT INSERT ON TABLE audit.audit_event TO cx_writeback_role;


--
-- Name: TABLE backfill_batch; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.backfill_batch TO cx_worker_role;
GRANT SELECT ON TABLE cx.backfill_batch TO cx_api_role;


--
-- Name: TABLE backfill_job; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT,UPDATE ON TABLE cx.backfill_job TO cx_worker_role;
GRANT SELECT,INSERT,UPDATE ON TABLE cx.backfill_job TO cx_api_role;


--
-- Name: TABLE clinical_note_content; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.clinical_note_content TO cx_worker_role;
GRANT SELECT ON TABLE cx.clinical_note_content TO cx_api_role;


--
-- Name: TABLE clinical_note_head; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT,UPDATE ON TABLE cx.clinical_note_head TO cx_worker_role;
GRANT SELECT ON TABLE cx.clinical_note_head TO cx_api_role;
GRANT SELECT ON TABLE cx.clinical_note_head TO cx_writeback_role;


--
-- Name: TABLE clinical_note_reference; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.clinical_note_reference TO cx_worker_role;
GRANT SELECT ON TABLE cx.clinical_note_reference TO cx_api_role;
GRANT SELECT ON TABLE cx.clinical_note_reference TO cx_writeback_role;
GRANT SELECT ON TABLE cx.clinical_note_reference TO cx_readonly_role;


--
-- Name: TABLE extraction_run; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT,UPDATE ON TABLE cx.extraction_run TO cx_worker_role;
GRANT SELECT ON TABLE cx.extraction_run TO cx_api_role;
GRANT SELECT ON TABLE cx.extraction_run TO cx_readonly_role;


--
-- Name: COLUMN extraction_run.status; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(status) ON TABLE cx.extraction_run TO cx_api_role;


--
-- Name: COLUMN extraction_run.attempt_count; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(attempt_count) ON TABLE cx.extraction_run TO cx_api_role;


--
-- Name: COLUMN extraction_run.next_attempt_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(next_attempt_at) ON TABLE cx.extraction_run TO cx_api_role;


--
-- Name: COLUMN extraction_run.updated_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(updated_at) ON TABLE cx.extraction_run TO cx_api_role;


--
-- Name: TABLE note_extraction; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.note_extraction TO cx_worker_role;
GRANT SELECT ON TABLE cx.note_extraction TO cx_api_role;
GRANT SELECT ON TABLE cx.note_extraction TO cx_writeback_role;
GRANT SELECT ON TABLE cx.note_extraction TO cx_readonly_role;


--
-- Name: COLUMN note_extraction.is_active; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(is_active) ON TABLE cx.note_extraction TO cx_worker_role;


--
-- Name: COLUMN note_extraction.review_state; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(review_state) ON TABLE cx.note_extraction TO cx_worker_role;
GRANT UPDATE(review_state) ON TABLE cx.note_extraction TO cx_api_role;


--
-- Name: COLUMN note_extraction.pending_item_count; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(pending_item_count) ON TABLE cx.note_extraction TO cx_api_role;


--
-- Name: COLUMN note_extraction.updated_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(updated_at) ON TABLE cx.note_extraction TO cx_worker_role;
GRANT UPDATE(updated_at) ON TABLE cx.note_extraction TO cx_api_role;


--
-- Name: COLUMN note_extraction.row_version; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(row_version) ON TABLE cx.note_extraction TO cx_worker_role;
GRANT UPDATE(row_version) ON TABLE cx.note_extraction TO cx_api_role;


--
-- Name: TABLE note_investigation; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.note_investigation TO cx_worker_role;
GRANT SELECT ON TABLE cx.note_investigation TO cx_api_role;
GRANT SELECT ON TABLE cx.note_investigation TO cx_readonly_role;


--
-- Name: COLUMN note_investigation.review_status; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(review_status) ON TABLE cx.note_investigation TO cx_worker_role;
GRANT UPDATE(review_status) ON TABLE cx.note_investigation TO cx_api_role;


--
-- Name: COLUMN note_investigation.latest_review_decision_id; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(latest_review_decision_id) ON TABLE cx.note_investigation TO cx_api_role;


--
-- Name: COLUMN note_investigation.row_version; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(row_version) ON TABLE cx.note_investigation TO cx_worker_role;
GRANT UPDATE(row_version) ON TABLE cx.note_investigation TO cx_api_role;


--
-- Name: COLUMN note_investigation.updated_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(updated_at) ON TABLE cx.note_investigation TO cx_worker_role;
GRANT UPDATE(updated_at) ON TABLE cx.note_investigation TO cx_api_role;


--
-- Name: TABLE note_medication; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.note_medication TO cx_worker_role;
GRANT SELECT ON TABLE cx.note_medication TO cx_api_role;
GRANT SELECT ON TABLE cx.note_medication TO cx_readonly_role;


--
-- Name: COLUMN note_medication.review_status; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(review_status) ON TABLE cx.note_medication TO cx_worker_role;
GRANT UPDATE(review_status) ON TABLE cx.note_medication TO cx_api_role;


--
-- Name: COLUMN note_medication.latest_review_decision_id; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(latest_review_decision_id) ON TABLE cx.note_medication TO cx_api_role;


--
-- Name: COLUMN note_medication.row_version; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(row_version) ON TABLE cx.note_medication TO cx_worker_role;
GRANT UPDATE(row_version) ON TABLE cx.note_medication TO cx_api_role;


--
-- Name: COLUMN note_medication.updated_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(updated_at) ON TABLE cx.note_medication TO cx_worker_role;
GRANT UPDATE(updated_at) ON TABLE cx.note_medication TO cx_api_role;


--
-- Name: TABLE review_decision; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.review_decision TO cx_api_role;
GRANT SELECT ON TABLE cx.review_decision TO cx_writeback_role;
GRANT SELECT ON TABLE cx.review_decision TO cx_readonly_role;


--
-- Name: TABLE terminology_candidate; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.terminology_candidate TO cx_worker_role;
GRANT SELECT ON TABLE cx.terminology_candidate TO cx_api_role;
GRANT SELECT ON TABLE cx.terminology_candidate TO cx_readonly_role;


--
-- Name: TABLE writeback_item; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.writeback_item TO cx_api_role;
GRANT SELECT ON TABLE cx.writeback_item TO cx_writeback_role;
GRANT SELECT ON TABLE cx.writeback_item TO cx_readonly_role;


--
-- Name: COLUMN writeback_item.status; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(status) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.attempt_count; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(attempt_count) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.lease_token; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(lease_token) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.lease_owner; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(lease_owner) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.lease_expires_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(lease_expires_at) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.next_attempt_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(next_attempt_at) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.emr_order_id; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(emr_order_id) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.emr_response_code; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(emr_response_code) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.last_error_code; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(last_error_code) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.last_error_detail; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(last_error_detail) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.updated_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(updated_at) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: COLUMN writeback_item.completed_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(completed_at) ON TABLE cx.writeback_item TO cx_writeback_role;


--
-- Name: TABLE writeback_operation; Type: ACL; Schema: cx; Owner: postgres
--

GRANT SELECT,INSERT ON TABLE cx.writeback_operation TO cx_api_role;
GRANT SELECT ON TABLE cx.writeback_operation TO cx_writeback_role;
GRANT SELECT ON TABLE cx.writeback_operation TO cx_readonly_role;


--
-- Name: COLUMN writeback_operation.status; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(status) ON TABLE cx.writeback_operation TO cx_writeback_role;


--
-- Name: COLUMN writeback_operation.updated_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(updated_at) ON TABLE cx.writeback_operation TO cx_writeback_role;


--
-- Name: COLUMN writeback_operation.completed_at; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(completed_at) ON TABLE cx.writeback_operation TO cx_writeback_role;


--
-- Name: COLUMN writeback_operation.row_version; Type: ACL; Schema: cx; Owner: postgres
--

GRANT UPDATE(row_version) ON TABLE cx.writeback_operation TO cx_writeback_role;


--
-- Name: TABLE emr_attachments; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT ON TABLE public.emr_attachments TO cx_runtime;


--
-- Name: TABLE emr_doctors; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,UPDATE ON TABLE public.emr_doctors TO cx_runtime;


--
-- Name: TABLE emr_encounter_assignments; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT ON TABLE public.emr_encounter_assignments TO cx_runtime;


--
-- Name: TABLE emr_encounters; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT ON TABLE public.emr_encounters TO cx_runtime;


--
-- Name: TABLE emr_extraction_links; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT ON TABLE public.emr_extraction_links TO cx_runtime;


--
-- Name: TABLE emr_note_versions; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT ON TABLE public.emr_note_versions TO cx_runtime;


--
-- Name: TABLE emr_notes; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,UPDATE ON TABLE public.emr_notes TO cx_runtime;


--
-- Name: TABLE emr_outbox_events; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,UPDATE ON TABLE public.emr_outbox_events TO cx_runtime;


--
-- Name: TABLE emr_patients; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT ON TABLE public.emr_patients TO cx_runtime;


--
-- Name: TABLE emr_processed_messages; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT ON TABLE public.emr_processed_messages TO cx_runtime;


--
-- Name: TABLE emr_security_events; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT ON TABLE public.emr_security_events TO cx_runtime;


--
-- Name: TABLE emr_sessions; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,UPDATE ON TABLE public.emr_sessions TO cx_runtime;


--
-- Name: TABLE emr_version_attachments; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT ON TABLE public.emr_version_attachments TO cx_runtime;


--
-- Name: TABLE extracted_investigations; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.extracted_investigations TO cx_runtime;


--
-- Name: TABLE extracted_medications; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.extracted_medications TO cx_runtime;


--
-- Name: TABLE extraction_runs; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,UPDATE ON TABLE public.extraction_runs TO cx_runtime;


--
-- Name: TABLE oov_quarantine_items; Type: ACL; Schema: public; Owner: cx_admin
--

GRANT SELECT,INSERT,UPDATE ON TABLE public.oov_quarantine_items TO cx_runtime;


--
-- Name: TABLE drug_alias; Type: ACL; Schema: terminology; Owner: postgres
--

GRANT SELECT ON TABLE terminology.drug_alias TO cx_worker_role;
GRANT SELECT ON TABLE terminology.drug_alias TO cx_api_role;
GRANT SELECT ON TABLE terminology.drug_alias TO cx_readonly_role;


--
-- Name: TABLE drug_master; Type: ACL; Schema: terminology; Owner: postgres
--

GRANT SELECT ON TABLE terminology.drug_master TO cx_worker_role;
GRANT SELECT ON TABLE terminology.drug_master TO cx_api_role;
GRANT SELECT ON TABLE terminology.drug_master TO cx_readonly_role;


--
-- Name: TABLE investigation_alias; Type: ACL; Schema: terminology; Owner: postgres
--

GRANT SELECT ON TABLE terminology.investigation_alias TO cx_worker_role;
GRANT SELECT ON TABLE terminology.investigation_alias TO cx_api_role;
GRANT SELECT ON TABLE terminology.investigation_alias TO cx_readonly_role;


--
-- Name: TABLE investigation_master; Type: ACL; Schema: terminology; Owner: postgres
--

GRANT SELECT ON TABLE terminology.investigation_master TO cx_worker_role;
GRANT SELECT ON TABLE terminology.investigation_master TO cx_api_role;
GRANT SELECT ON TABLE terminology.investigation_master TO cx_readonly_role;


--
-- Name: TABLE terminology_release; Type: ACL; Schema: terminology; Owner: postgres
--

GRANT SELECT ON TABLE terminology.terminology_release TO cx_worker_role;
GRANT SELECT ON TABLE terminology.terminology_release TO cx_api_role;
GRANT SELECT ON TABLE terminology.terminology_release TO cx_readonly_role;


--
-- PostgreSQL database dump complete
--

\unrestrict 0F8r5r5hHDOvotjACb8E4zLA16pIzN2a9UgIod3t1JRWrHkPv1AqDpCAfYPaa90

