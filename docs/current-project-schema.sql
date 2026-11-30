-- Apollo Clinical Extraction Platform: current application table schema
-- Generated 2026-11-30 from platform migrations V0002 through V0010.
-- Source-derived structural reference; the running database was not queried.
-- Includes table columns, types, nullability, defaults, primary/foreign keys,
-- CHECK/UNIQUE constraints, additive columns and indexes in migration order.
-- Later ALTER TABLE statements extend the earlier CREATE TABLE definitions.
-- This is documentation, not a replacement for the migration runner: role grants,
-- immutable-record triggers/functions and data backfills are in the source migrations.
-- Unqualified tables normally live in public (the configured search_path applies).
-- V0001's terminology.*, cx.* and audit.* are the earlier platform design;
-- backend/db/emr-simulator is a separate development fixture.
-- active_learning_feedback is migration-defined; the current feedback service
-- keeps feedback in memory and supports explicit file exports instead of inserting here.
-- extraction_runs.patient_id / encounter_id are nullable text with no foreign keys;
-- the current SaveAsync INSERT does not fill them. Portal identity is linked through
-- emr_extraction_links -> emr_note_versions -> emr_encounters -> emr_patients.
-- inference_execution_ledger identifiers are logical links, not foreign keys.
-- Attachments are stored in emr_attachments.content as PostgreSQL bytea (up to 20 MiB).
-- Structured metadata is stored as jsonb; note_embedding is a vector(64).


-- Source: backend/db/platform/migrations/V0002__extraction_runs_persistence.sql

CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE IF NOT EXISTS extraction_runs (
    extraction_id          uuid             PRIMARY KEY,
    correlation_id        text             NOT NULL,
    patient_id            text             NULL,
    encounter_id          text             NULL,
    note_text             text             NULL,
    char_length           integer          NOT NULL DEFAULT 0,
    schema_version        text             NOT NULL DEFAULT '1.0.0',
    extracted_at          timestamptz      NOT NULL DEFAULT now(),
    execution_duration_ms double precision NOT NULL DEFAULT 0,
    adapter_type          text             NOT NULL,
    model_deployment      text             NOT NULL,
    prompt_version        text             NOT NULL,
    prompt_tokens         integer          NULL,
    completion_tokens     integer          NULL,
    total_tokens          integer          NULL,
    estimated_cost_usd    double precision NULL,
    has_errors            boolean          NOT NULL DEFAULT false,
    error_count           integer          NOT NULL DEFAULT 0,
    warning_count         integer          NOT NULL DEFAULT 0,
    sections_json         jsonb            NOT NULL DEFAULT '[]'::jsonb
);

CREATE INDEX IF NOT EXISTS ix_extraction_runs_extracted_at
    ON extraction_runs (extracted_at DESC);

CREATE TABLE IF NOT EXISTS extracted_medications (
    medication_id         uuid             PRIMARY KEY,
    extraction_id         uuid             NOT NULL REFERENCES extraction_runs(extraction_id) ON DELETE CASCADE,
    name                  text             NOT NULL,
    strength              text             NULL,
    dose                  text             NULL,
    route                 text             NULL,
    frequency             text             NULL,
    duration              text             NULL,
    formulation           text             NULL,
    instructions          text             NULL,
    assertion_status      text             NOT NULL,
    evidence_quote        text             NOT NULL,
    evidence_verified     boolean          NOT NULL DEFAULT true,
    evidence_start        integer          NULL,
    evidence_end          integer          NULL,
    normalization_status  text             NOT NULL,
    matched_code          text             NULL,
    display_name          text             NULL,
    confidence            double precision NOT NULL DEFAULT 0,
    quality_flags_json    jsonb            NOT NULL DEFAULT '[]'::jsonb,
    findings_json         jsonb            NOT NULL DEFAULT '[]'::jsonb
);

CREATE INDEX IF NOT EXISTS ix_extracted_medications_extraction_id
    ON extracted_medications (extraction_id);

