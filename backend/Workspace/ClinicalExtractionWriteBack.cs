// ============================================================================
// ClinicalExtractionWriteBack.cs — Governed EHIS Hospital JSONB Write-Back Service
//
// Persists validated canonical extraction JSON (apollo.clinical-extraction.export.v1)
// back to the hospital EHIS table (opemrnotes_nlp) exclusively through the approved
// exact-note V2 stored procedure. Enforces strict DBA approval flags, SHA-256 routine
// pinning, least-privilege column checks, row-level locking, optimistic source-version
// concurrency, idempotent AlreadySaved detection, and post-COMMIT read-back verification.
// ============================================================================
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Emr;
using Apollo.Backend.Exports;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Workspace;

public sealed record ClinicalJsonSaveReceipt(string Status, bool? Committed, string Detail, string ExtractionId);
public sealed record ClinicalJsonSaveOutcome(ClinicalJsonSaveReceipt Receipt, JsonElement Document);
public sealed record WriteBackCapabilities(
    string SuppliedV1Procedure,
    bool SuppliedV1ExactNoteSafe,
    bool SuppliedV1ProductionEligible,
    string ApprovedV2Procedure,
    string ConfiguredProcedure,
    bool V2ContractConfigured,
    bool ApprovedDefinitionSha256Configured,
    bool EhisReadApproved,
    bool DbaApprovalConfigured,
    bool WriteRoleConfigured,
    bool WriteConnectionConfigured,
    bool WriteBackEnabledFlag,
    bool SafeWriteBackEligible,
    string? BlockReason,
    IReadOnlyList<string> SupportedSaveResultStates);
public interface IClinicalExtractionWriteBackService
{
    Task<ClinicalJsonSaveOutcome> Save(Guid subject, RecommendationSnapshot source, ClinicalExportDocument document, CancellationToken ct);
}

/// <summary>Approved EHIS writeback service; supports a shared single database role or an explicit write role with no DDL, model calls, source edits or automatic overwrite.</summary>
public sealed class ClinicalExtractionWriteBackService(IConfiguration configuration, IEhisClinicalExtractionStoredProcedureWriter procedure, IHostEnvironment? environment = null) : IClinicalExtractionWriteBackService
{
    public static readonly IReadOnlyList<string> SupportedResultStates =
        ["Saved", "AlreadySaved", "Disabled", "ReviewRequired", "Unauthorized", "SourceChanged", "SaveConflict", "InvalidExtraction", "DatabaseUnavailable"];

    // Resolves the expected PostgreSQL role for write-back, falling back to the shared
    // EHIS read role when single-role deployment is configured.
    internal static string? EffectiveWriteRole(IConfiguration c) =>
        !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:WriteBack:ExpectedWriteRole"])
            ? c["ClinicalWorkspace:WriteBack:ExpectedWriteRole"]!.Trim()
            : c["ClinicalWorkspace:Ehis:ExpectedReadRole"]?.Trim();

    // Resolves the hospital connection string, falling back to HospitalReadOnly when a
    // dedicated HospitalWriteBack connection is not separately provisioned.
    internal static string? EffectiveWriteConnection(IConfiguration c) =>
        !string.IsNullOrWhiteSpace(c.GetConnectionString("HospitalWriteBack"))
            ? c.GetConnectionString("HospitalWriteBack")
            : c.GetConnectionString("HospitalReadOnly");

