-- Additive only. Do not backfill snapshots from enriched DTOs or declare legacy categories empty.
BEGIN;
ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS export_snapshot_json jsonb NULL;
COMMENT ON COLUMN extraction_runs.export_snapshot_json IS 'Exact immutable extraction response saved in the parent transaction from Stage 19 onward; NULL for legacy relational records';
CREATE TABLE IF NOT EXISTS clinical_export_audit (
    export_id uuid PRIMARY KEY,
    extraction_id uuid NOT NULL REFERENCES extraction_runs(extraction_id),
    subject_id uuid NOT NULL,
    format text NOT NULL CHECK (format IN ('json','fhir','csv')),
    exported_at timestamptz NOT NULL,
    source_hash text NOT NULL,
    verification_status text NOT NULL,
    byte_count integer NOT NULL CHECK (byte_count >= 0),
    payload_sha256 text NOT NULL
);
COMMENT ON TABLE clinical_export_audit IS 'Successful generation metadata only, never exported payloads, patient names, UHIDs or evidence';
-- Follow the existing platform schema-owner/runtime split. Audit writes are append-only for cx_runtime.
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname='cx_admin') AND current_schema()='public' THEN
        ALTER TABLE clinical_export_audit OWNER TO cx_admin;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname='cx_runtime') THEN
        EXECUTE format('GRANT USAGE ON SCHEMA %I TO cx_runtime',current_schema());
        GRANT INSERT ON clinical_export_audit TO cx_runtime;
        REVOKE UPDATE,DELETE,TRUNCATE ON clinical_export_audit FROM cx_runtime;
    END IF;
END $$;
INSERT INTO platform_schema_migrations(version,description)
VALUES('V0012','Stage 19 immutable export snapshots and payload-free export audit') ON CONFLICT(version) DO NOTHING;
COMMIT;