CREATE TABLE IF NOT EXISTS extracted_investigations (
    investigation_id      uuid             PRIMARY KEY,
    extraction_id         uuid             NOT NULL REFERENCES extraction_runs(extraction_id) ON DELETE CASCADE,
    name                  text             NOT NULL,
    timing                text             NULL,
    specimen              text             NULL,
    assertion_status      text             NOT NULL,
    status                text             NOT NULL DEFAULT 'preliminary',
    evidence_quote        text             NOT NULL,
    evidence_verified     boolean          NOT NULL DEFAULT true,
    evidence_start        integer          NULL,
    evidence_end          integer          NULL,
    normalization_status  text             NOT NULL,
    matched_code          text             NULL,
    display_name          text             NULL,
    confidence            double precision NOT NULL DEFAULT 0,
    quality_flags_json    jsonb            NOT NULL DEFAULT '[]'::jsonb,
    findings_json         jsonb            NOT NULL DEFAULT '[]'::jsonb
);

CREATE INDEX IF NOT EXISTS ix_extracted_investigations_extraction_id
    ON extracted_investigations (extraction_id);



-- Source: backend/db/platform/migrations/V0003__oov_quarantine_active_learning.sql

CREATE TABLE IF NOT EXISTS oov_quarantine_items (
    quarantine_id      uuid             PRIMARY KEY,
    extraction_id      uuid             NULL REFERENCES extraction_runs(extraction_id) ON DELETE CASCADE,
    category           text             NOT NULL,
    mention            text             NOT NULL,
    normalized_mention text             NOT NULL,
    confidence         double precision NOT NULL DEFAULT 0,
    reason             text             NOT NULL DEFAULT 'fail_closed_oov',
    start_char         integer          NULL,
    end_char           integer          NULL,
    scrubbed_context   text             NOT NULL,
    review_status      text             NOT NULL DEFAULT 'pending' CHECK (review_status IN ('pending', 'approved', 'rejected')),
    mapped_code        text             NULL,
    mapped_display     text             NULL,
    reviewer_notes     text             NULL,
    created_at         timestamptz      NOT NULL DEFAULT now(),
    reviewed_at        timestamptz      NULL
);

CREATE INDEX IF NOT EXISTS ix_oov_quarantine_items_status
    ON oov_quarantine_items (review_status, created_at DESC);



-- Source: backend/db/platform/migrations/V0004__semantic_vector_search_and_safety.sql

CREATE EXTENSION IF NOT EXISTS vector;

ALTER TABLE extraction_runs
    ADD COLUMN IF NOT EXISTS note_text TEXT NULL,
    ADD COLUMN IF NOT EXISTS note_embedding vector(64) NULL,
    ADD COLUMN IF NOT EXISTS safety_alerts_json JSONB NOT NULL DEFAULT '[]'::jsonb;

CREATE INDEX IF NOT EXISTS ix_extraction_runs_embedding_hnsw
    ON extraction_runs USING hnsw (note_embedding vector_cosine_ops);