    // Evaluates all security, contract, and DBA governance preconditions required before
    // any write-back to EHIS is permitted, returning a structured diagnostic snapshot.
    public static WriteBackCapabilities Capabilities(IConfiguration c)
    {
        string configured = (c["ClinicalWorkspace:WriteBack:Procedure"] ?? "").Trim();
        bool v1Requested = EhisClinicalExtractionStoredProcedureWriter.IsSuppliedV1(configured);
        bool v2Configured = configured == EhisClinicalExtractionStoredProcedureWriter.Name;
        bool exactNoteContractApproved = !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:WriteBack:ExactNoteContractApprovalReference"]);
        bool shaConfigured = c["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"] is { Length: 64 } digest && digest.All(Uri.IsHexDigit);
        bool ehisApproved = EhisRecommendationSource.Approved(c);
        bool enabledFlag = c.GetValue("ClinicalWorkspace:WriteBack:Enabled", false);
        bool dbaApproved = !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:WriteBack:DbaApprovalReference"]);
        bool writeRoleConfigured = !string.IsNullOrWhiteSpace(EffectiveWriteRole(c));
        bool connConfigured = !string.IsNullOrWhiteSpace(EffectiveWriteConnection(c));
        // OP-wide V1 cannot identify an encounter. A single-row observation or legacy approval flag
        // must never switch this workflow back to a procedure that broadcasts by OP number.
        bool eligible = ehisApproved && v2Configured && exactNoteContractApproved && shaConfigured && enabledFlag && dbaApproved && writeRoleConfigured && connConfigured;

        string? blockReason = eligible ? null
            : v1Requested ? $"The supplied update procedure affects all rows for this OP number. Configure {EhisClinicalExtractionStoredProcedureWriter.Name} to save only the selected OP number and encounter note ID."
            : !enabledFlag ? "Hospital write-back is disabled by configuration."
            : !ehisApproved ? "EHIS source mapping and read-only procedure approval are required before write-back."
            : v2Configured && !exactNoteContractApproved ? "Note-specific writeback requires an approved change to the supplied procedure contract and a recorded business approval reference."
            : !v2Configured ? $"Only the exact-note procedure contract {EhisClinicalExtractionStoredProcedureWriter.Name} is eligible for write-back."
            : !shaConfigured ? "Approved procedure definition SHA-256 fingerprint is missing or invalid."
            : !dbaApproved ? "Explicit DBA approval reference is required."
            : !writeRoleConfigured ? "An approved database role (ExpectedWriteRole or ExpectedReadRole) is required."
            : "An approved hospital database connection string (HospitalWriteBack or HospitalReadOnly) is required.";

        return new WriteBackCapabilities(
            SuppliedV1Procedure: EhisClinicalExtractionStoredProcedureWriter.SuppliedV1Name,
            SuppliedV1ExactNoteSafe: false,
            SuppliedV1ProductionEligible: false,
            ApprovedV2Procedure: EhisClinicalExtractionStoredProcedureWriter.Name,
            ConfiguredProcedure: configured,
            V2ContractConfigured: v2Configured,
            ApprovedDefinitionSha256Configured: shaConfigured,
            EhisReadApproved: ehisApproved,
            DbaApprovalConfigured: dbaApproved,
            WriteRoleConfigured: writeRoleConfigured,
            WriteConnectionConfigured: connConfigured,
            WriteBackEnabledFlag: enabledFlag,
            SafeWriteBackEligible: eligible,
            BlockReason: blockReason,
            SupportedSaveResultStates: SupportedResultStates);
    }

