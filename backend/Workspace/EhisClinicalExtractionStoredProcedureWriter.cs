// ============================================================================
// EhisClinicalExtractionStoredProcedureWriter.cs — Pinned EHIS V2 Procedure Writer
//
// Executes the exact-note PostgreSQL stored procedure (sp_update_opemrnotes_nlp_ai_extraction_v2)
// inside an active write-back transaction. Before calling CALL, inspects pg_proc to verify
// exact argument signature, constrained/pinned SECURITY DEFINER ownership, restricted PUBLIC execute ACLs,
// and DBA-approved SHA-256 function definition hash; fails closed on any mismatch.
// ============================================================================
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Workspace;

public interface IEhisClinicalExtractionStoredProcedureWriter
{
    Task<(string Status, int Rows)> Execute(NpgsqlConnection connection, NpgsqlTransaction transaction, string schema,
        Guid subject, RecommendationSnapshot note, JsonElement canonical, CancellationToken ct);
}

public sealed class EhisClinicalExtractionStoredProcedureWriter(IConfiguration configuration) : IEhisClinicalExtractionStoredProcedureWriter
{
    // Legacy OP-wide V1 routine name (blocked in production) vs. approved exact-note V2 routine name.
    public const string SuppliedV1Name = "sp_update_opemrnotes_nlp_ai_extraction";
    public const string Name = "sp_update_opemrnotes_nlp_ai_extraction_v2";
    public static bool IsSuppliedV1(string? procedureName) =>
        string.Equals(procedureName?.Trim(), SuppliedV1Name, StringComparison.OrdinalIgnoreCase);

    // Verifies the V2 procedure catalog metadata and SHA-256 definition fingerprint, then invokes
    // the routine with strongly typed casts and validates its exact 2-column OUT receipt.
    public async Task<(string Status, int Rows)> Execute(NpgsqlConnection connection, NpgsqlTransaction transaction, string schema,
        Guid subject, RecommendationSnapshot note, JsonElement canonical, CancellationToken ct)
    {
        if (configuration["ClinicalWorkspace:WriteBack:Procedure"]?.Trim() != Name)
            throw EhisRecommendationSource.Unverified();
        await EhisDatabaseAuthorization.Verify(configuration,connection,transaction,schema,subject,ct);
        // Read the native ID and timestamp types from the same table that was locked and bound to the persisted source.
        // The DBA pins the inspected function definition including schema. An overload or a different definition fails closed.
        const string metadata = """
            SELECT id_type.typname, version_type.typname,
                   encode(sha256(convert_to(pg_get_functiondef(p.oid),'UTF8')),'hex'),
                   p.prokind='p' AND p.prosecdef AND has_function_privilege(current_user,p.oid,'EXECUTE')
                   AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                                   WHERE a.grantee=0 AND a.privilege_type='EXECUTE')
                   AND p.proallargtypes=ARRAY[id_col.atttypid,'varchar'::regtype,'uuid'::regtype,'text'::regtype,
                        'text'::regtype,ver_col.atttypid,'jsonb'::regtype,'text'::regtype,'integer'::regtype]::oid[]
                   AND p.proargmodes=ARRAY['i','i','i','i','i','i','i','o','o']::"char"[]
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            JOIN pg_attribute id_col ON id_col.attrelid=to_regclass(@table) AND id_col.attname='id' AND NOT id_col.attisdropped
            JOIN pg_attribute ver_col ON ver_col.attrelid=id_col.attrelid AND ver_col.attname='updateddate' AND NOT ver_col.attisdropped
            JOIN pg_type id_type ON id_type.oid=id_col.atttypid AND id_type.typnamespace='pg_catalog'::regnamespace
            JOIN pg_type version_type ON version_type.oid=ver_col.atttypid AND version_type.typnamespace='pg_catalog'::regnamespace
            WHERE n.nspname=@schema AND p.proname=@procedure
            """;
        await using var inspect = new NpgsqlCommand(metadata, connection, transaction);
        inspect.Parameters.AddWithValue("schema", schema.Trim('"'));
        inspect.Parameters.AddWithValue("table", schema + ".opemrnotes_nlp");
        inspect.Parameters.AddWithValue("procedure", Name);
        string idType, versionType;
        await using (var reader = await inspect.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct) || !reader.GetBoolean(3) ||
                !string.Equals(reader.GetString(2), configuration["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"], StringComparison.OrdinalIgnoreCase))
                throw EhisRecommendationSource.Unverified();
            idType = reader.GetString(0);
            versionType = reader.GetString(1);
            if (idType is not ("text" or "varchar" or "int4" or "int8" or "uuid") ||
                versionType is not ("timestamp" or "timestamptz") || await reader.ReadAsync(ct))
                throw EhisRecommendationSource.Unverified();
        }
        // A null destination is the only writable state. Existing identical documents return AlreadySaved and zero rows.
        await using var call = new NpgsqlCommand(
            $"CALL {schema}.{Name}(CAST(@id AS pg_catalog.{idType}),@op,@subject,@uhid,@message,CAST(@version AS pg_catalog.{versionType}),@document,NULL,NULL)",
            connection, transaction);
        call.Parameters.AddWithValue("id", NpgsqlDbType.Text, note.OpNoteId);
        call.Parameters.AddWithValue("op", NpgsqlDbType.Varchar, note.OpNumber);
        call.Parameters.AddWithValue("subject", NpgsqlDbType.Uuid, subject);
        call.Parameters.AddWithValue("uhid", NpgsqlDbType.Text, note.Uhid);
        call.Parameters.AddWithValue("message", NpgsqlDbType.Text, note.SourceRawMessage ?? note.Recommendations);
        call.Parameters.AddWithValue("version", NpgsqlDbType.Text, (object?)note.SourceUpdatedAt ?? DBNull.Value);
        call.Parameters.AddWithValue("document", NpgsqlDbType.Jsonb, canonical.GetRawText());
        await using var result = await call.ExecuteReaderAsync(ct);
        // Ensure the OUT parameters match the exact contract (operation_status, affected_rows) with a single result row.
        if (result.FieldCount != 2 || result.GetName(0) != "operation_status" || result.GetName(1) != "affected_rows" ||
            !await result.ReadAsync(ct)) throw EhisRecommendationSource.Unverified();
        var receipt = (result.GetString(0), result.GetInt32(1));
        if (await result.ReadAsync(ct) || await result.NextResultAsync(ct)) throw EhisRecommendationSource.Unverified();
        return receipt;
    }
}
