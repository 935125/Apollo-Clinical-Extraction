// PostgreSQL + pgvector implementation of IExtractionRepository managing extraction runs,
// medications, investigations, OOV quarantine items, clinician entity review audits, and immutable export snapshots.
using System.Data;
using System.Text.Json;
using Apollo.Backend.Models;
using Apollo.Backend.Nlp;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Storage;

// Durable SQL storage backend for clinical extraction runs, vector similarity search, and review workflows.
public class SqlExtractionRepository : IExtractionRepository
{
    private readonly string? _connectionString;
    private readonly ILogger<SqlExtractionRepository> _logger;
    private readonly bool _autoInitializeSchema;
    private volatile bool _schemaInitialized;

    // Idempotent DDL used in test fixtures or when AutoMigrate/autoInitializeSchema is explicitly enabled.
    public const string SchemaDdl = """
        CREATE EXTENSION IF NOT EXISTS vector;

        CREATE TABLE IF NOT EXISTS extraction_runs (
            extraction_id          uuid             PRIMARY KEY,
            correlation_id        text             NOT NULL,
            patient_id            text             NULL,
            encounter_id          text             NULL,
            note_text             text             NULL,
            source_type           text             NOT NULL DEFAULT 'text',
            source_file_name      text             NULL,
            saved_at              timestamptz      NULL,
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
            sections_json         jsonb            NOT NULL DEFAULT '[]'::jsonb,
            safety_alerts_json    jsonb            NOT NULL DEFAULT '[]'::jsonb,
            note_embedding        vector(64)       NULL
        );

        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS note_text text NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS source_type text NOT NULL DEFAULT 'text';
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS source_file_name text NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS saved_at timestamptz NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS safety_alerts_json jsonb NOT NULL DEFAULT '[]'::jsonb;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS note_embedding vector(64) NULL;

        CREATE INDEX IF NOT EXISTS ix_extraction_runs_extracted_at
            ON extraction_runs (extracted_at DESC);

        CREATE INDEX IF NOT EXISTS ix_extraction_runs_embedding_hnsw
            ON extraction_runs USING hnsw (note_embedding vector_cosine_ops);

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

        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS provider_metadata jsonb NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS validation_dimensions_json jsonb NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS validation_audit_json jsonb NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS recommendations_json jsonb NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS recommendation_coverage_json jsonb NULL;
        ALTER TABLE extraction_runs ADD COLUMN IF NOT EXISTS export_snapshot_json jsonb NULL;
        CREATE TABLE IF NOT EXISTS clinical_export_audit (
            export_id uuid PRIMARY KEY, extraction_id uuid NOT NULL REFERENCES extraction_runs(extraction_id),
            subject_id uuid NOT NULL, format text NOT NULL CHECK (format IN ('json','compact-json','audit-json','fhir','csv')),
            exported_at timestamptz NOT NULL, source_hash text NOT NULL, verification_status text NOT NULL,
            byte_count integer NOT NULL, payload_sha256 text NOT NULL
        );
        ALTER TABLE clinical_export_audit DROP CONSTRAINT IF EXISTS clinical_export_audit_format_check;
        ALTER TABLE clinical_export_audit ADD CONSTRAINT clinical_export_audit_format_check
            CHECK (format IN ('json','compact-json','audit-json','fhir','csv'));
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

        CREATE TABLE IF NOT EXISTS platform_schema_migrations (
            version         text        PRIMARY KEY,
            description     text        NOT NULL,
            applied_at      timestamptz NOT NULL DEFAULT now()
        );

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
            lifecycle_state             text        NOT NULL,
            provider_calls_requested    integer     NOT NULL DEFAULT 0,
            provider_calls_completed    integer     NOT NULL DEFAULT 0,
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

        CREATE INDEX IF NOT EXISTS ix_oov_quarantine_items_status
            ON oov_quarantine_items (review_status, created_at DESC);

        CREATE TABLE IF NOT EXISTS entity_review_audit (
            review_id           uuid        PRIMARY KEY,
            extraction_id       uuid        NOT NULL REFERENCES extraction_runs(extraction_id) ON DELETE CASCADE,
            entity_type         text        NOT NULL,
            entity_index        integer     NOT NULL,
            review_status       text        NOT NULL,
            original_json       jsonb       NOT NULL,
            corrected_json      jsonb       NULL,
            evidence_json       jsonb       NOT NULL,
            review_action       text        NOT NULL,
            reviewer_identity   text        NOT NULL,
            auth_mode           text        NOT NULL,
            review_comment      text        NULL,
            reviewed_at         timestamptz NOT NULL DEFAULT now(),
            version_number      integer     NOT NULL DEFAULT 1
        );

        CREATE UNIQUE INDEX IF NOT EXISTS ux_entity_review_version
            ON entity_review_audit (extraction_id, entity_type, entity_index, version_number);

        CREATE INDEX IF NOT EXISTS ix_entity_review_audit_extraction_id
            ON entity_review_audit (extraction_id, entity_type, entity_index, version_number ASC);
        """;

    // Normalizes the connection string through PostgresConnectionPolicy to enforce TLS and timeout constraints.
    public SqlExtractionRepository(string? connectionString, ILogger<SqlExtractionRepository> logger, bool autoInitializeSchema = true)
    {
        _connectionString = string.IsNullOrWhiteSpace(connectionString) ? null : Configuration.PostgresConnectionPolicy.Normalize(connectionString);
        _logger = logger;
        _autoInitializeSchema = autoInitializeSchema;
    }

    private volatile bool _schemaCompatibilityVerified;

    public bool IsSqlConfigured => _connectionString != null;
    public string? ConnectionString => _connectionString;

