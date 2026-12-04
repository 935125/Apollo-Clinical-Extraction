-- PROPOSAL ONLY. NOT EMBEDDED IN APPLICATION MIGRATIONS. DBA approval required.
-- Preflight dependencies/triggers, backup/restore, installed column type, lock budget and consumer usage first.
BEGIN;
SET LOCAL lock_timeout='2s';
SET LOCAL statement_timeout='15s';
DO $$ BEGIN
    IF to_regclass('ehis.opemrnotes_nlp') IS NULL THEN RAISE EXCEPTION 'Approved source table is missing'; END IF;
    IF EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='ehis' AND table_name='opemrnotes_nlp' AND column_name='extraction_json' AND udt_name<>'jsonb')
        THEN RAISE EXCEPTION 'Existing extraction_json has an incompatible type'; END IF;
END $$;
ALTER TABLE ehis.opemrnotes_nlp ADD COLUMN IF NOT EXISTS extraction_json jsonb NULL;
-- No message/updateddate edits. No procedure changes, ownership changes, grants or PUBLIC EXECUTE changes.
COMMIT;
-- Rollback is not automatic DROP COLUMN: preserve JSON/history, restore from approved backup, and obtain DBA approval.
