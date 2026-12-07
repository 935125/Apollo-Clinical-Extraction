// ============================================================================
// SuppliedEhisWriteBack.cs — Historical V1 OP-Wide EHIS Write-Back Adapter
//
// Retained for historical reference and regression testing of the originally
// supplied OP-wide stored procedure (sp_update_opemrnotes_nlp_ai_extraction).
// Production capability checks block V1 because updating by OP number alone
// cannot guarantee single-note targeting; this adapter adds Serializable
// isolation, single-row cardinality guards, and pre/post-COMMIT read-back checks.
// ============================================================================
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Emr;
using Npgsql;

namespace Apollo.Backend.Workspace;

/// <summary>Historical V1 adapter. Production capability checks and the procedure writer reject V1.</summary>
internal static class SuppliedEhisWriteBack
{
    private const string PolicyMessage = "The supplied update procedure affects all rows for this OP number. Writeback is blocked because the source policy requires approval; extraction and review of the selected note remain available.";
    // Executes the guarded V1 write-back flow inside a Serializable transaction: verifies role,
    // store identity, column-only privileges, single-row OP cardinality, and read-back equality.
    internal static async Task<ClinicalJsonSaveOutcome> Save(IConfiguration configuration, IEhisClinicalExtractionStoredProcedureWriter procedure,
        Guid subject, RecommendationSnapshot source, JsonElement json, string extractionId, CancellationToken ct)
    {
        ClinicalJsonSaveOutcome Outcome(string status, bool? committed, string detail, JsonElement? stored=null) =>
            new(new(status,committed,detail,extractionId),stored??json);
        bool? committed=false;
        try
        {
            if(!OpNumberContract.IsValid(source.OpNumber) || EmrHash.Text(source.Recommendations)!=source.SourceHash)
                return Outcome("InvalidExtraction",false,"The selected source identity is invalid.");
            string schema=EhisRecommendationSource.Schema(configuration),view=EhisRecommendationSource.View(configuration);
            var settings=new NpgsqlConnectionStringBuilder(Configuration.PostgresConnectionPolicy.Normalize(ClinicalExtractionWriteBackService.EffectiveWriteConnection(configuration)!))
                { IncludeErrorDetail=false,LogParameters=false,PersistSecurityInfo=false,Timeout=5,CommandTimeout=10 };
            await using var connection=new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync(ct);
            // Predicate reads and UPDATE use one snapshot, including concurrent insertions of matching OP rows.
            // No retrieval transaction or row lock is held while calling the external AI service.
            await using var tx=await connection.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await using(var setup=new NpgsqlCommand("SET LOCAL TIME ZONE 'UTC'; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='10s'",connection,tx))
                await setup.ExecuteNonQueryAsync(ct);
            // Confirm the connected writer role, target database identity, table shape, and
            // strict UPDATE-only grants on ai_extraction_fields and updateddate.
            await using(var role=new NpgsqlCommand("SELECT current_user=@role AND NOT rolsuper AND NOT rolbypassrls FROM pg_roles WHERE rolname=current_user",connection,tx))
            {
                role.Parameters.AddWithValue("role",ClinicalExtractionWriteBackService.EffectiveWriteRole(configuration)!);
                if(await role.ExecuteScalarAsync(ct) is not true)return Outcome("Unauthorized",false,"The approved writer role is required.");
            }
            if(await EhisRecommendationSource.StoreIdentity(connection,tx,schema,ct)!=source.SourceStoreIdentity)
                return Outcome("Unauthorized",false,"The writer targets a different source store.");
            await EhisRecommendationSource.VerifyTable(connection,tx,schema,true,ct);
            await using(var rights=new NpgsqlCommand("""
                SELECT has_column_privilege(current_user,@table,'ai_extraction_fields','UPDATE')
                  AND has_column_privilege(current_user,@table,'updateddate','UPDATE')
                  AND NOT EXISTS(SELECT 1 FROM pg_attribute WHERE attrelid=to_regclass(@table) AND attnum>0 AND NOT attisdropped
                    AND attname NOT IN ('ai_extraction_fields','updateddate') AND has_column_privilege(current_user,@table,attnum,'UPDATE'))
                  AND NOT has_table_privilege(current_user,@table,'INSERT,DELETE,TRUNCATE')
                """,connection,tx))
            {
                rights.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");
                if(await rights.ExecuteScalarAsync(ct) is not true)return Outcome("Unauthorized",false,"The writer must update only JSONB and updateddate, as required by the supplied procedure.");
            }
            async Task<List<(string Id,string? Text,string? Updated,JsonElement? Json)>> Read(NpgsqlTransaction? transaction,bool locked)
            {
                var rows=new List<(string,string?,string?,JsonElement?)>();
                await using var cmd=new NpgsqlCommand($"SELECT id::text,message::text,updateddate,ai_extraction_fields FROM {schema}.opemrnotes_nlp WHERE opnumber=@op ORDER BY id::text"+(locked?" FOR UPDATE":""),connection,transaction);
                cmd.Parameters.AddWithValue("op",NpgsqlTypes.NpgsqlDbType.Varchar,source.OpNumber);
                await using var reader=await cmd.ExecuteReaderAsync(ct);
                while(await reader.ReadAsync(ct)) rows.Add((reader.GetString(0),reader.IsDBNull(1)?null:reader.GetString(1),
                    EhisRecommendationSource.Timestamp(reader.GetValue(2)),reader.IsDBNull(3)?null:JsonSerializer.Deserialize<JsonElement>(reader.GetString(3))));
                return rows;
            }
            // Lock all rows for this OP number to enforce that exactly one unchanged, entitled row exists.
            var before=await Read(tx,true);
            if(before.Count==0)return Outcome("SourceChanged",false,"No rows match this OP number. No update was issued.");
            string expectedRaw=source.SourceRawMessage ?? source.Recommendations;
            var selected=before.SingleOrDefault(r=>r.Id==source.OpNoteId);
            if(selected.Id is null || selected.Text!=expectedRaw)
                return Outcome("SourceChanged",false,"The selected source row changed after extraction. Reload before saving.");
            if(before.Any(r=>r.Text!=expectedRaw))return Outcome("ReviewRequired",false,PolicyMessage+" Matching rows contain different messages.");
            // Identical-message broadcasting is also a separate decision. No flag bypasses this cardinality guard.
            if(before.Count!=1)return Outcome("ReviewRequired",false,PolicyMessage+" Broadcasting to multiple rows has not been approved.");
            var original=before[0];
            if(original.Id!=source.OpNoteId || !await EhisRecommendationSource.Entitled(connection,tx,schema,view,subject,source.Uhid,source.OpNumber,source.OpNoteId,ct))
                return Outcome("Unauthorized",false,"The selected source row is not authorized.");
            // Preserve existing JSONB: identical payloads return AlreadySaved; conflicting payloads abort.
            if(original.Json is { } existing)
            {
                var a=JsonNode.Parse(existing.GetRawText())!;var b=JsonNode.Parse(json.GetRawText())!;
                if(a is JsonObject && b is JsonObject)
                {
                    a["exportMetadata"]?.AsObject().Remove("exportedAt");b["exportMetadata"]?.AsObject().Remove("exportedAt");
                    if(JsonNode.DeepEquals(a,b))
                    {
                        await tx.CommitAsync(ct);
                        return Outcome("AlreadySaved",true,"The same extraction is already committed. No update was issued.",existing);
                    }
                }
                return Outcome("SaveConflict",false,"An existing extraction was preserved. Replacement requires an approved policy.");
            }
            if(original.Updated!=source.SourceUpdatedAt)return Outcome("SourceChanged",false,"The source changed after extraction. Reload before saving.");
            // Execute the procedure, verify in-transaction read-back, commit, and verify post-commit visibility.
            await procedure.Execute(connection,tx,schema,subject,source,json,ct);
            var after=await Read(tx,false);
            if(after.Count!=1 || after[0].Id!=original.Id || after[0].Text!=original.Text || after[0].Json is not { } stored || !JsonElement.DeepEquals(stored,json))
                return Outcome("SaveConflict",false,"The affected rows or JSONB readback did not match. The transaction was rolled back.");
            committed=null;await tx.CommitAsync(ct);committed=true;
            var visible=await Read(null,false);
            if(visible.Count!=1 || visible[0].Id!=original.Id || visible[0].Text!=original.Text || visible[0].Json is not { } confirmed || !JsonElement.DeepEquals(confirmed,json))
                return Outcome("SaveConflict",true,"Commit completed, but affected-row verification requires review.");
            return Outcome("Saved",true,"Hospital JSONB save committed and verified for the single matching source row.",confirmed);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(PostgresException error) when(error.SqlState=="42501") {return Outcome("Unauthorized",committed,"The approved writer lacks a required privilege.");}
        catch(PostgresException error) when(error.SqlState=="40001") {return Outcome("SourceChanged",committed,"Concurrent data changed. Reload the selected source before retrying; no automatic replay was issued.");}
        catch(Exception error) when(error is NpgsqlException or TimeoutException or InvalidOperationException or JsonException or Clinical.ClinicalExtractionException)
        {return Outcome("DatabaseUnavailable",committed,"Hospital save confirmation is unavailable. Do not assume that the save succeeded.");}
    }
}
