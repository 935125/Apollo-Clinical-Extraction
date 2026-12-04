-- Additive migration: allow compact-json and audit-json in clinical_export_audit while preserving existing rows.
BEGIN;
ALTER TABLE clinical_export_audit DROP CONSTRAINT IF EXISTS clinical_export_audit_format_check;
ALTER TABLE clinical_export_audit ADD CONSTRAINT clinical_export_audit_format_check
    CHECK (format IN ('json','compact-json','audit-json','fhir','csv'));
INSERT INTO platform_schema_migrations(version,description)
VALUES('V0013','Support compact-json and audit-json export audit formats') ON CONFLICT(version) DO NOTHING;
COMMIT;