CREATE TABLE IF NOT EXISTS active_learning_feedback (
    feedback_id        uuid        PRIMARY KEY,
    quarantine_id      uuid        NOT NULL REFERENCES oov_quarantine_items(quarantine_id) ON DELETE CASCADE,
    category           text        NOT NULL,
    mention            text        NOT NULL,
    normalized_mention text        NOT NULL,
    mapped_code        text        NOT NULL,
    mapped_display     text        NOT NULL,
    scrubbed_context   text        NOT NULL,
    prompt_exemplar    text        NOT NULL,
    created_at         timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_active_learning_feedback_created_at
    ON active_learning_feedback (created_at DESC);



-- Source: backend/db/platform/migrations/V0005__unified_text_pdf_extractions.sql

CREATE EXTENSION IF NOT EXISTS vector;

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS note_text text NULL;

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS source_type text NOT NULL DEFAULT 'text';

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS source_file_name text NULL;

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS saved_at timestamptz NULL;

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS safety_alerts_json jsonb NOT NULL DEFAULT '[]'::jsonb;

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS note_embedding vector(64) NULL;



-- Source: backend/db/platform/migrations/V0006__provider_provenance.sql

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS provider_metadata jsonb NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS dose_unit text NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS action text NULL;



-- Source: backend/db/platform/migrations/V0008__clinical_review_audit.sql

CREATE TABLE IF NOT EXISTS entity_review_audit (
    review_id uuid PRIMARY KEY,
    extraction_id uuid NOT NULL REFERENCES extraction_runs(extraction_id) ON DELETE CASCADE,
    entity_type text NOT NULL CHECK (entity_type IN ('MEDICATION', 'INVESTIGATION')),
    entity_index integer NOT NULL CHECK (entity_index >= 0),
    review_status text NOT NULL,
    original_json jsonb NOT NULL,
    corrected_json jsonb,
    evidence_json jsonb NOT NULL,
    review_action text NOT NULL,
    reviewer_identity text NOT NULL,
    auth_mode text NOT NULL,
    review_comment text,
    reviewed_at timestamptz NOT NULL DEFAULT now(),
    version_number integer NOT NULL CHECK (version_number > 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_entity_review_version
    ON entity_review_audit(extraction_id, entity_type, entity_index, version_number);



-- Source: backend/db/platform/migrations/V0009__doctor_emr.sql

CREATE TABLE IF NOT EXISTS emr_doctors (
  id uuid PRIMARY KEY, login text NOT NULL UNIQUE, display_name text NOT NULL,
  role text NOT NULL CHECK (role IN ('Doctor','ClinicalReviewer','Administrator')),
  password_hash text NOT NULL, failed_attempts int NOT NULL DEFAULT 0,
  locked_until timestamptz, enabled boolean NOT NULL DEFAULT true,
  created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS emr_sessions (
  id uuid PRIMARY KEY, doctor_id uuid NOT NULL REFERENCES emr_doctors,
  expires_at timestamptz NOT NULL, revoked_at timestamptz
);

CREATE INDEX IF NOT EXISTS ix_emr_sessions_expiry ON emr_sessions(expires_at);

CREATE TABLE IF NOT EXISTS emr_security_events (
  id uuid PRIMARY KEY, doctor_id uuid REFERENCES emr_doctors,
  event_type text NOT NULL, occurred_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS emr_patients (
  id uuid PRIMARY KEY, reference text NOT NULL UNIQUE,
  synthetic boolean NOT NULL CHECK (synthetic = true)
);

CREATE TABLE IF NOT EXISTS emr_encounters (
  id uuid PRIMARY KEY, reference text NOT NULL UNIQUE,
  patient_id uuid NOT NULL REFERENCES emr_patients,
  encounter_date timestamptz NOT NULL, context text NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS emr_encounter_assignments (
  encounter_id uuid NOT NULL REFERENCES emr_encounters,
  doctor_id uuid NOT NULL REFERENCES emr_doctors,
  PRIMARY KEY(encounter_id,doctor_id)
);

CREATE TABLE IF NOT EXISTS emr_notes (
  id uuid PRIMARY KEY, encounter_id uuid NOT NULL REFERENCES emr_encounters,
  author_id uuid NOT NULL REFERENCES emr_doctors,
  current_version int NOT NULL CHECK(current_version > 0),
  status text NOT NULL CHECK(status IN ('Draft','Signed')),
  draft_text text NOT NULL CHECK(length(draft_text) BETWEEN 1 AND 65536),
  created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS emr_note_versions (
  note_id uuid NOT NULL REFERENCES emr_notes, version int NOT NULL CHECK(version > 0),
  author_id uuid NOT NULL REFERENCES emr_doctors,
  encounter_id uuid NOT NULL REFERENCES emr_encounters,
  source_text text NOT NULL CHECK(length(source_text) BETWEEN 1 AND 65536),
  source_hash text NOT NULL CHECK(length(source_hash)=64),
  signed_at timestamptz, created_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY(note_id,version)
);

CREATE TABLE IF NOT EXISTS emr_attachments (
  id uuid PRIMARY KEY, note_id uuid NOT NULL REFERENCES emr_notes,
  file_name text NOT NULL, content bytea NOT NULL CHECK(octet_length(content) <= 20971520),
  content_hash text NOT NULL, created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS emr_version_attachments (
  note_id uuid NOT NULL, version int NOT NULL, attachment_id uuid NOT NULL REFERENCES emr_attachments,
  FOREIGN KEY(note_id,version) REFERENCES emr_note_versions,
  PRIMARY KEY(note_id,version,attachment_id)
);

CREATE TABLE IF NOT EXISTS emr_outbox_events (
  event_id uuid PRIMARY KEY, event_type text NOT NULL CHECK(event_type='ClinicalNoteSigned'),
  schema_version int NOT NULL CHECK(schema_version=1),
  note_id uuid NOT NULL, note_version int NOT NULL,
  correlation_id uuid NOT NULL UNIQUE, occurred_at timestamptz NOT NULL DEFAULT now(),
  publication_status text NOT NULL DEFAULT 'Pending Publication' CHECK(publication_status IN ('Pending Publication','Publishing','Published','Failed')),
  attempt_count int NOT NULL DEFAULT 0, next_retry_at timestamptz NOT NULL DEFAULT now(),
  lease_id uuid, lease_until timestamptz, last_error text, published_at timestamptz,
  processing_status text NOT NULL DEFAULT 'Pending Publication' CHECK(processing_status IN ('Pending Publication','Queued','Processing','Needs Review','Completed','Failed')),
  processing_attempts int NOT NULL DEFAULT 0, processing_error text,
  FOREIGN KEY(note_id,note_version) REFERENCES emr_note_versions,
  UNIQUE(note_id,note_version)
);

CREATE INDEX IF NOT EXISTS ix_emr_outbox_pending ON emr_outbox_events(next_retry_at) WHERE published_at IS NULL;

CREATE TABLE IF NOT EXISTS emr_processed_messages (
  event_id uuid PRIMARY KEY REFERENCES emr_outbox_events,
  completed_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS emr_extraction_links (
  note_id uuid NOT NULL, note_version int NOT NULL,
  event_id uuid NOT NULL UNIQUE REFERENCES emr_outbox_events,
  extraction_id uuid NOT NULL UNIQUE REFERENCES extraction_runs,
  created_at timestamptz NOT NULL DEFAULT now(),
  FOREIGN KEY(note_id,note_version) REFERENCES emr_note_versions,
  PRIMARY KEY(note_id,note_version)
);



-- Source: backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql

CREATE TABLE IF NOT EXISTS platform_schema_migrations (
    version         text        PRIMARY KEY,
    description     text        NOT NULL,
    applied_at      timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS validation_dimensions_json jsonb NULL;

ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS validation_audit_json jsonb NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS dose_unit text NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS action text NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS origin text NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS provenance_json jsonb NULL;

ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS normalization_json jsonb NULL;

ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS origin text NULL;

ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS provenance_json jsonb NULL;

ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS normalization_json jsonb NULL;

ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS clinical_category text NULL;

ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS method text NULL;

ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS result_value text NULL;

CREATE TABLE IF NOT EXISTS inference_execution_ledger (
    execution_key               text        PRIMARY KEY,
    extraction_id               uuid        NOT NULL,
    event_id                    uuid        NULL,
    note_id                     uuid        NULL,
    note_version                integer     NULL,
    correlation_id              text        NOT NULL,
    source_hash                 text        NOT NULL CHECK (length(source_hash) = 64),
    requested_provider          text        NOT NULL,
    executed_provider           text        NULL,
    model_deployment            text        NULL,
    prompt_version              text        NOT NULL,
    validator_version           text        NOT NULL,
    lifecycle_state             text        NOT NULL CHECK (lifecycle_state IN (
        'RECEIVED',
        'PREFLIGHT_VALIDATED',
        'INFERENCE_RESERVED',
        'INFERENCE_IN_FLIGHT',
        'RESPONSE_RECEIVED',
        'VALIDATED',
        'PERSISTED',
        'COMPLETED',
        'VALIDATION_REJECTED',
        'SAFE_QUARANTINED',
        'RETRYABLE_PRE_INFERENCE_FAILURE',
        'PERSISTENCE_RECOVERY_REQUIRED',
        'INFERENCE_OUTCOME_UNKNOWN',
        'MANUAL_RECONCILIATION_REQUIRED',
        'BLOCKED_SCHEMA_INCOMPATIBLE',
        'BLOCKED_BUDGET_EXCEEDED'
    )),
    provider_calls_requested    integer     NOT NULL DEFAULT 0 CHECK (provider_calls_requested >= 0),
    provider_calls_completed    integer     NOT NULL DEFAULT 0 CHECK (provider_calls_completed >= 0),
    prompt_tokens               integer     NULL,
    completion_tokens           integer     NULL,
    total_tokens                integer     NULL,
    last_error_code             text        NULL,
    encrypted_candidate_payload bytea       NULL,
    lease_owner                 text        NULL,
    lease_until                 timestamptz NULL,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    updated_at                  timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_inference_ledger_event_id
    ON inference_execution_ledger (event_id)
    WHERE event_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_inference_ledger_extraction_id
    ON inference_execution_ledger (extraction_id);