    // Verifies that all 17 required migration columns exist across extraction_runs, extracted_medications,
    // and extracted_investigations; caches success per instance and throws 503 StorageSchemaIncompatibleException otherwise.
    public async Task VerifySchemaCompatibilityAsync(CancellationToken ct = default)
    {
        if (_connectionString == null || _schemaCompatibilityVerified)
            return;

        await EnsureSchemaAsync(ct);

        try
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("""
                SELECT COUNT(*)::int
                FROM information_schema.columns
                WHERE table_schema = current_schema()
                  AND (
                    (table_name = 'extraction_runs' AND column_name IN ('provider_metadata', 'validation_dimensions_json', 'validation_audit_json', 'recommendations_json', 'recommendation_coverage_json', 'export_snapshot_json'))
                    OR (table_name = 'extracted_medications' AND column_name IN ('dose_unit', 'action', 'origin', 'provenance_json', 'normalization_json'))
                    OR (table_name = 'extracted_investigations' AND column_name IN ('origin', 'provenance_json', 'normalization_json', 'clinical_category', 'method', 'result_value'))
                  );
                """, conn);
            int present = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            const int expected = 17;
            if (present < expected)
            {
                throw new StorageSchemaIncompatibleException($"{present}/{expected} required persistence columns present in current schema.");
            }
            _schemaCompatibilityVerified = true;
        }
        catch (StorageSchemaIncompatibleException)
        {
            throw;
        }
        catch (PostgresException pgEx) when (pgEx.SqlState is "42P01" or "42703")
        {
            throw new StorageSchemaIncompatibleException($"Schema metadata check failed ({pgEx.SqlState}).");
        }
        catch (NpgsqlException)
        {
            throw new StorageUnavailableException();
        }
    }

    // Executes SchemaDdl once when auto-initialization is enabled; no-op in production where migrations are applied explicitly.
    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        if (_connectionString == null || _schemaInitialized || !_autoInitializeSchema)
            return;

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(SchemaDdl, conn);
        await cmd.ExecuteNonQueryAsync(ct);
        _schemaInitialized = true;
    }

    // Atomically persists an extraction run, its export snapshot, extracted medications/investigations,
    // and optional OOV quarantine records within a single ReadCommitted PostgreSQL transaction.
    public async Task SaveExtractionAsync(string runId, ClinicalExtractionResponse response, CancellationToken ct = default, IReadOnlyList<QuarantineItemDto>? quarantineItems = null)
    {
        if (_connectionString == null)
            throw new InvalidOperationException("PostgreSQL is not configured; extraction was not saved.");

        try
        {
            await EnsureSchemaAsync(ct);

            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            Guid extractionUuid = TryParseOrDeterministicGuid(response.ExtractionId);
            DateTimeOffset extractedAt = DateTimeOffset.TryParse(response.ExtractedAt, out var dt)
                ? dt.ToUniversalTime()
                : DateTimeOffset.UtcNow;

            const string insertRunSql = """
                INSERT INTO extraction_runs (
                    extraction_id, correlation_id, note_text, source_type, source_file_name, saved_at,
                    char_length, schema_version,
                    extracted_at, execution_duration_ms, adapter_type, model_deployment,
                    prompt_version, prompt_tokens, completion_tokens, total_tokens,
                    estimated_cost_usd, has_errors, error_count, warning_count, sections_json,
                    safety_alerts_json, note_embedding, provider_metadata,
                    validation_dimensions_json, validation_audit_json, recommendations_json, recommendation_coverage_json
                ) VALUES (
                    @extraction_id, @correlation_id, @note_text, @source_type, @source_file_name, @saved_at,
                    @char_length, @schema_version,
                    @extracted_at, @execution_duration_ms, @adapter_type, @model_deployment,
                    @prompt_version, @prompt_tokens, @completion_tokens, @total_tokens,
                    @estimated_cost_usd, @has_errors, @error_count, @warning_count, @sections_json,
                    @safety_alerts_json, @note_embedding::vector, @provider_metadata,
                    @validation_dimensions_json, @validation_audit_json, @recommendations_json, @recommendation_coverage_json
                )
                ;
                """;

            await using (var runCmd = new NpgsqlCommand(insertRunSql, conn, tx))
            {
                runCmd.Parameters.AddWithValue("extraction_id", extractionUuid);
                runCmd.Parameters.AddWithValue("correlation_id", response.CorrelationId);
                runCmd.Parameters.AddWithValue("note_text", (object?)response.NoteText ?? DBNull.Value);
                runCmd.Parameters.AddWithValue("source_type", response.InputType);
                runCmd.Parameters.AddWithValue("source_file_name", (object?)response.SourceFileName ?? DBNull.Value);
                runCmd.Parameters.AddWithValue("saved_at", DateTimeOffset.UtcNow);
                runCmd.Parameters.AddWithValue("char_length", response.Preprocessed.CharLength);
                runCmd.Parameters.AddWithValue("schema_version", response.SchemaVersion);
                runCmd.Parameters.AddWithValue("extracted_at", extractedAt);
                runCmd.Parameters.AddWithValue("execution_duration_ms", response.ExecutionDurationMs);
                runCmd.Parameters.AddWithValue("adapter_type", response.ModelMetadata.AdapterType);
                runCmd.Parameters.AddWithValue("model_deployment", response.ModelMetadata.ModelDeployment);
                runCmd.Parameters.AddWithValue("prompt_version", response.ModelMetadata.PromptVersion);
                runCmd.Parameters.AddWithValue("prompt_tokens", (object?)response.ModelMetadata.PromptTokens ?? DBNull.Value);
                runCmd.Parameters.AddWithValue("completion_tokens", (object?)response.ModelMetadata.CompletionTokens ?? DBNull.Value);
                runCmd.Parameters.AddWithValue("total_tokens", (object?)response.ModelMetadata.TotalTokens ?? DBNull.Value);
                runCmd.Parameters.AddWithValue("estimated_cost_usd", (object?)response.ModelMetadata.EstimatedCostUsd ?? DBNull.Value);
                runCmd.Parameters.AddWithValue("has_errors", response.ValidationSummary.HasErrors);
                runCmd.Parameters.AddWithValue("error_count", response.ValidationSummary.ErrorCount);
                runCmd.Parameters.AddWithValue("warning_count", response.ValidationSummary.WarningCount);
                runCmd.Parameters.Add(new NpgsqlParameter("sections_json", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(response.Preprocessed.Sections)
                });
                runCmd.Parameters.Add(new NpgsqlParameter("safety_alerts_json", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(response.SafetyAlerts ?? [])
                });
                runCmd.Parameters.AddWithValue("note_embedding", response.Embedding is { Length: > 0 }
                    ? $"[{string.Join(',', response.Embedding.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))}]"
                    : (object)DBNull.Value);

                runCmd.Parameters.Add(new NpgsqlParameter("provider_metadata", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(response.ModelMetadata) });
                // Enforce all-or-nothing recommendation bundle persistence so partial recommendation contracts are rejected.
                if ((response.FollowUps != null || response.CareAdvice != null || response.OtherRecommendations != null)
                    && (response.FollowUps == null || response.CareAdvice == null || response.OtherRecommendations == null))
                    throw new InvalidOperationException("Incomplete recommendation contract cannot be persisted.");
                var recommendations = response.FollowUps == null ? null
                    : new RecommendationBundleDto(response.FollowUps, response.CareAdvice!, response.OtherRecommendations!);
                runCmd.Parameters.Add(new NpgsqlParameter("recommendations_json", NpgsqlDbType.Jsonb) {
                    Value = recommendations == null ? DBNull.Value : JsonSerializer.Serialize(recommendations, JsonSerializerOptions.Web) });
                runCmd.Parameters.Add(new NpgsqlParameter("recommendation_coverage_json", NpgsqlDbType.Jsonb) {
                    Value = response.RecommendationCoverage == null ? DBNull.Value : JsonSerializer.Serialize(response.RecommendationCoverage, JsonSerializerOptions.Web) });
                runCmd.Parameters.Add(new NpgsqlParameter("validation_dimensions_json", NpgsqlDbType.Jsonb)
                {
                    Value = response.ValidationSummary.Dimensions == null ? DBNull.Value : JsonSerializer.Serialize(response.ValidationSummary.Dimensions)
                });
                runCmd.Parameters.Add(new NpgsqlParameter("validation_audit_json", NpgsqlDbType.Jsonb)
                {
                    Value = response.ValidationSummary.Audit == null ? DBNull.Value : JsonSerializer.Serialize(response.ValidationSummary.Audit)
                });
                await runCmd.ExecuteNonQueryAsync(ct);
            }

            // Persist the complete serialized ClinicalExtractionResponse snapshot for lossless downstream exports.
            await using (var snapshotCmd = new NpgsqlCommand("UPDATE extraction_runs SET export_snapshot_json=@snapshot WHERE extraction_id=@id", conn, tx))
            {
                snapshotCmd.Parameters.AddWithValue("id", extractionUuid);
                snapshotCmd.Parameters.Add(new NpgsqlParameter("snapshot", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(response with { Saved = true }, JsonSerializerOptions.Web) });
                await snapshotCmd.ExecuteNonQueryAsync(ct);
            }

            // Extraction candidates are immutable. Duplicate IDs fail at the parent
            // INSERT before any child or audit rows can change.

            const string insertMedSql = """
                INSERT INTO extracted_medications (
                    medication_id, extraction_id, name, strength, dose, route,
                    frequency, duration, formulation, instructions, assertion_status,
                    evidence_quote, evidence_verified, evidence_start, evidence_end,
                    normalization_status, matched_code, display_name, confidence,
                    quality_flags_json, findings_json, dose_unit, action, origin, provenance_json, normalization_json
                ) VALUES (
                    @medication_id, @extraction_id, @name, @strength, @dose, @route,
                    @frequency, @duration, @formulation, @instructions, @assertion_status,
                    @evidence_quote, @evidence_verified, @evidence_start, @evidence_end,
                    @normalization_status, @matched_code, @display_name, @confidence,
                    @quality_flags_json, @findings_json, @dose_unit, @action, @origin, @provenance_json, @normalization_json
                );
                """;

            foreach (var med in response.Medications)
            {
                await using var medCmd = new NpgsqlCommand(insertMedSql, conn, tx);
                medCmd.Parameters.AddWithValue("medication_id", Guid.NewGuid());
                medCmd.Parameters.AddWithValue("extraction_id", extractionUuid);
                medCmd.Parameters.AddWithValue("name", med.Name);
                medCmd.Parameters.AddWithValue("strength", (object?)med.Strength ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("dose", (object?)med.Dose ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("route", (object?)med.Route ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("frequency", (object?)med.Frequency ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("duration", (object?)med.Duration ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("formulation", (object?)med.Formulation ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("instructions", (object?)med.Instructions ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("assertion_status", med.AssertionStatus);
                medCmd.Parameters.AddWithValue("evidence_quote", med.Evidence.Quote);
                medCmd.Parameters.AddWithValue("evidence_verified", med.Evidence.Verified);
                medCmd.Parameters.AddWithValue("evidence_start", (object?)med.Evidence.Start ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("evidence_end", (object?)med.Evidence.End ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("normalization_status", med.Normalization.Status);
                medCmd.Parameters.AddWithValue("matched_code", (object?)med.Normalization.MatchedCode ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("display_name", (object?)med.Normalization.DisplayName ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("confidence", med.Normalization.Confidence);
                medCmd.Parameters.Add(new NpgsqlParameter("quality_flags_json", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(med.QualityFlags)
                });
                medCmd.Parameters.Add(new NpgsqlParameter("findings_json", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(med.Findings)
                });

                medCmd.Parameters.AddWithValue("dose_unit", (object?)med.DoseUnit ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("action", (object?)med.Action ?? DBNull.Value);
                medCmd.Parameters.AddWithValue("origin", med.Origin);
                medCmd.Parameters.Add(new NpgsqlParameter("provenance_json", NpgsqlDbType.Jsonb) { Value = med.Provenance == null ? DBNull.Value : JsonSerializer.Serialize(med.Provenance) });
                medCmd.Parameters.Add(new NpgsqlParameter("normalization_json", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(med.Normalization) });
                await medCmd.ExecuteNonQueryAsync(ct);
            }

            const string insertInvSql = """
                INSERT INTO extracted_investigations (
                    investigation_id, extraction_id, name, timing, specimen,
                    assertion_status, status, evidence_quote, evidence_verified,
                    evidence_start, evidence_end, normalization_status, matched_code,
                    display_name, confidence, quality_flags_json, findings_json, origin, provenance_json, normalization_json, clinical_category, method, result_value
                ) VALUES (
                    @investigation_id, @extraction_id, @name, @timing, @specimen,
                    @assertion_status, @status, @evidence_quote, @evidence_verified,
                    @evidence_start, @evidence_end, @normalization_status, @matched_code,
                    @display_name, @confidence, @quality_flags_json, @findings_json, @origin, @provenance_json, @normalization_json, @clinical_category, @method, @result_value
                );
                """;

            foreach (var inv in response.Investigations)
            {
                await using var invCmd = new NpgsqlCommand(insertInvSql, conn, tx);
                invCmd.Parameters.AddWithValue("investigation_id", Guid.NewGuid());
                invCmd.Parameters.AddWithValue("extraction_id", extractionUuid);
                invCmd.Parameters.AddWithValue("name", inv.Name);
                invCmd.Parameters.AddWithValue("timing", (object?)inv.Timing ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("specimen", (object?)inv.Specimen ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("assertion_status", inv.AssertionStatus);
                invCmd.Parameters.AddWithValue("status", inv.Status);
                invCmd.Parameters.AddWithValue("evidence_quote", inv.Evidence.Quote);
                invCmd.Parameters.AddWithValue("evidence_verified", inv.Evidence.Verified);
                invCmd.Parameters.AddWithValue("evidence_start", (object?)inv.Evidence.Start ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("evidence_end", (object?)inv.Evidence.End ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("normalization_status", inv.Normalization.Status);
                invCmd.Parameters.AddWithValue("matched_code", (object?)inv.Normalization.MatchedCode ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("display_name", (object?)inv.Normalization.DisplayName ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("confidence", inv.Normalization.Confidence);
                invCmd.Parameters.Add(new NpgsqlParameter("quality_flags_json", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(inv.QualityFlags)
                });
                invCmd.Parameters.Add(new NpgsqlParameter("findings_json", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(inv.Findings)
                });

                invCmd.Parameters.AddWithValue("origin", inv.Origin);
                invCmd.Parameters.Add(new NpgsqlParameter("provenance_json", NpgsqlDbType.Jsonb) { Value = inv.Provenance == null ? DBNull.Value : JsonSerializer.Serialize(inv.Provenance) });
                invCmd.Parameters.Add(new NpgsqlParameter("normalization_json", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(inv.Normalization) });
                invCmd.Parameters.AddWithValue("clinical_category", (object?)inv.ClinicalCategory ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("method", (object?)inv.Method ?? DBNull.Value);
                invCmd.Parameters.AddWithValue("result_value", (object?)inv.ResultValue ?? DBNull.Value);
                await invCmd.ExecuteNonQueryAsync(ct);
            }

            foreach (var item in quarantineItems ?? [])
            {
                await using var quarantineCmd = new NpgsqlCommand("""
                    INSERT INTO oov_quarantine_items
                    (quarantine_id, extraction_id, category, mention, normalized_mention, confidence, reason,
                     start_char, end_char, scrubbed_context, review_status)
                    VALUES (@id, @run, @category, @mention, @normalized, @confidence, @reason, @start, @end, @context, @status);
                    """, conn, tx);
                quarantineCmd.Parameters.AddWithValue("id", Guid.Parse(item.QuarantineId));
                quarantineCmd.Parameters.AddWithValue("run", extractionUuid);
                quarantineCmd.Parameters.AddWithValue("category", item.Category);
                quarantineCmd.Parameters.AddWithValue("mention", item.Mention);
                quarantineCmd.Parameters.AddWithValue("normalized", item.NormalizedMention);
                quarantineCmd.Parameters.AddWithValue("confidence", item.Confidence);
                quarantineCmd.Parameters.AddWithValue("reason", item.Reason);
                quarantineCmd.Parameters.AddWithValue("start", (object?)item.StartChar ?? DBNull.Value);
                quarantineCmd.Parameters.AddWithValue("end", (object?)item.EndChar ?? DBNull.Value);
                quarantineCmd.Parameters.AddWithValue("context", item.ScrubbedContext);
                quarantineCmd.Parameters.AddWithValue("status", item.ReviewStatus);
                await quarantineCmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        catch (PostgresException pgEx) when (pgEx.SqlState is "42P01" or "42703")
        {
            _logger.LogError("PostgreSQL schema incompatibility during save for {ExtractionId}; sqlState={SqlState}.", response.ExtractionId, pgEx.SqlState);
            throw new StorageSchemaIncompatibleException($"Persistence save failed due to missing schema object ({pgEx.SqlState}).");
        }
        catch (Exception ex)
        {
            _logger.LogError("PostgreSQL persistence failed for {ExtractionId}; error type {ErrorType}.", response.ExtractionId, ex.GetType().Name);
            throw;
        }
    }

    // Loads an extraction for export inside a RepeatableRead transaction, preferring the immutable export_snapshot_json
    // and falling back to raw relational JSONB (without speculative legacy enrichment) for pre-snapshot rows.
    public async Task<PersistedExportData?> GetPersistedExportAsync(string extractionId, CancellationToken ct = default)
    {
        if (_connectionString == null || !Guid.TryParse(extractionId, out var id)) return null;
        await EnsureSchemaAsync(ct);
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(ct);
        // A repeatable read snapshot prevents interleaving a parent with different child/review rows.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using var command = new NpgsqlCommand("SELECT export_snapshot_json FROM extraction_runs WHERE extraction_id=@id", connection, transaction);
        command.Parameters.AddWithValue("id", id);
        var value = await command.ExecuteScalarAsync(ct);
        if (value is null) return null;
        await using var quarantineCommand = new NpgsqlCommand("SELECT COALESCE(jsonb_agg(to_jsonb(q) ORDER BY quarantine_id),'[]'::jsonb) FROM oov_quarantine_items q WHERE extraction_id=@id", connection, transaction);
        quarantineCommand.Parameters.AddWithValue("id",id);
        var quarantine = JsonSerializer.Deserialize<JsonElement>((string)(await quarantineCommand.ExecuteScalarAsync(ct))!);
        if (value is string json)
        {
            var raw = JsonSerializer.Deserialize<JsonElement>(json);
            var saved = raw.Deserialize<ClinicalExtractionResponse>(JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("Invalid persisted snapshot.");
            // Review records are audit facts, not an instruction to silently apply corrections.
            saved = saved with { EntityReviews = await LoadEntityReviewsFromConnAsync(connection, id, ct) };
            await transaction.CommitAsync(ct);
            return new(saved, JsonSerializer.SerializeToElement(new { snapshot=raw, quarantine },JsonSerializerOptions.Web), []);
        }
        var legacy = await LoadSingleExtractionFromDbAsync(connection, id, ct, restoreLegacyInterpretation: false);
        if (legacy is null) return null;
        // Retain original JSONB, including fields unknown to the current DTO. No inferred legacy repair is exported.
        await using var storage = new NpgsqlCommand("""
            SELECT jsonb_build_object('run',to_jsonb(r)-'export_snapshot_json',
                'medications',COALESCE((SELECT jsonb_agg(to_jsonb(m) ORDER BY medication_id) FROM extracted_medications m WHERE m.extraction_id=r.extraction_id),'[]'::jsonb),
                'investigations',COALESCE((SELECT jsonb_agg(to_jsonb(i) ORDER BY investigation_id) FROM extracted_investigations i WHERE i.extraction_id=r.extraction_id),'[]'::jsonb))
            FROM extraction_runs r WHERE r.extraction_id=@id
            """, connection, transaction);
        storage.Parameters.AddWithValue("id", id);
        var rawStorage = JsonSerializer.Deserialize<JsonElement>((string)(await storage.ExecuteScalarAsync(ct))!);
        await transaction.CommitAsync(ct);
        return new(legacy, JsonSerializer.SerializeToElement(new { storage=rawStorage, quarantine },JsonSerializerOptions.Web), ["Legacy relational snapshot: missing provenance, structured attributes and unsupported categories cannot be reconstructed. Original storage fields are retained; read-time terminology/result enrichment is disabled."]);
    }

    // Retrieves a single persisted extraction run by UUID, mapping schema/connectivity errors to 503 exceptions.
    public async Task<ClinicalExtractionResponse?> GetExtractionAsync(string extractionId, CancellationToken ct = default)
    {
        if (_connectionString == null)
            throw new StorageUnavailableException();

        if (!Guid.TryParse(extractionId, out Guid extractionUuid))
            return null;

        try
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            return await LoadSingleExtractionFromDbAsync(conn, extractionUuid, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PostgresException pgEx) when (pgEx.SqlState is "42P01" or "42703")
        {
            _logger.LogError("PostgreSQL schema incompatibility while reading {ExtractionId}; sqlState={SqlState}.", extractionId, pgEx.SqlState);
            throw new StorageSchemaIncompatibleException($"Extraction read failed due to missing schema column/table ({pgEx.SqlState}).");
        }
        catch (NpgsqlException ex)
        {
            _logger.LogError("PostgreSQL unavailable while reading {ExtractionId}; error type {ErrorType}.", extractionId, ex.GetType().Name);
            throw new StorageUnavailableException();
        }
    }

    // Lists up to 500 recent extraction runs ordered by extracted_at descending.
    public async Task<IReadOnlyList<ClinicalExtractionResponse>> ListExtractionsAsync(int limit = 50, CancellationToken ct = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);

        if (_connectionString == null)
            throw new StorageUnavailableException();

        try
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);

            var ids = new List<Guid>();
            const string listIdsSql = "SELECT extraction_id FROM extraction_runs ORDER BY extracted_at DESC LIMIT @limit;";
            await using (var cmd = new NpgsqlCommand(listIdsSql, conn))
            {
                cmd.Parameters.AddWithValue("limit", clampedLimit);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    ids.Add(reader.GetGuid(0));
                }
            }

            var results = new List<ClinicalExtractionResponse>(ids.Count);
            foreach (var id in ids)
            {
                var item = await LoadSingleExtractionFromDbAsync(conn, id, ct);
                if (item != null)
                    results.Add(item);
            }

            return results;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PostgresException pgEx) when (pgEx.SqlState is "42P01" or "42703")
        {
            _logger.LogError("PostgreSQL schema incompatibility while listing extractions; sqlState={SqlState}.", pgEx.SqlState);
            throw new StorageSchemaIncompatibleException($"Extraction list failed due to missing schema column/table ({pgEx.SqlState}).");
        }
        catch (NpgsqlException ex)
        {
            _logger.LogError("PostgreSQL unavailable while listing extractions; error type {ErrorType}.", ex.GetType().Name);
            throw new StorageUnavailableException();
        }
    }

    // Embeds the query string and performs pgvector cosine-distance (<=>) nearest-neighbor search over extraction_runs.
    public async Task<IReadOnlyList<SemanticSearchResultDto>> SearchBySemanticSimilarityAsync(
        string query,
        int limit = 10,
        double minSimilarity = 0.05,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        int clampedLimit = Math.Clamp(limit, 1, 100);
        var queryEmbedding = ClinicalEmbeddingGenerator.GenerateEmbedding(query);

        if (_connectionString != null)
        {
            try
            {
                await EnsureSchemaAsync(ct);
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync(ct);

                string pgVecLiteral = ClinicalEmbeddingGenerator.FormatPgVectorLiteral(queryEmbedding);
                const string searchSql = """
                    SELECT extraction_id, 1 - (note_embedding <=> @query_vec::vector) AS similarity_score
                    FROM extraction_runs
                    WHERE note_embedding IS NOT NULL
                    ORDER BY note_embedding <=> @query_vec::vector ASC
                    LIMIT @limit;
                    """;

                var matches = new List<(Guid Id, double Score)>();
                await using (var cmd = new NpgsqlCommand(searchSql, conn))
                {
                    cmd.Parameters.AddWithValue("query_vec", pgVecLiteral);
                    cmd.Parameters.AddWithValue("limit", clampedLimit);
                    await using var reader = await cmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        double score = Math.Round(reader.GetDouble(1), 4);
                        if (score >= minSimilarity)
                        {
                            matches.Add((reader.GetGuid(0), score));
                        }
                    }
                }

                if (matches.Count > 0)
                {
                    var results = new List<SemanticSearchResultDto>(matches.Count);
                    foreach (var (id, score) in matches)
                    {
                        var ext = await LoadSingleExtractionFromDbAsync(conn, id, ct);
                        if (ext != null)
                        {
                            var highlights = ext.Medications.Take(2).Select(m => $"Medication: {m.Name}").ToList();
                            results.Add(new SemanticSearchResultDto(ext, score, highlights));
                        }
                    }
                    return results;
                }
            }
            catch (Exception ex)
            {
                ct.ThrowIfCancellationRequested();
                _logger.LogWarning("Database operation failed; error type {ErrorType}", ex.GetType().Name);
                throw new StorageUnavailableException();
            }
        }

        if (_connectionString == null) throw new StorageUnavailableException();
        return [];
    }

    // Persists a single OOV quarantine mention idempotently (ON CONFLICT DO NOTHING on quarantine_id).
    public async Task<QuarantineItemDto> AddQuarantineItemAsync(QuarantineItemDto item, CancellationToken ct = default)
    {
        if (_connectionString == null) throw new StorageUnavailableException();
        var saved = item with { QuarantineId=string.IsNullOrWhiteSpace(item.QuarantineId)?Guid.NewGuid().ToString("D"):item.QuarantineId,
            CreatedAt=string.IsNullOrWhiteSpace(item.CreatedAt)?DateTimeOffset.UtcNow.ToString("O"):item.CreatedAt };

        if (_connectionString != null)
        {
            try
            {
                await EnsureSchemaAsync(ct);
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync(ct);

                const string insertSql = """
                    INSERT INTO oov_quarantine_items (
                        quarantine_id, extraction_id, category, mention, normalized_mention,
                        confidence, reason, start_char, end_char, scrubbed_context,
                        review_status, mapped_code, mapped_display, reviewer_notes, created_at
                    ) VALUES (
                        @quarantine_id, @extraction_id, @category, @mention, @normalized_mention,
                        @confidence, @reason, @start_char, @end_char, @scrubbed_context,
                        @review_status, @mapped_code, @mapped_display, @reviewer_notes, @created_at
                    ) ON CONFLICT (quarantine_id) DO NOTHING;
                    """;

                await using var cmd = new NpgsqlCommand(insertSql, conn);
                cmd.Parameters.AddWithValue("quarantine_id", TryParseOrDeterministicGuid(saved.QuarantineId));
                cmd.Parameters.AddWithValue("extraction_id", saved.ExtractionId != null && Guid.TryParse(saved.ExtractionId, out var extGuid) ? extGuid : DBNull.Value);
                cmd.Parameters.AddWithValue("category", saved.Category);
                cmd.Parameters.AddWithValue("mention", saved.Mention);
                cmd.Parameters.AddWithValue("normalized_mention", saved.NormalizedMention);
                cmd.Parameters.AddWithValue("confidence", saved.Confidence);
                cmd.Parameters.AddWithValue("reason", saved.Reason);
                cmd.Parameters.AddWithValue("start_char", (object?)saved.StartChar ?? DBNull.Value);
                cmd.Parameters.AddWithValue("end_char", (object?)saved.EndChar ?? DBNull.Value);
                cmd.Parameters.AddWithValue("scrubbed_context", saved.ScrubbedContext);
                cmd.Parameters.AddWithValue("review_status", saved.ReviewStatus);
                cmd.Parameters.AddWithValue("mapped_code", (object?)saved.MappedCode ?? DBNull.Value);
                cmd.Parameters.AddWithValue("mapped_display", (object?)saved.MappedDisplay ?? DBNull.Value);
                cmd.Parameters.AddWithValue("reviewer_notes", (object?)saved.ReviewerNotes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("created_at", DateTimeOffset.UtcNow);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            catch (Exception ex)
            {
                ct.ThrowIfCancellationRequested();
                _logger.LogWarning("Database operation failed; error type {ErrorType}", ex.GetType().Name);
                throw new StorageUnavailableException();
            }
        }

        return saved;
    }

    // Returns up to 500 OOV quarantine items ordered newest-first, optionally filtered case-insensitively by review_status.
    public async Task<IReadOnlyList<QuarantineItemDto>> ListQuarantineItemsAsync(string? status = null, int limit = 100, CancellationToken ct = default)
    {
        int clamped = Math.Clamp(limit, 1, 500);

        if (_connectionString != null)
        {
            try
            {
                await EnsureSchemaAsync(ct);
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync(ct);

                string sql = string.IsNullOrWhiteSpace(status)
                    ? "SELECT quarantine_id, extraction_id, category, mention, normalized_mention, confidence, reason, start_char, end_char, scrubbed_context, review_status, mapped_code, mapped_display, reviewer_notes, created_at, reviewed_at FROM oov_quarantine_items ORDER BY created_at DESC LIMIT @limit;"
                    : "SELECT quarantine_id, extraction_id, category, mention, normalized_mention, confidence, reason, start_char, end_char, scrubbed_context, review_status, mapped_code, mapped_display, reviewer_notes, created_at, reviewed_at FROM oov_quarantine_items WHERE lower(review_status) = lower(@status) ORDER BY created_at DESC LIMIT @limit;";

                await using var cmd = new NpgsqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("limit", clamped);
                if (!string.IsNullOrWhiteSpace(status))
                {
                    cmd.Parameters.AddWithValue("status", status);
                }

                var list = new List<QuarantineItemDto>();
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    list.Add(new QuarantineItemDto(
                        QuarantineId: reader.GetGuid(0).ToString("D"),
                        ExtractionId: reader.IsDBNull(1) ? null : reader.GetGuid(1).ToString("D"),
                        Category: reader.GetString(2),
                        Mention: reader.GetString(3),
                        NormalizedMention: reader.GetString(4),
                        Confidence: reader.GetDouble(5),
                        Reason: reader.GetString(6),
                        StartChar: reader.IsDBNull(7) ? null : reader.GetInt32(7),
                        EndChar: reader.IsDBNull(8) ? null : reader.GetInt32(8),
                        ScrubbedContext: reader.GetString(9),
                        ReviewStatus: reader.GetString(10),
                        MappedCode: reader.IsDBNull(11) ? null : reader.GetString(11),
                        MappedDisplay: reader.IsDBNull(12) ? null : reader.GetString(12),
                        ReviewerNotes: reader.IsDBNull(13) ? null : reader.GetString(13),
                        CreatedAt: reader.GetFieldValue<DateTimeOffset>(14).ToString("yyyy-MM-ddTHH:mm:sszzz"),
                        ReviewedAt: reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15).ToString("yyyy-MM-ddTHH:mm:sszzz")
                    ));
                }

                return list;
            }
            catch (Exception ex)
            {
                ct.ThrowIfCancellationRequested();
                _logger.LogWarning("Database operation failed; error type {ErrorType}", ex.GetType().Name);
                throw new StorageUnavailableException();
            }
        }

        throw new StorageUnavailableException();
    }

    // Updates an OOV quarantine item's review status and mapped terminology code/display, returning the updated record.
    public async Task<QuarantineItemDto?> ResolveQuarantineItemAsync(string quarantineId, QuarantineResolutionRequest resolution, CancellationToken ct = default)
    {
        if (_connectionString == null) throw new StorageUnavailableException();
        if (!Guid.TryParse(quarantineId,out var id)) return null;
        await EnsureSchemaAsync(ct);
        await using var connection=new NpgsqlConnection(_connectionString);await connection.OpenAsync(ct);
        await using var command=new NpgsqlCommand("""
            UPDATE oov_quarantine_items SET review_status=@status,mapped_code=COALESCE(@code,mapped_code),
              mapped_display=COALESCE(@display,mapped_display),reviewer_notes=COALESCE(@notes,reviewer_notes),reviewed_at=now()
            WHERE quarantine_id=@id
            RETURNING quarantine_id,extraction_id,category,mention,normalized_mention,confidence,reason,start_char,end_char,
                scrubbed_context,review_status,mapped_code,mapped_display,reviewer_notes,created_at,reviewed_at
            """,connection);
        command.Parameters.AddWithValue("id",id);command.Parameters.AddWithValue("status",resolution.ReviewStatus);
        command.Parameters.AddWithValue("code",(object?)resolution.MappedCode??DBNull.Value);
        command.Parameters.AddWithValue("display",(object?)resolution.MappedDisplay??DBNull.Value);
        command.Parameters.AddWithValue("notes",(object?)resolution.ReviewerNotes??DBNull.Value);
        await using var reader=await command.ExecuteReaderAsync(ct);
        if(!await reader.ReadAsync(ct))return null;
        return new(reader.GetGuid(0).ToString("D"),reader.IsDBNull(1)?null:reader.GetGuid(1).ToString("D"),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetDouble(5),reader.GetString(6),
            reader.IsDBNull(7)?null:reader.GetInt32(7),reader.IsDBNull(8)?null:reader.GetInt32(8),reader.GetString(9),reader.GetString(10),reader.IsDBNull(11)?null:reader.GetString(11),
            reader.IsDBNull(12)?null:reader.GetString(12),reader.IsDBNull(13)?null:reader.GetString(13),reader.GetFieldValue<DateTimeOffset>(14).ToString("O"),reader.GetFieldValue<DateTimeOffset>(15).ToString("O"));
    }

    // Appends a versioned clinician review audit row for a medication or investigation entity.
    // Locks the parent extraction_runs row FOR UPDATE to serialize concurrent reviews and enforce ExpectedVersion.
    public async Task<EntityReviewRecordDto> AddEntityReviewAsync(
        string extractionId,
        EntityReviewSubmissionRequest request,
        string reviewerIdentity,
        string authMode,
        CancellationToken ct = default)
    {
        if (_connectionString != null && Guid.TryParse(extractionId, out var extractionUuid))
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);

            var extraction = await LoadSingleExtractionFromDbAsync(conn, extractionUuid, ct);
            if (extraction == null)
                throw new KeyNotFoundException($"Extraction '{extractionId}' was not found.");

            var (origSnapshot, origEvidence) = EntityReviewSnapshot.BuildEntitySnapshot(
                extraction,
                request.EntityType,
                request.EntityIndex);

            await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            // Serialize decisions on the parent row before reading the version. Unlike
            // MAX+1 alone this also protects the first review, when no audit row exists.
            await using (var parentLock = new NpgsqlCommand("SELECT extraction_id FROM extraction_runs WHERE extraction_id=@id FOR UPDATE", conn, tx))
            {
                parentLock.Parameters.AddWithValue("id", extractionUuid);
                await parentLock.ExecuteScalarAsync(ct);
            }
            int nextVersion = 1;
            const string versionSql = """
                SELECT COALESCE(MAX(version_number), 0) + 1
                FROM entity_review_audit
                WHERE extraction_id = @extraction_id
                  AND upper(entity_type) = upper(@entity_type)
                  AND entity_index = @entity_index;
                """;
            try
            {
                await using var verCmd = new NpgsqlCommand(versionSql, conn, tx);
                verCmd.Parameters.AddWithValue("extraction_id", extractionUuid);
                verCmd.Parameters.AddWithValue("entity_type", request.EntityType.ToUpperInvariant());
                verCmd.Parameters.AddWithValue("entity_index", request.EntityIndex);
                var scalar = await verCmd.ExecuteScalarAsync(ct);
                nextVersion = Convert.ToInt32(scalar);
            }
            catch (PostgresException pgEx) when (pgEx.SqlState == "42P01")
            {
                await tx.RollbackAsync(ct);
                await using (var ddlCmd = new NpgsqlCommand("""
                    CREATE TABLE IF NOT EXISTS entity_review_audit (
                        review_id           uuid        PRIMARY KEY,
                        extraction_id       uuid        NOT NULL REFERENCES extraction_runs(extraction_id) ON DELETE CASCADE,
                        entity_type         text        NOT NULL,
                        entity_index        integer     NOT NULL,
                        review_status       text        NOT NULL,
                        original_json       jsonb       NOT NULL,
                        corrected_json      jsonb       NULL,
                        evidence_json       jsonb       NOT NULL,
                        review_action       text        NOT NULL,
                        reviewer_identity   text        NOT NULL,
                        auth_mode           text        NOT NULL,
                        review_comment      text        NULL,
                        reviewed_at         timestamptz NOT NULL DEFAULT now(),
                        version_number      integer     NOT NULL DEFAULT 1
                    );
                    CREATE INDEX IF NOT EXISTS ix_entity_review_audit_extraction_id
                        ON entity_review_audit (extraction_id, entity_type, entity_index, version_number ASC);
                    """, conn))
                {
                    await ddlCmd.ExecuteNonQueryAsync(ct);
                }
                return await AddEntityReviewAsync(extractionId, request, reviewerIdentity, authMode, ct);
            }

            // Optimistic concurrency check: reject stale client reviews with ReviewConflictException (HTTP 409).
            if (request.ExpectedVersion is int expected && expected != nextVersion - 1) throw new ReviewConflictException();

            Guid reviewUuid = Guid.NewGuid();
            DateTimeOffset reviewedAt = DateTimeOffset.UtcNow;
            string statusUpper = request.ReviewStatus.ToUpperInvariant();
            string typeUpper = request.EntityType.ToUpperInvariant();

            const string insertSql = """
                INSERT INTO entity_review_audit (
                    review_id, extraction_id, entity_type, entity_index, review_status,
                    original_json, corrected_json, evidence_json, review_action,
                    reviewer_identity, auth_mode, review_comment, reviewed_at, version_number
                ) VALUES (
                    @review_id, @extraction_id, @entity_type, @entity_index, @review_status,
                    @original_json, @corrected_json, @evidence_json, @review_action,
                    @reviewer_identity, @auth_mode, @review_comment, @reviewed_at, @version_number
                );
                """;
            await using (var insCmd = new NpgsqlCommand(insertSql, conn, tx))
            {
                insCmd.Parameters.AddWithValue("review_id", reviewUuid);
                insCmd.Parameters.AddWithValue("extraction_id", extractionUuid);
                insCmd.Parameters.AddWithValue("entity_type", typeUpper);
                insCmd.Parameters.AddWithValue("entity_index", request.EntityIndex);
                insCmd.Parameters.AddWithValue("review_status", statusUpper);
                insCmd.Parameters.Add(new NpgsqlParameter("original_json", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(origSnapshot) });
                insCmd.Parameters.Add(new NpgsqlParameter("corrected_json", NpgsqlDbType.Jsonb)
                {
                    Value = request.CorrectedEntity != null ? JsonSerializer.Serialize(request.CorrectedEntity) : DBNull.Value
                });
                insCmd.Parameters.Add(new NpgsqlParameter("evidence_json", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(origEvidence) });
                insCmd.Parameters.AddWithValue("review_action", statusUpper);
                insCmd.Parameters.AddWithValue("reviewer_identity", reviewerIdentity);
                insCmd.Parameters.AddWithValue("auth_mode", authMode);
                insCmd.Parameters.AddWithValue("review_comment", (object?)request.ReviewComment ?? DBNull.Value);
                insCmd.Parameters.AddWithValue("reviewed_at", reviewedAt);
                insCmd.Parameters.AddWithValue("version_number", nextVersion);
                await insCmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);

            return new EntityReviewRecordDto(
                ReviewId: reviewUuid.ToString("D"),
                ExtractionId: extractionUuid.ToString("D"),
                EntityType: typeUpper,
                EntityIndex: request.EntityIndex,
                ReviewStatus: statusUpper,
                OriginalEntity: origSnapshot,
                CorrectedEntity: request.CorrectedEntity,
                OriginalEvidence: origEvidence,
                ReviewAction: statusUpper,
                ReviewerIdentity: reviewerIdentity,
                AuthMode: authMode,
                ReviewComment: request.ReviewComment,
                ReviewedAt: reviewedAt.ToString("yyyy-MM-ddTHH:mm:sszzz"),
                VersionNumber: nextVersion
            );
        }

        throw new StorageUnavailableException();
    }

    // Lists all entity review audit entries for an extraction ordered by entity type, index, and version.
    public async Task<IReadOnlyList<EntityReviewRecordDto>> ListEntityReviewsAsync(string extractionId, CancellationToken ct = default)
    {
        if (_connectionString != null && Guid.TryParse(extractionId, out var extractionUuid))
        {
            try
            {
                await EnsureSchemaAsync(ct);
                await using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync(ct);
                return await LoadEntityReviewsFromConnAsync(conn, extractionUuid, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Review history unavailable; error type {ErrorType}", ex.GetType().Name);
                throw;
            }
        }

        throw new StorageUnavailableException();
    }

    // Loads review audit rows on an existing connection; returns an empty list if entity_review_audit does not exist yet.
    private static async Task<List<EntityReviewRecordDto>> LoadEntityReviewsFromConnAsync(
        NpgsqlConnection conn,
        Guid extractionUuid,
        CancellationToken ct)
    {
        var reviews = new List<EntityReviewRecordDto>();
        try
        {
            const string sql = """
                SELECT review_id, extraction_id, entity_type, entity_index, review_status,
                       original_json, corrected_json, evidence_json, review_action,
                       reviewer_identity, auth_mode, review_comment, reviewed_at, version_number
                FROM entity_review_audit
                WHERE extraction_id = @id
                ORDER BY entity_type ASC, entity_index ASC, version_number ASC;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("id", extractionUuid);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var orig = JsonSerializer.Deserialize<Dictionary<string, object?>>(reader.GetString(5)) ?? [];
                var corr = reader.IsDBNull(6) ? null : JsonSerializer.Deserialize<Dictionary<string, object?>>(reader.GetString(6));
                var ev = JsonSerializer.Deserialize<EvidenceDto>(reader.GetString(7)) ?? new EvidenceDto("", true, null, null);
                reviews.Add(new EntityReviewRecordDto(
                    ReviewId: reader.GetGuid(0).ToString("D"),
                    ExtractionId: reader.GetGuid(1).ToString("D"),
                    EntityType: reader.GetString(2),
                    EntityIndex: reader.GetInt32(3),
                    ReviewStatus: reader.GetString(4),
                    OriginalEntity: orig,
                    CorrectedEntity: corr,
                    OriginalEvidence: ev,
                    ReviewAction: reader.GetString(8),
                    ReviewerIdentity: reader.GetString(9),
                    AuthMode: reader.GetString(10),
                    ReviewComment: reader.IsDBNull(11) ? null : reader.GetString(11),
                    ReviewedAt: reader.GetFieldValue<DateTimeOffset>(12).ToString("yyyy-MM-ddTHH:mm:sszzz"),
                    VersionNumber: reader.GetInt32(13)
                ));
            }
        }
        catch (PostgresException pgEx) when (pgEx.SqlState == "42P01")
        {
            // Table does not exist yet in read-only or pre-migration schema
        }
        return reviews;
    }

    // Verifies PostgreSQL reachability via SELECT 1; returns true when no SQL connection string is configured.
    public async Task<bool> HealthCheckAsync(CancellationToken ct = default)
    {
        if (_connectionString == null)
            return true;

        try
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT 1;", conn);
            await cmd.ExecuteScalarAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Hydrates a ClinicalExtractionResponse from extraction_runs plus child medications, investigations, and reviews.
    // When restoreLegacyInterpretation is true, backfills missing normalization/provenance fields on older pre-migration rows.
    private static async Task<ClinicalExtractionResponse?> LoadSingleExtractionFromDbAsync(
        NpgsqlConnection conn,
        Guid extractionUuid,
        CancellationToken ct, bool restoreLegacyInterpretation = true)
    {
        const string selectRunSql = """
            SELECT extraction_id, correlation_id, char_length, schema_version,
                   extracted_at, execution_duration_ms, adapter_type, model_deployment,
                   prompt_version, prompt_tokens, completion_tokens, total_tokens,
                   estimated_cost_usd, has_errors, error_count, warning_count, sections_json,
                   note_text, source_type, source_file_name, safety_alerts_json,
                   note_embedding::text, provider_metadata,
                   validation_dimensions_json, validation_audit_json, recommendations_json, recommendation_coverage_json
            FROM extraction_runs
            WHERE extraction_id = @id;
            """;

        string correlationId;
        int charLength;
        string schemaVersion;
        DateTimeOffset extractedAt;
        double executionDurationMs;
        string adapterType;
        string modelDeployment;
        string promptVersion;
        int? promptTokens;
        int? completionTokens;
        int? totalTokens;
        double? estimatedCostUsd;
        bool hasErrors;
        int errorCount;
        int warningCount;
        List<SectionSpanDto> sections;
        string? noteText;
        string inputType;
        string? sourceFileName;
        List<ClinicalSafetyAlertDto> safetyAlerts;
        float[]? embedding;
        ModelMetadataDto? savedMetadata;
        List<ValidationDimensionDto>? savedDimensions;
        ValidationAuditSummaryDto? savedAudit;
        RecommendationBundleDto? recommendations;
        RecommendationCoverageDto? coverage;

        await using (var runCmd = new NpgsqlCommand(selectRunSql, conn))
        {
            runCmd.Parameters.AddWithValue("id", extractionUuid);
            await using var reader = await runCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                return null;

            correlationId = reader.GetString(1);
            charLength = reader.GetInt32(2);
            schemaVersion = reader.GetString(3);
            extractedAt = reader.GetFieldValue<DateTimeOffset>(4);
            executionDurationMs = reader.GetDouble(5);
            adapterType = reader.GetString(6);
            modelDeployment = reader.GetString(7);
            promptVersion = reader.GetString(8);
            promptTokens = reader.IsDBNull(9) ? null : reader.GetInt32(9);
            completionTokens = reader.IsDBNull(10) ? null : reader.GetInt32(10);
            totalTokens = reader.IsDBNull(11) ? null : reader.GetInt32(11);
            estimatedCostUsd = reader.IsDBNull(12) ? null : reader.GetDouble(12);
            hasErrors = reader.GetBoolean(13);
            errorCount = reader.GetInt32(14);
            warningCount = reader.GetInt32(15);
            string sectionsJson = reader.GetString(16);
            sections = JsonSerializer.Deserialize<List<SectionSpanDto>>(sectionsJson) ?? [];
            noteText = reader.IsDBNull(17) ? null : reader.GetString(17);
            inputType = reader.IsDBNull(18) ? "text" : reader.GetString(18);
            sourceFileName = reader.IsDBNull(19) ? null : reader.GetString(19);
            safetyAlerts = reader.IsDBNull(20)
                ? []
                : JsonSerializer.Deserialize<List<ClinicalSafetyAlertDto>>(reader.GetString(20)) ?? [];
            embedding = reader.IsDBNull(21)
                ? null
                : JsonSerializer.Deserialize<float[]>(reader.GetString(21));
            savedMetadata = reader.IsDBNull(22) ? null : JsonSerializer.Deserialize<ModelMetadataDto>(reader.GetString(22));
            savedDimensions = reader.IsDBNull(23) ? null : JsonSerializer.Deserialize<List<ValidationDimensionDto>>(reader.GetString(23));
            savedAudit = reader.IsDBNull(24) ? null : JsonSerializer.Deserialize<ValidationAuditSummaryDto>(reader.GetString(24));
            recommendations = reader.IsDBNull(25) ? null : JsonSerializer.Deserialize<RecommendationBundleDto>(reader.GetString(25), JsonSerializerOptions.Web);
            coverage = reader.IsDBNull(26) ? null : JsonSerializer.Deserialize<RecommendationCoverageDto>(reader.GetString(26), JsonSerializerOptions.Web);
        }

        var medications = new List<ExtractedMedicationDto>();
        const string selectMedsSql = """
            SELECT name, strength, dose, route, frequency, duration, formulation,
                   instructions, assertion_status, evidence_quote, evidence_verified,
                   evidence_start, evidence_end, normalization_status, matched_code,
                   display_name, confidence, quality_flags_json, findings_json, dose_unit, action, origin, provenance_json, normalization_json
            FROM extracted_medications
            WHERE extraction_id = @id;
            """;

        await using (var medCmd = new NpgsqlCommand(selectMedsSql, conn))
        {
            medCmd.Parameters.AddWithValue("id", extractionUuid);
            await using var reader = await medCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var qFlags = JsonSerializer.Deserialize<List<string>>(reader.GetString(17)) ?? [];
                var findings = JsonSerializer.Deserialize<List<FindingDto>>(reader.GetString(18)) ?? [];

                string medName = reader.GetString(0);
                string? medStrength = reader.IsDBNull(1) ? null : reader.GetString(1);
                string defaultProvider = savedMetadata?.Provider ?? (adapterType.StartsWith("onnx", StringComparison.OrdinalIgnoreCase) ? "onnx" : "foundry");
                string normStatus = reader.GetString(13);
                string? matchedCode = reader.IsDBNull(14) ? null : reader.GetString(14);
                string? displayName = reader.IsDBNull(15) ? null : reader.GetString(15);

                var resolvedMed = new Apollo.Backend.Clinical.IndianOntologyResolver().ResolveMedication(medName, medStrength);
                string defaultOrigin = adapterType.StartsWith("onnx", StringComparison.OrdinalIgnoreCase)
                    ? "RULE_EXTRACTED"
                    : normStatus == "matched"
                        ? "LLM_AND_RULE_CONFIRMED"
                        : "LLM_EXTRACTED";

                medications.Add(new ExtractedMedicationDto(
                    Name: medName,
                    Strength: medStrength,
                    Dose: reader.IsDBNull(2) ? null : reader.GetString(2),
                    Route: reader.IsDBNull(3) ? null : reader.GetString(3),
                    Frequency: reader.IsDBNull(4) ? null : reader.GetString(4),
                    Duration: reader.IsDBNull(5) ? null : reader.GetString(5),
                    Formulation: reader.IsDBNull(6) ? null : reader.GetString(6),
                    Instructions: reader.IsDBNull(7) ? null : reader.GetString(7),
                    AssertionStatus: reader.GetString(8),
                    Evidence: new EvidenceDto(
                        Quote: reader.GetString(9),
                        Verified: reader.GetBoolean(10),
                        Start: reader.IsDBNull(11) ? null : reader.GetInt32(11),
                        End: reader.IsDBNull(12) ? null : reader.GetInt32(12)
                    ),
                    QualityFlags: qFlags,
                    Findings: findings,
                    Normalization: !reader.IsDBNull(23) ? JsonSerializer.Deserialize<NormalizationDto>(reader.GetString(23))! : new NormalizationDto(
                        Status: normStatus,
                        MatchedCode: matchedCode,
                        DisplayName: displayName,
                        Confidence: reader.GetDouble(16),
                        SemanticStatus: restoreLegacyInterpretation ? resolvedMed.SemanticStatus : null,
                        CandidateCode: restoreLegacyInterpretation ? resolvedMed.CandidateCode : null,
                        TerminologySource: restoreLegacyInterpretation ? resolvedMed.TerminologySource ?? "RxNorm" : null,
                        TerminologyVersion: restoreLegacyInterpretation ? resolvedMed.TerminologyVersion ?? Apollo.Backend.Clinical.TerminologyVerification.Version : null,
                        MappingNote: restoreLegacyInterpretation ? resolvedMed.MappingNote : null
                    ),
                    DoseUnit: reader.IsDBNull(19) ? null : reader.GetString(19),
                    Action: reader.IsDBNull(20) ? null : reader.GetString(20),
                    Origin: reader.IsDBNull(21) ? restoreLegacyInterpretation ? defaultOrigin : "unknown" : reader.GetString(21),
                    Provenance: !reader.IsDBNull(22) ? JsonSerializer.Deserialize<EntityProvenanceDto>(reader.GetString(22)) : !restoreLegacyInterpretation ? null : new EntityProvenanceDto(
                        Origin: defaultOrigin,
                        Provider: defaultProvider,
                        UncertaintyReason: normStatus != "matched" ? resolvedMed.MappingNote : null,
                        Quarantined: normStatus != "matched")
                ));
            }
        }

        var investigations = new List<ExtractedInvestigationDto>();
        const string selectInvsSql = """
            SELECT name, timing, specimen, assertion_status, status, evidence_quote,
                   evidence_verified, evidence_start, evidence_end, normalization_status,
                   matched_code, display_name, confidence, quality_flags_json, findings_json, origin, provenance_json, normalization_json, clinical_category, result_value, method
            FROM extracted_investigations
            WHERE extraction_id = @id;
            """;

        await using (var invCmd = new NpgsqlCommand(selectInvsSql, conn))
        {
            invCmd.Parameters.AddWithValue("id", extractionUuid);
            await using var reader = await invCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var qFlags = JsonSerializer.Deserialize<List<string>>(reader.GetString(13)) ?? [];
                var findings = JsonSerializer.Deserialize<List<FindingDto>>(reader.GetString(14)) ?? [];
                string invName = reader.GetString(0);
                string evQuote = reader.GetString(5);
                string? matchedCode = reader.IsDBNull(10) ? null : reader.GetString(10);
                string? displayName = reader.IsDBNull(11) ? null : reader.GetString(11);

                var ontology = new Apollo.Backend.Clinical.IndianOntologyResolver();
                var resolvedInv = ontology.ResolveInvestigation(invName);
                if (invName.Equals("chest x-ray", StringComparison.OrdinalIgnoreCase) &&
                    System.Text.RegularExpressions.Regex.IsMatch(evQuote, @"\bchest\s+x-ray\s*\(\s*pa\s+view\s*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    resolvedInv = ontology.ResolveInvestigation("chest x-ray (pa view)");
                }

                string defaultInvOrigin = adapterType.StartsWith("onnx", StringComparison.OrdinalIgnoreCase) ? "RULE_EXTRACTED" : "LLM_AND_RULE_CONFIRMED";
                string defaultInvProvider = savedMetadata?.Provider ?? (adapterType.StartsWith("onnx", StringComparison.OrdinalIgnoreCase) ? "onnx" : "foundry");
                string invNormStatus = reader.GetString(9);
                string invCategory = System.Text.RegularExpressions.Regex.IsMatch(invName, @"(?i)\b(?:x-ray|radiograph|cxr|ultrasound|usg|ct|ncct|cect|mri|echo|echocardiogram)\b")
                    ? "imaging"
                    : System.Text.RegularExpressions.Regex.IsMatch(invName, @"(?i)\b(?:ecg|ekg|electrocardiogram|eeg|electroencephalogram|pft|spirometry)\b")
                        ? "electrophysiology_procedure"
                        : "laboratory";
                var numMatches = System.Text.RegularExpressions.Regex.Matches(evQuote, @"\b\d+(?:\.\d+)?\s*(?:mg/dL|mEq/L|mmol/L|g/dL|%|U/L|IU/L|ng/mL|pg/mL|mIU/L|mL/min)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                string? resultVal = null;
                if (numMatches.Count > 0)
                {
                    int namePos = Math.Max(0, evQuote.LastIndexOf(invName, StringComparison.OrdinalIgnoreCase));
                    var after = numMatches.FirstOrDefault(m => m.Index >= namePos);
                    resultVal = (after ?? numMatches.OrderBy(m => Math.Abs(m.Index - namePos)).First()).Value.Trim();
                }

                investigations.Add(new ExtractedInvestigationDto(
                    Name: invName,
                    Timing: reader.IsDBNull(1) ? null : reader.GetString(1),
                    Specimen: reader.IsDBNull(2) ? null : reader.GetString(2),
                    AssertionStatus: reader.GetString(3),
                    Evidence: new EvidenceDto(
                        Quote: evQuote,
                        Verified: reader.GetBoolean(6),
                        Start: reader.IsDBNull(7) ? null : reader.GetInt32(7),
                        End: reader.IsDBNull(8) ? null : reader.GetInt32(8)
                    ),
                    QualityFlags: qFlags,
                    Findings: findings,
                    Normalization: !reader.IsDBNull(17) ? JsonSerializer.Deserialize<NormalizationDto>(reader.GetString(17))! : new NormalizationDto(
                        Status: invNormStatus,
                        MatchedCode: matchedCode,
                        DisplayName: displayName,
                        Confidence: reader.GetDouble(12),
                        SemanticStatus: restoreLegacyInterpretation ? resolvedInv.SemanticStatus : null,
                        CandidateCode: restoreLegacyInterpretation ? resolvedInv.CandidateCode : null,
                        TerminologySource: restoreLegacyInterpretation ? resolvedInv.TerminologySource ?? "LOINC" : null,
                        TerminologyVersion: restoreLegacyInterpretation ? resolvedInv.TerminologyVersion ?? Apollo.Backend.Clinical.TerminologyVerification.LoincVersion : null,
                        MappingNote: restoreLegacyInterpretation ? resolvedInv.MappingNote : null
                    ),
                    MatchedCode: matchedCode,
                    DisplayName: displayName,
                    Status: reader.GetString(4),
                    ClinicalCategory: reader.IsDBNull(18) ? restoreLegacyInterpretation ? invCategory : null : reader.GetString(18),
                    Method: reader.IsDBNull(20) ? null : reader.GetString(20),
                    ResultValue: !reader.IsDBNull(19) ? reader.GetString(19) : restoreLegacyInterpretation && reader.IsDBNull(17) ? resultVal : null,
                    Origin: reader.IsDBNull(15) ? restoreLegacyInterpretation ? defaultInvOrigin : "unknown" : reader.GetString(15),
                    Provenance: !reader.IsDBNull(16) ? JsonSerializer.Deserialize<EntityProvenanceDto>(reader.GetString(16)) : !restoreLegacyInterpretation ? null : new EntityProvenanceDto(
                        Origin: defaultInvOrigin,
                        Provider: defaultInvProvider,
                        UncertaintyReason: invNormStatus != "matched" ? resolvedInv.MappingNote : null,
                        Quarantined: invNormStatus != "matched")
                ));
            }
        }

        var restoredDimensions = savedDimensions ?? (!restoreLegacyInterpretation ? null : Apollo.Backend.Clinical.ClinicalResultValidator.BuildValidationDimensions(
            medications,
            investigations,
            [],
            [],
            safetyAlerts));

        var entityReviews = await LoadEntityReviewsFromConnAsync(conn, extractionUuid, ct);

        return new ClinicalExtractionResponse(
            SchemaVersion: schemaVersion,
            ExtractionId: extractionUuid.ToString("D"),
            CorrelationId: correlationId,
            ExtractedAt: extractedAt.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ExecutionDurationMs: executionDurationMs,
            ModelMetadata: savedMetadata ?? new ModelMetadataDto(
                AdapterType: adapterType,
                ModelDeployment: modelDeployment,
                PromptVersion: promptVersion,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: totalTokens,
                EstimatedCostUsd: estimatedCostUsd
            ),
            Preprocessed: new PreprocessedDto(
                CharLength: charLength,
                Sections: sections
            ),
            Medications: medications,
            Investigations: investigations,
            ValidationSummary: new ValidationSummaryDto(
                HasErrors: hasErrors,
                ErrorCount: errorCount,
                WarningCount: warningCount,
                Dimensions: restoredDimensions,
                Audit: savedAudit
            ),
            SafetyAlerts: safetyAlerts,
            Embedding: embedding,
            NoteText: noteText,
            InputType: inputType,
            SourceFileName: sourceFileName,
            Saved: true,
            EntityReviews: entityReviews,
            FollowUps: recommendations?.FollowUps,
            CareAdvice: recommendations?.CareAdvice,
            OtherRecommendations: recommendations?.OtherRecommendations,
            RecommendationCoverage: coverage
        );
    }

    // Parses a canonical UUID or derives a deterministic 16-byte SHA-256 GUID for non-GUID legacy run identifiers.
    private static Guid TryParseOrDeterministicGuid(string id)
    {
        if (Guid.TryParse(id, out var parsed))
            return parsed;

        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id));
        return new Guid(hash.AsSpan(0, 16));
    }
}