    public static bool Enabled(IConfiguration c) => Capabilities(c).SafeWriteBackEligible;
    // Compares two JSON documents for equivalence; optionally ignores exportMetadata.exportedAt
    // so re-saving an identical extraction can safely return AlreadySaved without overwriting.
    private static bool SameDocument(JsonElement a,JsonElement b,bool ignoreGeneratedTime=false)
    {
        if(!ignoreGeneratedTime)return JsonElement.DeepEquals(a,b);
        // Existing hospital JSONB may contain JSON null, scalars or arrays. Preserve it as a conflict.
        if(JsonNode.Parse(a.GetRawText()) is not JsonObject left || JsonNode.Parse(b.GetRawText()) is not JsonObject right)
            return false;
        (left["exportMetadata"] as JsonObject)?.Remove("exportedAt");
        (right["exportMetadata"] as JsonObject)?.Remove("exportedAt");
        return JsonNode.DeepEquals(left,right);
    }
    // Validates schema compliance, governance gates, and Foundry provenance, then executes
    // a locked ReadCommitted transaction invoking the exact-note V2 procedure and verifying
    // both pre-commit and post-commit database state.
    public async Task<ClinicalJsonSaveOutcome> Save(Guid subject,RecommendationSnapshot source,ClinicalExportDocument document,CancellationToken ct)
    {
        string id=document.Extraction.ExtractionId;
        JsonElement json;
        try
        {
            // Hospital writeback remains strictly governed by its approved apollo.clinical-extraction.export.v1 contract.
            var bytes=ClinicalExportFormats.Render(document,"audit-json",configuration.GetValue("ClinicalWorkspace:Export:MaxFileBytes",32*1024*1024));
            json=JsonSerializer.Deserialize<JsonElement>(bytes.Bytes);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException or ExportSizeLimitException)
        {
            return new(new("InvalidExtraction",false,"Canonical extraction JSON failed schema validation; hospital saving was blocked.",id),default);
        }
        ClinicalJsonSaveOutcome Outcome(string status,bool? committed,string detail,JsonElement? saved=null) => new(new(status,committed,detail,id),saved??json);
        var capabilities = Capabilities(configuration);
        if(!capabilities.SafeWriteBackEligible)
            return Outcome("Disabled",false,EhisClinicalExtractionStoredProcedureWriter.IsSuppliedV1(capabilities.ConfiguredProcedure)
                ? capabilities.BlockReason!
                : "Hospital saving is blocked: explicit DBA approval and write-back configuration are required.");
        if(!OpNumberContract.IsValid(source.OpNumber) || string.IsNullOrWhiteSpace(source.OpNoteId)
            || source.SourceSystem!=EhisRecommendationSource.SystemName || source.SourceStoreIdentity is null || source.SourceReaderRole!=configuration["ClinicalWorkspace:Ehis:ExpectedReadRole"] || source.Identity()!=document.Source)
            return Outcome("InvalidExtraction",false,"The extraction is not bound to the approved EHIS source.");
        if(document.Extraction.Provider is not ("MicrosoftFoundry" or "foundry") || document.Extraction.PersistedProvenance.InferenceExecuted!=true || document.Extraction.PersistedProvenance.FallbackTriggered==true)
            return Outcome("InvalidExtraction",false,"Only the persisted Foundry execution is eligible for hospital saving.");
        if(document.FollowUps is null || document.CareAdvice is null || document.OtherRecommendations is null)
            return Outcome("InvalidExtraction",false,"All five clinical categories are required for hospital saving.");
        if(document.Extraction.VerificationStatus=="partially_verified" && !configuration.GetValue("ClinicalWorkspace:WriteBack:AllowPartiallyVerified",false))
            return Outcome("ReviewRequired",false,"Policy requires clinical review before hospital saving.");
        string schema=EhisRecommendationSource.Schema(configuration);string? view=EhisRecommendationSource.OptionalView(configuration);
        bool? committed=false;
        try
        {
            bool disableCertVerification = Configuration.PostgresConnectionPolicy.DisableCertificateVerificationInDevelopment(configuration, environment);
            var connectionSettings=new NpgsqlConnectionStringBuilder(Configuration.PostgresConnectionPolicy.Normalize(EffectiveWriteConnection(configuration)!, disableCertVerification)) {IncludeErrorDetail=false,LogParameters=false,PersistSecurityInfo=false,Timeout=5,CommandTimeout=10};
            await using var connection=new NpgsqlConnection(connectionSettings.ConnectionString);await connection.OpenAsync(ct);
            await using var tx=await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await using(var settings=new NpgsqlCommand("SET LOCAL TIME ZONE 'UTC'; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='10s'",connection,tx))await settings.ExecuteNonQueryAsync(ct);
            // Enforce least-privilege writer identity: exact configured role, no superuser, no RLS bypass.
            await using(var role=new NpgsqlCommand("SELECT current_user,rolsuper,rolbypassrls FROM pg_roles WHERE rolname=current_user",connection,tx)) {
                await using var r=await role.ExecuteReaderAsync(ct);await r.ReadAsync(ct);
                if(r.GetString(0)!=EffectiveWriteRole(configuration) || r.GetBoolean(1) || r.GetBoolean(2))
                    return Outcome("Unauthorized",false,"The write connection does not use the approved restricted role.");
            }
            if(await EhisRecommendationSource.StoreIdentity(connection,tx,schema,ct)!=source.SourceStoreIdentity)
                return Outcome("Unauthorized",false,"The writer targets a different source store.");
            await EhisRecommendationSource.VerifyTable(connection,tx,schema,true,ct);
            // CURRENT_TIMESTAMP is fixed at transaction start. Match the destination type and precision,
            // then retain this value for both transactional and post-COMMIT timestamp verification.
            string expectedUpdatedAt;
            await using(var timestampType=new NpgsqlCommand("SELECT udt_name,datetime_precision FROM information_schema.columns WHERE table_schema=@schema AND table_name='opemrnotes_nlp' AND column_name='updateddate'",connection,tx))
            {
                timestampType.Parameters.AddWithValue("schema",schema.Trim('"'));
                string type;int precision;
                await using(var r=await timestampType.ExecuteReaderAsync(ct))
                {
                    if(!await r.ReadAsync(ct))throw EhisRecommendationSource.Unverified();
                    type=r.GetString(0);precision=r.GetInt32(1);
                    if(type is not ("timestamp" or "timestamptz") || precision is <0 or >6 || await r.ReadAsync(ct))throw EhisRecommendationSource.Unverified();
                }
                await using var stamp=new NpgsqlCommand($"SELECT CAST(CURRENT_TIMESTAMP AS pg_catalog.{type}({precision}))",connection,tx);
                expectedUpdatedAt=EhisRecommendationSource.Timestamp((await stamp.ExecuteScalarAsync(ct))!) ?? throw EhisRecommendationSource.Unverified();
            }
            // The writer must be restricted to the approved output columns (ai_extraction_fields, updateddate), never source message updates or broad DML.
            await using(var rights=new NpgsqlCommand("""
                SELECT has_column_privilege(current_user,@table,'ai_extraction_fields','UPDATE')
                  AND has_column_privilege(current_user,@table,'updateddate','UPDATE')
                  AND NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid=to_regclass(@table) AND attnum>0 AND NOT attisdropped
                    AND attname NOT IN ('ai_extraction_fields','updateddate') AND has_column_privilege(current_user,@table,attnum,'UPDATE'))
                  AND NOT has_table_privilege(current_user,@table,'INSERT,DELETE,TRUNCATE')
                """,connection,tx)) {
                rights.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");if(await rights.ExecuteScalarAsync(ct) is not true)return Outcome("Unauthorized",false,"Hospital write permissions exceed the approved JSONB and updateddate column boundary.");
            }
            if(view is not null && !await EhisRecommendationSource.Entitled(connection,tx,schema,view,subject,source.Uhid,source.OpNumber,source.OpNoteId,ct))
                return Outcome("Unauthorized",false,"The selected source row is not authorized on the target database.");
            // Helper to read the exact target note row (optionally with FOR UPDATE lock) and verify uniqueness.
            async Task<(string Text,string? Updated,JsonElement? Json)?> Read(NpgsqlTransaction? transaction,bool locked)
            {
                await using var cmd=new NpgsqlCommand($"SELECT message::text,updateddate,ai_extraction_fields FROM {schema}.opemrnotes_nlp WHERE id::text=@id AND opnumber::text=@op"+(locked?" FOR UPDATE":""),connection,transaction);
                cmd.Parameters.AddWithValue("id",source.OpNoteId);cmd.Parameters.AddWithValue("op",source.OpNumber);await using var r=await cmd.ExecuteReaderAsync(ct);
                if(!await r.ReadAsync(ct))return null;
                var row=(r.IsDBNull(0)?"":r.GetString(0),EhisRecommendationSource.Timestamp(r.GetValue(1)),r.IsDBNull(2)?(JsonElement?)null:JsonSerializer.Deserialize<JsonElement>(r.GetString(2)));
                if(await r.ReadAsync(ct))throw EhisRecommendationSource.Unverified();return row;
            }
            string expectedRaw=source.SourceRawMessage ?? source.Recommendations;
            bool MatchesBefore((string Text,string? Updated,JsonElement? Json) row) =>
                row.Text==expectedRaw && row.Updated==source.SourceUpdatedAt
                && "ehis.content.v2:"+EhisRecommendationSource.Version(source.OpNoteId,source.OpNumber,EmrHash.Text(row.Text),null,source.SourceStoreIdentity)==source.SourceVersion;
            bool MatchesAfter((string Text,string? Updated,JsonElement? Json) row, string expectedStatus, string? priorUpdated) =>
                row.Text==expectedRaw
                && row.Updated==(expectedStatus=="Saved" ? expectedUpdatedAt : priorUpdated);
            // Lock the target row, re-check entitlement after lock acquisition, and confirm source text
            // and updateddate have not drifted since the extraction snapshot was captured.
            var original=await Read(tx,true);
            if(original is null)return Outcome("Unauthorized",false,"Source note not found or access is not authorized.");
            if(view is not null && !await EhisRecommendationSource.Entitled(connection,tx,schema,view,subject,source.Uhid,source.OpNumber,source.OpNoteId,ct))
                return Outcome("Unauthorized",false,"Source authorization changed while obtaining the row lock.");
            if(!MatchesBefore(original.Value))return Outcome("SourceChanged",false,"The source changed after extraction. Reload the note before saving.");
            string status="Saved";JsonElement expected=json;
            // Preserve existing JSONB: identical content yields AlreadySaved; any difference blocks as SaveConflict.
            if(original.Value.Json is { } existing)
            {
                if(!SameDocument(existing,json,true))return Outcome("SaveConflict",false,"A different extraction or saved fact version already exists. No result was overwritten.");
                ClinicalExportFormats.ValidateJson(JsonNode.Parse(existing.GetRawText())!);expected=existing;status="AlreadySaved";
            }
            // Invoke the pinned V2 stored procedure and verify exact status, row count, and in-transaction read-back.
            var call = await procedure.Execute(connection, tx, schema, subject, source, expected, ct);
            if (call.Status == "SourceChanged")
                return Outcome("SourceChanged",false,"The exact-note procedure detected that the source changed. Reload the note before saving.");
            if (call != (status, status == "Saved" ? 1 : 0))
                return Outcome("SaveConflict",false,"The exact-note procedure did not confirm the expected operation and row count.");
            var readBack=await Read(tx,false);
            if(readBack is null || !MatchesAfter(readBack.Value, status, original.Value.Updated) || readBack.Value.Json is not { } stored || !SameDocument(stored,expected))
                return Outcome("SaveConflict",false,"Source, JSON or updateddate read-back verification failed; the transaction was rolled back.");
            committed=null;await tx.CommitAsync(ct);committed=true;
            // Confirm visibility after COMMIT; do not claim success on an uncertain commit/read-back outcome.
            var visible=await Read(null,false);
            if(visible?.Json is not { } confirmed || !MatchesAfter(visible.Value, status, original.Value.Updated) || !SameDocument(confirmed,expected))
                return Outcome("SaveConflict",true,"Commit completed, but the final source/result read-back needs review.");
            return Outcome(status,true,status=="Saved"?"Hospital JSONB save committed and read-back verified.":"The same extraction was already saved; no update was issued.",confirmed);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
        catch(PostgresException error) when(error.SqlState=="42501")
        {
            return Outcome("Unauthorized",committed,"The approved write role lacks access to this exact source store or JSONB column.");
        }
        catch(Exception error) when(error is NpgsqlException or TimeoutException or InvalidOperationException or JsonException or Apollo.Backend.Clinical.ClinicalExtractionException)
        {
            return Outcome("DatabaseUnavailable",committed,"Hospital save confirmation is unavailable. JSON download is separate; do not assume the hospital save succeeded.");
        }
    }
}
