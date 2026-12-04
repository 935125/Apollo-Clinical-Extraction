using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Npgsql;

namespace Apollo.Backend.Workspace;

/// <summary>Explicit opt-in adapter. Never substitutes ehis.message for wards.recommendations implicitly.</summary>
public sealed class EhisRecommendationSource(IConfiguration configuration) : IRecommendationSource
{
    public const string SystemName = "ehis.opemrnotes_nlp";
    public static ClinicalExtractionException Unverified() => new("EHIS_SOURCE_NOT_VERIFIED",503,"The EHIS source procedure, note identity and entitlement mapping require DBA approval.");
    public static string Schema(IConfiguration c) => Identifier(c["ClinicalWorkspace:Ehis:Schema"] ?? "ehis");
    public static string View(IConfiguration c) => Identifier(c["ClinicalWorkspace:Ehis:AccessView"] ?? "apollo_clinical_access");
    private static string Identifier(string s) => Regex.IsMatch(s,"^[a-z_][a-z0-9_]*$",RegexOptions.CultureInvariant) ? '"'+s+'"' : throw Unverified();
    public static bool Approved(IConfiguration c) => c["ClinicalWorkspace:SourceKind"] == "EhisProcedure"
        && c.GetValue("ClinicalWorkspace:Ehis:MappingApproved",false) && c.GetValue("ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved",false)
        && !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:Ehis:ApprovalReference"])
        && !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:Ehis:ExpectedReadRole"]);
    public static string? Timestamp(object value) => value is DBNull ? null : value is DateTime dt ? dt.ToString("O",CultureInfo.InvariantCulture) : throw Unverified();
    public static string Version(string id,string op,string hash,string? updated,string storeIdentity) => "ehis.v1:"+EmrHash.Text(JsonSerializer.Serialize(new[]{SystemName,storeIdentity,id,op,hash,updated}));
    public static async Task<string> StoreIdentity(NpgsqlConnection c,NpgsqlTransaction? tx,string schema,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("SELECT current_database(),inet_server_addr()::text,inet_server_port(),to_regclass(@table)::oid::text",c,tx);
        cmd.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");await using var r=await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);return EmrHash.Text(JsonSerializer.Serialize(Enumerable.Range(0,4).Select(i=>r.IsDBNull(i)?null:Convert.ToString(r.GetValue(i),CultureInfo.InvariantCulture))));
    }
    public static async Task<bool> Entitled(NpgsqlConnection c,NpgsqlTransaction tx,string schema,string view,Guid subject,string uhid,string op,string id,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand($"SELECT count(*)=1 FROM {schema}.{view} WHERE subject_id=@subject AND uhid=@uhid AND opnumber=@op AND opnote_id=@id",c,tx);
        cmd.Parameters.AddWithValue("subject",subject);cmd.Parameters.AddWithValue("uhid",uhid);cmd.Parameters.AddWithValue("op",op);cmd.Parameters.AddWithValue("id",id);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
    public static async Task VerifyTable(NpgsqlConnection c,NpgsqlTransaction tx,string schema,bool outputColumn,CancellationToken ct)
    {
        var columns=new Dictionary<string,string>();
        await using(var cmd=new NpgsqlCommand("SELECT column_name,udt_name FROM information_schema.columns WHERE table_schema=@schema AND table_name='opemrnotes_nlp'",c,tx))
        {
            cmd.Parameters.AddWithValue("schema",schema.Trim('"'));await using var r=await cmd.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))columns[r.GetString(0)]=r.GetString(1);
        }
        if (!new[]{"id","opnumber","message","createddate","updateddate"}.All(columns.ContainsKey)
            || columns["id"] is not ("int4" or "int8" or "uuid" or "text" or "varchar")
            || columns["opnumber"] is not ("text" or "varchar") || columns["message"] is not ("text" or "varchar")
            || columns["createddate"] is not ("timestamp" or "timestamptz") || columns["updateddate"] is not ("timestamp" or "timestamptz")
            || outputColumn && columns.GetValueOrDefault("ai_extraction_fields")!="jsonb") throw Unverified();
        await using var unique=new NpgsqlCommand("""
            SELECT EXISTS(SELECT 1 FROM pg_index i JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attname='id'
            WHERE i.indrelid=to_regclass(@table) AND i.indisunique AND i.indisvalid AND i.indpred IS NULL AND i.indexprs IS NULL AND i.indnkeyatts=1 AND i.indkey[0]=a.attnum)
            """,c,tx);unique.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");
        if(!(bool)(await unique.ExecuteScalarAsync(ct))!) throw Unverified();
    }
    private async Task<(NpgsqlConnection C,NpgsqlTransaction Tx,string Schema,string View)> Open(CancellationToken ct)
    {
        if(!Approved(configuration))throw Unverified();
        var settings=new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("HospitalReadOnly") ?? throw Unverified()) {IncludeErrorDetail=false,LogParameters=false,PersistSecurityInfo=false,Timeout=5,CommandTimeout=10};
        var c=new NpgsqlConnection(settings.ConnectionString);
        try {
            await c.OpenAsync(ct);var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'UTC'; SET LOCAL statement_timeout='10s'",c,tx);await setup.ExecuteNonQueryAsync(ct);
            await using(var role=new NpgsqlCommand("SELECT current_user,rolsuper,rolbypassrls FROM pg_roles WHERE rolname=current_user",c,tx)) {
                await using var r=await role.ExecuteReaderAsync(ct);await r.ReadAsync(ct);
                if(r.GetString(0)!=configuration["ClinicalWorkspace:Ehis:ExpectedReadRole"] || r.GetBoolean(1) || r.GetBoolean(2))throw Unverified();
            }
            // Read-only account must hold zero UPDATE privileges on any column (including ai_extraction_fields and message) and no DML privileges.
            await using(var rights=new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid=to_regclass(@table) AND attnum>0 AND NOT attisdropped AND has_column_privilege(current_user,@table,attnum,'UPDATE')) OR has_table_privilege(current_user,@table,'INSERT,DELETE,TRUNCATE')",c,tx)) {
                rights.Parameters.AddWithValue("table",Schema(configuration)+".opemrnotes_nlp");if(await rights.ExecuteScalarAsync(ct) is not false)throw Unverified();
            }
            await VerifyTable(c,tx,Schema(configuration),false,ct);return(c,tx,Schema(configuration),View(configuration));
        } catch { await c.DisposeAsync();throw; }
    }
    private static async Task<T> Guard<T>(Func<Task<T>> operation)
    {
        try {return await operation();}
        catch(Exception error) when(error is NpgsqlException or TimeoutException or InvalidOperationException or InvalidCastException or FormatException)
        {
            // Procedure/driver errors can contain clinical values. Do not pass them to generic HTTP exception logging.
            throw Unverified();
        }
    }
    public Task<PatientVisits?> Search(Guid subject,string uhid,CancellationToken ct) => Guard(()=>SearchCore(subject,uhid,ct));
    private async Task<PatientVisits?> SearchCore(Guid subject,string uhid,CancellationToken ct)
    {
        var d=await Open(ct);await using var c=d.C;await using var tx=d.Tx;
        await using var cmd=new NpgsqlCommand($"SELECT DISTINCT opnumber,opnote_id,visit_date FROM {d.Schema}.{d.View} WHERE subject_id=@subject AND uhid=@uhid ORDER BY visit_date DESC,opnumber,opnote_id",c,tx);
        cmd.Parameters.AddWithValue("subject",subject);cmd.Parameters.AddWithValue("uhid",uhid);await using var r=await cmd.ExecuteReaderAsync(ct);
        bool authorized=false;var visits=new List<OpRecord>();
        while(await r.ReadAsync(ct))
        {
            authorized=true;
            if(!r.IsDBNull(0) && !r.IsDBNull(1) && !r.IsDBNull(2))
                visits.Add(new(r.GetString(0),r.GetString(1),r.GetFieldValue<DateTimeOffset>(2)));
        }
        return authorized ? new(uhid,visits) : null;
    }
    public Task<RecommendationSnapshot?> Load(Guid subject,string uhid,string opNumber,string opNoteId,CancellationToken ct) => Guard(()=>LoadCore(subject,uhid,opNumber,opNoteId,ct));
    private async Task<RecommendationSnapshot?> LoadCore(Guid subject,string uhid,string opNumber,string opNoteId,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(opNumber)||opNumber.Length>50)throw Unverified();
        var d=await Open(ct);await using var c=d.C;await using var tx=d.Tx;
        if(!await Entitled(c,tx,d.Schema,d.View,subject,uhid,opNumber,opNoteId,ct))return null;
        DateTimeOffset visit;
        await using(var cmd=new NpgsqlCommand($"SELECT visit_date FROM {d.Schema}.{d.View} WHERE subject_id=@subject AND uhid=@uhid AND opnumber=@op AND opnote_id=@id",c,tx)) {
            cmd.Parameters.AddWithValue("subject",subject);cmd.Parameters.AddWithValue("uhid",uhid);cmd.Parameters.AddWithValue("op",opNumber);cmd.Parameters.AddWithValue("id",opNoteId);await using var r=await cmd.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct) || r.IsDBNull(0))return null;
            visit=r.GetFieldValue<DateTimeOffset>(0);
        }
        // Reject ambiguous overloads, SECURITY DEFINER, wrong parameter modes and unreviewed signatures. The READ ONLY transaction is also enforced by PostgreSQL.
        await using(var meta=new NpgsqlCommand("""
            SELECT count(*)=1 AND bool_and(p.prokind='p' AND NOT p.prosecdef AND has_function_privilege(current_user,p.oid,'EXECUTE')
                AND p.pronargs=2 AND p.proargtypes[0] IN (25,1043) AND p.proargtypes[1]=1790
                AND p.proargmodes=ARRAY['i','b']::"char"[])
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=@schema AND p.proname='sp_get_opemrnotes_nlp'
            """,c,tx)) {meta.Parameters.AddWithValue("schema",d.Schema.Trim('"'));if(await meta.ExecuteScalarAsync(ct) is not true)throw Unverified();}
        string cursor="apollo_"+Guid.NewGuid().ToString("N");
        await using(var call=new NpgsqlCommand($"CALL {d.Schema}.sp_get_opemrnotes_nlp(@op,@cursor)",c,tx)) {
            call.Parameters.Add(new("op",NpgsqlTypes.NpgsqlDbType.Varchar){Value=opNumber});call.Parameters.Add(new("cursor",NpgsqlTypes.NpgsqlDbType.Refcursor){Value=cursor});
            var returned=await call.ExecuteScalarAsync(ct);
            if(returned is not string returnedCursor || !string.Equals(returnedCursor,cursor,StringComparison.Ordinal))throw Unverified();
        }
        string? text=null,updated=null;int matches=0;
        // Identifier is generated internally and verified against the INOUT return, never supplied by the caller.
        await using(var fetch=new NpgsqlCommand($"FETCH ALL FROM \"{cursor}\"",c,tx))
        await using(var r=await fetch.ExecuteReaderAsync(ct)) {
            if(r.FieldCount!=5 || !new[]{"id","opnumber","message","createddate","updateddate"}.SequenceEqual(Enumerable.Range(0,5).Select(r.GetName)))throw Unverified();
            var identities=new HashSet<string>();
            while(await r.ReadAsync(ct)) {
                string id=Convert.ToString(r.GetValue(0),CultureInfo.InvariantCulture) ?? throw Unverified();
                if(r.GetString(1)!=opNumber || !identities.Add(id))throw Unverified();
                if(id!=opNoteId)continue;
                matches++;text=r.IsDBNull(2)?"":r.GetString(2);updated=Timestamp(r.GetValue(4));
            }
        }
        await using(var close=new NpgsqlCommand($"CLOSE \"{cursor}\"",c,tx)) await close.ExecuteNonQueryAsync(ct);
        if(matches!=1 || text is null)throw Unverified();
        string store=await StoreIdentity(c,tx,d.Schema,ct),hash=EmrHash.Text(text);
        await tx.CommitAsync(ct);
        return new(uhid,opNumber,opNoteId,visit,text,hash,Version(opNoteId,opNumber,hash,updated,store),SourceSystem:SystemName,SourceUpdatedAt:updated,SourceStoreIdentity:store,SourceReaderRole:configuration["ClinicalWorkspace:Ehis:ExpectedReadRole"]);
    }
}
