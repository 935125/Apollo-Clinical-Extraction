-- Stage 18: additive, transactionally stored, versioned recommendation bundles.
-- NULL means the historical extraction did not support these categories; [] means processed and empty.
-- Parent extraction_id and provider_metadata.sourceIdentity preserve the canonical patient/encounter/source binding.
BEGIN;
ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS recommendations_json jsonb NULL;
ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS recommendation_coverage_json jsonb NULL;
COMMENT ON COLUMN extraction_runs.recommendations_json IS 'v2 followUps, careAdvice and otherRecommendations with evidence, UTF-16 source offsets and verification states; NULL for legacy runs';
COMMENT ON COLUMN extraction_runs.recommendation_coverage_json IS 'Versioned source-to-output coverage audit, unresolved actions and rejected candidate diagnostics';
CREATE TABLE IF NOT EXISTS platform_schema_migrations (
    version text PRIMARY KEY, description text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now()
);
INSERT INTO platform_schema_migrations(version,description)
VALUES('V0011','Stage 18 complete clinical recommendation categories and coverage audit')
ON CONFLICT(version) DO NOTHING;
COMMIT;
