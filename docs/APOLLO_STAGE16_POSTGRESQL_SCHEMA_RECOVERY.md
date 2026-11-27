# APOLLO STAGE 16 — POSTGRESQL SCHEMA RECOVERY & FAIL-CLOSED STORAGE DIAGNOSTICS

## 1. Root Cause of the Pre-Stage-16 PostgreSQL Incident

In `appsettings.json` and `appsettings.Development.json`, `Persistence:AutoMigrate` is set to `false` so runtime `cx_runtime` database connections never execute DDL. Over prior stages, `SqlExtractionRepository.SchemaDdl` ([SqlExtractionRepository.cs](file:///d:/AI%20Extraction/backend/Storage/SqlExtractionRepository.cs)) gained new columns (`validation_dimensions_json`, `dose_unit`, `action`, `origin`, `provenance_json`, `normalization_json`, `clinical_category`, `result_value`) without a corresponding versioned SQL migration applied to the live `cx_platform` database.

This caused two compounding failures in `cx_platform`:
1. **Post-inference write crash (`42703` -> `503 PERSISTENCE_FAILED`):** When note `v41` (`event_id = d05e0f2d-9a6f-478a-a0a4-c7441df46c38`) completed Microsoft Foundry GPT-6.1 Sol inference and `MapResilient`, `INSERT INTO extracted_medications` failed with PostgreSQL `42703: column "origin" of relation "extracted_medications" does not exist`.
2. **Silent `null` historical reads:** `SqlExtractionRepository.GetExtractionAsync` and `ListExtractionsAsync` caught all exceptions and returned `null` / `[]`, causing valid persisted runs (`P100234` `v21`, `v27`, `v31`, `v33`) to appear blank or missing in the queue detail API despite all rows remaining intact in PostgreSQL!

---

## 2. Pre-Migration Backup & Zero-Data-Loss Verification

Before touching `cx_platform`, a full custom-format backup and DDL snapshot were created:
- **Backup file:** `backend/tools/backups/cx_platform_pre_stage16_20261127.dump` (`250,121` bytes, `SHA-256 = 24D97568A73E91D9668DE8357B0EE74B01F16202A2297659A341D0932EF91EC8`)
- **Pre-migration schema DDL:** [cx_platform_schema_pre_stage16.sql](file:///d:/AI%20Extraction/docs/stage16-evidence/cx_platform_schema_pre_stage16.sql)

### Forward-Only Idempotent Migration (`V0010`)
Authored [V0010__stage16_schema_recovery_and_inference_ledger.sql](file:///d:/AI%20Extraction/backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql) and wired into [EmrAdmin.cs](file:///d:/AI%20Extraction/backend/Emr/EmrAdmin.cs) + [Apollo.Backend.csproj](file:///d:/AI%20Extraction/backend/Apollo.Backend.csproj):
- Creates `platform_schema_migrations` tracking table and records `V0010`.
- Adds missing nullable/defaulted columns idempotently (`IF NOT EXISTS`):
  - `extraction_runs`: `validation_dimensions_json`, `validation_audit_json`
  - `extracted_medications`: `dose_unit`, `action`, `origin` (`DEFAULT 'LLM_EXTRACTED'`), `provenance_json`, `normalization_json`
  - `extracted_investigations`: `clinical_category`, `method`, `result_value`, `origin` (`DEFAULT 'LLM_EXTRACTED'`), `provenance_json`, `normalization_json`
- Creates `inference_execution_ledger` with indexes on `(status, lease_expires_at)` and `(correlation_id)` for exactly-once-intent paid inference staging.
- Preserves `cx_admin` ownership and grants strictly scoped `SELECT, INSERT, UPDATE` (`USAGE, SELECT` on sequences; no `DROP`/`TRUNCATE`) to `cx_runtime`.

### Pre- vs Post-Migration Row Count Integrity (`cx_platform`)

| Table | Pre-Migration Rows | Post-`V0010` Rows | Rows Deleted / Overwritten |
| :--- | ---: | ---: | ---: |
| `extraction_runs` | `72` | `72` | `0` |
| `extracted_medications` | `173` | `173` | `0` |
| `extracted_investigations` | `206` | `206` | `0` |
| `oov_quarantine_items` | `121` | `121` | `0` |
| `emr_notes` | `4` | `4` | `0` |
| `emr_note_versions` | `79` | `79` | `0` |
| `emr_outbox_events` | `35` | `35` | `0` |
| `emr_extraction_links` | `26` | `26` | `0` |

---

## 3. Fail-Closed Schema Preflight & Elimination of Silent `null` Reads

1. **Schema Compatibility Preflight (`VerifySchemaCompatibilityAsync`):**
   - Implemented in [SqlExtractionRepository.cs](file:///d:/AI%20Extraction/backend/Storage/SqlExtractionRepository.cs) using `information_schema.columns` scoped to `table_schema = current_schema()`.
   - Verifies all required columns across `extraction_runs`, `extracted_medications`, `extracted_investigations`, `oov_quarantine_items`, and `inference_execution_ledger`.
   - Wired into `PostgresReadinessHealthCheck` ([OpenApiEndpoints.cs](file:///d:/AI%20Extraction/backend/Configuration/OpenApiEndpoints.cs)) so `/health/ready` and `/health/db` immediately fail closed with `STORAGE_SCHEMA_INCOMPATIBLE` when any migration is missing.
   - Called at the top of `ExtractionWorkflow` **before** invoking Microsoft Foundry (`0` paid calls when schema is incompatible).
2. **Typed Storage Exceptions Instead of Silent `null`:**
   - Removed the catch-all `return null` / `return []` handlers in `GetExtractionAsync` and `ListExtractionsAsync`.
   - PostgreSQL `42703` (`undefined_column`) and `42P01` (`undefined_table`) now throw `StorageSchemaIncompatibleException` (`503 STORAGE_SCHEMA_INCOMPATIBLE`), and connection failures throw `StorageUnavailableException` (`503 STORAGE_UNAVAILABLE`), mapped cleanly in [EmrEndpoints.cs](file:///d:/AI%20Extraction/backend/Emr/EmrEndpoints.cs).
   - Genuine missing IDs continue to return `null` (`404`).
   - Verified end-to-end in `Gate42_DatabaseSchemaIncompatibility_BlocksBeforeFoundryCall_NeverReturnsSilentNull_AndRecoversAfterMigration` ([Stage16AdversarialAndResilienceTests.cs](file:///d:/AI%20Extraction/backend/tests/Stage16AdversarialAndResilienceTests.cs)).
