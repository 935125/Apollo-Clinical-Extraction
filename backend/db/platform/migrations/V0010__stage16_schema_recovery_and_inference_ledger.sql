-- Stage 16 additive schema recovery, version tracking, and durable inference execution ledger.
-- Apply as schema owner (cx_admin / postgres); runtime identity (cx_runtime) never owns tables.
-- Uses search_path-aware unqualified identifiers (matching V0008/V0009) so isolated test schemas
-- and production public schema execute identically.

BEGIN;

CREATE TABLE IF NOT EXISTS platform_schema_migrations (
    version         text        PRIMARY KEY,
    description     text        NOT NULL,
    applied_at      timestamptz NOT NULL DEFAULT now()
);

-- 1. Recover missing extraction_runs columns
ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS validation_dimensions_json jsonb NULL;
ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS validation_audit_json jsonb NULL;

-- 2. Recover missing extracted_medications columns
ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS dose_unit text NULL;
ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS action text NULL;
ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS origin text NULL;
ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS provenance_json jsonb NULL;
ALTER TABLE extracted_medications ADD COLUMN IF NOT EXISTS normalization_json jsonb NULL;

-- 3. Recover missing extracted_investigations columns
ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS origin text NULL;
ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS provenance_json jsonb NULL;
ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS normalization_json jsonb NULL;
ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS clinical_category text NULL;
ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS method text NULL;
ALTER TABLE extracted_investigations ADD COLUMN IF NOT EXISTS result_value text NULL;

-- 4. Durable inference execution ledger (exactly-once-intent & post-inference persistence recovery)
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

-- 5. Preserve cx_admin ownership and least-privilege cx_runtime grants
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'cx_admin') AND current_schema() = 'public' THEN
        ALTER TABLE platform_schema_migrations OWNER TO cx_admin;
        ALTER TABLE inference_execution_ledger OWNER TO cx_admin;
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'cx_runtime') THEN
        EXECUTE format('GRANT USAGE ON SCHEMA %I TO cx_runtime', current_schema());
        GRANT SELECT ON platform_schema_migrations TO cx_runtime;
        GRANT SELECT, INSERT, UPDATE ON extraction_runs,
            extracted_medications,
            extracted_investigations,
            oov_quarantine_items,
            inference_execution_ledger TO cx_runtime;
        GRANT DELETE ON extracted_medications, extracted_investigations TO cx_runtime;
        REVOKE DELETE, TRUNCATE ON inference_execution_ledger, platform_schema_migrations FROM cx_runtime;
    END IF;
END $$;

INSERT INTO platform_schema_migrations (version, description)
VALUES ('V0010', 'Stage 16 schema recovery, validation audit persistence, and durable inference execution ledger')
ON CONFLICT (version) DO NOTHING;

COMMIT;
