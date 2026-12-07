// ============================================================================
// EhisRecommendationSource.cs — Read-Only EHIS Clinical Note Adapter
//
// Connects to the hospital EHIS PostgreSQL database using strictly READ ONLY
// RepeatableRead transactions and an approved low-privilege read role. Verifies
// table schema, unique note ID index, read procedure metadata (sp_get_opemrnotes_nlp),
// optional clinician entitlement view, and cross-checks cursor output against the
// underlying opemrnotes_nlp row before constructing a content-addressed snapshot.
// ============================================================================
using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Npgsql;

namespace Apollo.Backend.Workspace;

/// <summary>Explicit opt-in adapter. Never substitutes ehis.message for wards.recommendations implicitly.</summary>
public sealed class EhisRecommendationSource(IConfiguration configuration, IHostEnvironment? environment = null) : IRecommendationSource
{
    public const string SystemName = "ehis.opemrnotes_nlp";
    public static ClinicalExtractionException Unverified() => new("EHIS_SOURCE_NOT_VERIFIED",503,"The EHIS source procedure, note identity and entitlement mapping require DBA approval.");
    public static string Schema(IConfiguration c) => Identifier(c["ClinicalWorkspace:Ehis:Schema"] ?? "ehis");
    public static string View(IConfiguration c) => Identifier(c["ClinicalWorkspace:Ehis:AccessView"] ?? "apollo_clinical_access");
    // Resolves the optional clinician entitlement view; empty or "none" enables direct OP-number cursor lookup.
    public static string? OptionalView(IConfiguration c)
    {
        string? configured = c["ClinicalWorkspace:Ehis:AccessView"];
        if (configured is null) return Identifier("apollo_clinical_access");
        string trimmed = configured.Trim();
        return string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase)
            ? null
            : Identifier(trimmed);
    }
    // Validates PostgreSQL identifiers against a strict lowercase allowlist to prevent SQL injection.
    private static string Identifier(string s) => Regex.IsMatch(s,"^[a-z_][a-z0-9_]*$",RegexOptions.CultureInvariant) ? '"'+s+'"' : throw Unverified();
    // Confirms all DBA approval flags and expected read role are explicitly configured for EHIS access.
    public static bool Approved(IConfiguration c) => c["ClinicalWorkspace:SourceKind"] == "EhisProcedure"
        && c.GetValue("ClinicalWorkspace:Ehis:MappingApproved",false) && c.GetValue("ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved",false)
        && !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:Ehis:ApprovalReference"])
        && !string.IsNullOrWhiteSpace(c["ClinicalWorkspace:Ehis:ExpectedReadRole"]);
    public static string? Timestamp(object value) => value is DBNull ? null : value is DateTime dt ? dt.ToString("O",CultureInfo.InvariantCulture) : throw Unverified();
    public static string Version(string id,string op,string hash,string? updated,string storeIdentity) => "ehis.v1:"+EmrHash.Text(JsonSerializer.Serialize(new[]{SystemName,storeIdentity,id,op,hash,updated}));
    // Computes a stable hash identifying the exact target database, server address/port, and table OID
    // so write-back can verify it targets the exact same store that served the note.
    public static async Task<string> StoreIdentity(NpgsqlConnection c,NpgsqlTransaction? tx,string schema,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("SELECT current_database(),inet_server_addr()::text,inet_server_port(),to_regclass(@table)::oid::text",c,tx);
        cmd.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");await using var r=await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);return EmrHash.Text(JsonSerializer.Serialize(Enumerable.Range(0,4).Select(i=>r.IsDBNull(i)?null:Convert.ToString(r.GetValue(i),CultureInfo.InvariantCulture))));
    }
    // Checks that the clinician entitlement view grants exactly one authorization row for this note.
    public static async Task<bool> Entitled(NpgsqlConnection c,NpgsqlTransaction tx,string schema,string view,Guid subject,string uhid,string op,string id,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand($"SELECT count(*)=1 FROM {schema}.{view} WHERE subject_id=@subject AND uhid=@uhid AND opnumber=@op AND opnote_id=@id",c,tx);
        cmd.Parameters.AddWithValue("subject",subject);cmd.Parameters.AddWithValue("uhid",uhid);cmd.Parameters.AddWithValue("op",op);cmd.Parameters.AddWithValue("id",id);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
    // Extracts the plain clinical free text when opemrnotes_nlp.message is stored as JSONB (e.g. {"note": "..."}).
    public static string ExtractRecommendations(string raw, bool isJsonb)
    {
        if (!isJsonb || string.IsNullOrWhiteSpace(raw)) return raw;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.String)
                return doc.RootElement.GetString() ?? "";
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return raw;
            if (!doc.RootElement.TryGetProperty("recommendations", out var rec)
                && !doc.RootElement.TryGetProperty("note", out rec)
                && !doc.RootElement.TryGetProperty("notes", out rec)
                && !doc.RootElement.TryGetProperty("text", out rec)
                && !doc.RootElement.TryGetProperty("message", out rec))
                return raw;
            return rec.ValueKind switch
            {
                JsonValueKind.String => rec.GetString() ?? "",
                JsonValueKind.Null => "",
                _ => throw Unverified()
            };
        }
        catch (JsonException) { throw Unverified(); }
    }
    // Verifies required columns, expected PostgreSQL types, optional jsonb output column, and
    // a valid single-column unique index on opemrnotes_nlp.id; fails closed if anything differs.
    public static async Task<string> VerifyTable(NpgsqlConnection c,NpgsqlTransaction tx,string schema,bool outputColumn,CancellationToken ct)
    {
        var columns=new Dictionary<string,string>();
        await using(var cmd=new NpgsqlCommand("SELECT column_name,udt_name FROM information_schema.columns WHERE table_schema=@schema AND table_name='opemrnotes_nlp'",c,tx))
        {
            cmd.Parameters.AddWithValue("schema",schema.Trim('"'));await using var r=await cmd.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))columns[r.GetString(0)]=r.GetString(1);
        }
        if (!new[]{"id","opnumber","message","createddate","updateddate"}.All(columns.ContainsKey)
            || columns["id"] is not ("int4" or "int8" or "uuid" or "text" or "varchar")
            || columns["opnumber"] is not ("text" or "varchar") || columns["message"] is not ("text" or "varchar" or "jsonb")
            || columns["createddate"] is not ("timestamp" or "timestamptz") || columns["updateddate"] is not ("timestamp" or "timestamptz")
            || outputColumn && columns.GetValueOrDefault("ai_extraction_fields")!="jsonb") throw Unverified();
        await using var unique=new NpgsqlCommand("""
            SELECT EXISTS(SELECT 1 FROM pg_index i JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attname='id'
            WHERE i.indrelid=to_regclass(@table) AND i.indisunique AND i.indisvalid AND i.indpred IS NULL AND i.indexprs IS NULL AND i.indnkeyatts=1 AND i.indkey[0]=a.attnum)
            """,c,tx);unique.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");
        if(!(bool)(await unique.ExecuteScalarAsync(ct))!) throw Unverified();
        return columns["message"];
    }
    // Safety guard ensuring the hospital read-only connection does not point at Apollo's own database.
    public static bool MatchesApplicationDatabase(IConfiguration c)
    {
        string? hospitalRaw = c.GetConnectionString("HospitalReadOnly");
        string? appRaw = c.GetConnectionString("Postgres") ?? c["ConnectionStrings:Postgres"];
        if (string.IsNullOrWhiteSpace(hospitalRaw) || string.IsNullOrWhiteSpace(appRaw)) return false;
        try
        {
            var h = new NpgsqlConnectionStringBuilder(hospitalRaw);
            var a = new NpgsqlConnectionStringBuilder(appRaw);
            return string.Equals(h.Host ?? "", a.Host ?? "", StringComparison.OrdinalIgnoreCase)
                && h.Port == a.Port
                && string.Equals(h.Database ?? "", a.Database ?? "", StringComparison.OrdinalIgnoreCase)
                && string.Equals(h.Username ?? "", a.Username ?? "", StringComparison.OrdinalIgnoreCase)
                && string.Equals(h.Options ?? "", a.Options ?? "", StringComparison.Ordinal);
        }
        catch (ArgumentException) { return false; }
    }
    public static DateTimeOffset AsUtcOffset(object value) => value switch
    {
        DateTimeOffset dto => dto.ToUniversalTime(),
        DateTime dt => new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)),
        _ => throw Unverified()
    };
    private static async Task VerifyReadProcedure(NpgsqlConnection c, NpgsqlTransaction tx, string schema, CancellationToken ct)
    {
        // Reject ambiguous overloads, SECURITY DEFINER, wrong parameter modes and unreviewed signatures. The READ ONLY transaction is also enforced by PostgreSQL.
        await using var meta = new NpgsqlCommand("""
            SELECT count(*)=1 AND bool_and(p.prokind='p' AND NOT p.prosecdef AND has_function_privilege(current_user,p.oid,'EXECUTE')
                AND p.pronargs=2 AND p.proargtypes[0] IN (25,1043) AND p.proargtypes[1]=1790
                AND p.proargmodes=ARRAY['i','b']::"char"[])
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=@schema AND p.proname='sp_get_opemrnotes_nlp'
            """, c, tx);
        meta.Parameters.AddWithValue("schema", schema.Trim('"'));
        if (await meta.ExecuteScalarAsync(ct) is not true) throw Unverified();
    }
    // Opens a READ ONLY RepeatableRead transaction, validates the connected role and least-privilege
    // table grants, and verifies the opemrnotes_nlp schema before any query runs.
    private async Task<(NpgsqlConnection C,NpgsqlTransaction Tx,string Schema,string? View,bool MessageIsJsonb)> Open(CancellationToken ct)
    {
        if(!Approved(configuration) || MatchesApplicationDatabase(configuration))throw Unverified();
        bool disableCertVerification = Configuration.PostgresConnectionPolicy.DisableCertificateVerificationInDevelopment(configuration, environment);
        var settings=new NpgsqlConnectionStringBuilder(Configuration.PostgresConnectionPolicy.Normalize(configuration.GetConnectionString("HospitalReadOnly") ?? throw Unverified(), disableCertVerification)) {IncludeErrorDetail=false,LogParameters=false,PersistSecurityInfo=false,Timeout=5,CommandTimeout=10};
        var c=new NpgsqlConnection(settings.ConnectionString);
        try {
            await c.OpenAsync(ct);var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'UTC'; SET LOCAL statement_timeout='10s'",c,tx);await setup.ExecuteNonQueryAsync(ct);
            await using(var role=new NpgsqlCommand("SELECT current_user,rolsuper,rolbypassrls FROM pg_roles WHERE rolname=current_user",c,tx)) {
                await using var r=await role.ExecuteReaderAsync(ct);await r.ReadAsync(ct);
                if(r.GetString(0)!=configuration["ClinicalWorkspace:Ehis:ExpectedReadRole"] || r.GetBoolean(1) || r.GetBoolean(2))throw Unverified();
            }
            // Shared EHIS account may hold UPDATE only on output columns (ai_extraction_fields, updateddate), never on source columns or INSERT/DELETE/TRUNCATE.
            await using(var rights=new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid=to_regclass(@table) AND attnum>0 AND NOT attisdropped AND attname NOT IN ('ai_extraction_fields','updateddate') AND has_column_privilege(current_user,@table,attnum,'UPDATE')) OR has_table_privilege(current_user,@table,'INSERT,DELETE,TRUNCATE')",c,tx)) {
                rights.Parameters.AddWithValue("table",Schema(configuration)+".opemrnotes_nlp");if(await rights.ExecuteScalarAsync(ct) is not false)throw Unverified();
            }
            string messageType=await VerifyTable(c,tx,Schema(configuration),false,ct);
            return(c,tx,Schema(configuration),OptionalView(configuration),messageType=="jsonb");
        } catch { await c.DisposeAsync();throw; }
    }
    // Wraps database operations so driver/format errors never leak clinical data into HTTP logs or responses.
    private static async Task<T> Guard<T>(Func<Task<T>> operation)
    {
        try {return await operation();}
        catch(Exception error) when(error is NpgsqlException or TimeoutException or InvalidOperationException or InvalidCastException or FormatException)
        {
            // Procedure/driver errors can contain clinical values. Do not pass them to generic HTTP exception logging.
            throw Unverified();
        }
    }
    // Lists entitled visits for a UHID; returns null when no entitlement view is configured.
    public Task<PatientVisits?> Search(Guid subject,string uhid,CancellationToken ct) => Guard(()=>SearchCore(subject,uhid,ct));
    private async Task<PatientVisits?> SearchCore(Guid subject,string uhid,CancellationToken ct)
    {
        var d=await Open(ct);await using var c=d.C;await using var tx=d.Tx;
        if(d.View is null) return null; // UHID lookup requires an entitlement view; use OP-number search via sp_get_opemrnotes_nlp.
        // An entitlement alone must not manufacture a selectable note. Read identities from the actual EHIS table.
        await using var cmd=new NpgsqlCommand($"""
            SELECT DISTINCT n.opnumber::text,n.id::text,a.visit_date
            FROM {d.Schema}.{d.View} a
            LEFT JOIN {d.Schema}.opemrnotes_nlp n ON n.id::text=a.opnote_id AND n.opnumber::text=a.opnumber
            WHERE a.subject_id=@subject AND a.uhid=@uhid
            ORDER BY a.visit_date DESC,n.opnumber::text,n.id::text
            """,c,tx);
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
    // Lists encounters for an OP number via the entitlement view, or directly via sp_get_opemrnotes_nlp
    // refcursor when AccessView is explicitly disabled ("none").
    public Task<PatientVisits?> SearchByOpNumber(Guid subject,string opNumber,CancellationToken ct) => Guard(()=>SearchByOpNumberCore(subject,opNumber,ct));
    private async Task<PatientVisits?> SearchByOpNumberCore(Guid subject,string opNumber,CancellationToken ct)
    {
        if(!OpNumberContract.IsValid(opNumber))throw new ClinicalExtractionException("INVALID_OP_NUMBER",400,"Enter a nonblank OP number of at most 50 Unicode characters.");
        var d=await Open(ct);await using var c=d.C;await using var tx=d.Tx;
        if(d.View is null)
        {
            await VerifyReadProcedure(c,tx,d.Schema,ct);
            string cursor="apollo_"+Guid.NewGuid().ToString("N");
            await using(var call=new NpgsqlCommand($"CALL {d.Schema}.sp_get_opemrnotes_nlp(@op,@cursor)",c,tx)) {
                call.Parameters.Add(new("op",NpgsqlTypes.NpgsqlDbType.Varchar){Value=opNumber});call.Parameters.Add(new("cursor",NpgsqlTypes.NpgsqlDbType.Refcursor){Value=cursor});
                var returned=await call.ExecuteScalarAsync(ct);
                if(returned is not string returnedCursor || !string.Equals(returnedCursor,cursor,StringComparison.Ordinal))throw Unverified();
            }
            var directVisits=new List<OpRecord>();
            var identities=new HashSet<string>();
            await using(var fetch=new NpgsqlCommand($"FETCH ALL FROM \"{cursor}\"",c,tx))
            await using(var cr=await fetch.ExecuteReaderAsync(ct)) {
                if(cr.FieldCount!=5 || !new[]{"id","opnumber","message","createddate","updateddate"}.SequenceEqual(Enumerable.Range(0,5).Select(cr.GetName)))throw Unverified();
                while(await cr.ReadAsync(ct)) {
                    string id=Convert.ToString(cr.GetValue(0),CultureInfo.InvariantCulture) ?? throw Unverified();
                    if(cr.GetString(1)!=opNumber || !identities.Add(id))throw Unverified();
                    DateTimeOffset visitDate=!cr.IsDBNull(4)?AsUtcOffset(cr.GetValue(4)):!cr.IsDBNull(3)?AsUtcOffset(cr.GetValue(3)):DateTimeOffset.UtcNow;
                    directVisits.Add(new(opNumber,id,visitDate));
                }
            }
            await using(var close=new NpgsqlCommand($"CLOSE \"{cursor}\"",c,tx)) await close.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            directVisits.Sort((a,b)=>b.VisitDate.CompareTo(a.VisitDate) is var cmp && cmp!=0 ? cmp : string.CompareOrdinal(a.OpNoteId,b.OpNoteId));
            return directVisits.Count==0 ? null : new($"OP-REF:{opNumber}",directVisits);
        }
        await using var cmd=new NpgsqlCommand($"""
            SELECT DISTINCT a.uhid,n.opnumber::text,n.id::text,a.visit_date
            FROM {d.Schema}.{d.View} a
            LEFT JOIN {d.Schema}.opemrnotes_nlp n ON n.id::text=a.opnote_id AND n.opnumber::text=a.opnumber
            WHERE a.subject_id=@subject AND a.opnumber=@op
            ORDER BY a.visit_date DESC,n.opnumber::text,n.id::text
            """,c,tx);
        cmd.Parameters.AddWithValue("subject",subject);cmd.Parameters.AddWithValue("op",opNumber);await using var r=await cmd.ExecuteReaderAsync(ct);
        string? uhid=null;var visits=new List<OpRecord>();
        while(await r.ReadAsync(ct))
        {
            if(r.IsDBNull(0))continue;
            string rowUhid=r.GetString(0);
            if(uhid is not null && !string.Equals(uhid,rowUhid,StringComparison.Ordinal))throw Unverified();
            uhid=rowUhid;
            if(!r.IsDBNull(1) && !r.IsDBNull(2) && !r.IsDBNull(3))
                visits.Add(new(r.GetString(1),r.GetString(2),r.GetFieldValue<DateTimeOffset>(3)));
        }
        return uhid is null ? null : new(uhid,visits);
    }
    // Loads a single note via sp_get_opemrnotes_nlp refcursor, cross-verifies the exact row
    // directly against opemrnotes_nlp, and returns a content-addressed RecommendationSnapshot.
    public Task<RecommendationSnapshot?> Load(Guid subject,string uhid,string opNumber,string opNoteId,CancellationToken ct) => Guard(()=>LoadCore(subject,uhid,opNumber,opNoteId,ct));
    private async Task<RecommendationSnapshot?> LoadCore(Guid subject,string uhid,string opNumber,string opNoteId,CancellationToken ct)
    {
        if(!OpNumberContract.IsValid(opNumber))throw new ClinicalExtractionException("INVALID_OP_NUMBER",400,"Enter a nonblank OP number of at most 50 Unicode characters.");
        var d=await Open(ct);await using var c=d.C;await using var tx=d.Tx;
        DateTimeOffset? entitledVisit=null;
        if(d.View is not null)
        {
            if(!await Entitled(c,tx,d.Schema,d.View,subject,uhid,opNumber,opNoteId,ct))return null;
            await using(var cmd=new NpgsqlCommand($"SELECT visit_date FROM {d.Schema}.{d.View} WHERE subject_id=@subject AND uhid=@uhid AND opnumber=@op AND opnote_id=@id",c,tx)) {
                cmd.Parameters.AddWithValue("subject",subject);cmd.Parameters.AddWithValue("uhid",uhid);cmd.Parameters.AddWithValue("op",opNumber);cmd.Parameters.AddWithValue("id",opNoteId);await using var r=await cmd.ExecuteReaderAsync(ct);
                if(!await r.ReadAsync(ct) || r.IsDBNull(0))return null;
                entitledVisit=r.GetFieldValue<DateTimeOffset>(0);
            }
        }
        await VerifyReadProcedure(c,tx,d.Schema,ct);
        string cursor="apollo_"+Guid.NewGuid().ToString("N");
        await using(var call=new NpgsqlCommand($"CALL {d.Schema}.sp_get_opemrnotes_nlp(@op,@cursor)",c,tx)) {
            call.Parameters.Add(new("op",NpgsqlTypes.NpgsqlDbType.Varchar){Value=opNumber});call.Parameters.Add(new("cursor",NpgsqlTypes.NpgsqlDbType.Refcursor){Value=cursor});
            var returned=await call.ExecuteScalarAsync(ct);
            if(returned is not string returnedCursor || !string.Equals(returnedCursor,cursor,StringComparison.Ordinal))throw Unverified();
        }
        string? text=null,updated=null;DateTimeOffset? rowVisit=null;int matches=0;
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
                rowVisit=!r.IsDBNull(4)?AsUtcOffset(r.GetValue(4)):!r.IsDBNull(3)?AsUtcOffset(r.GetValue(3)):DateTimeOffset.UtcNow;
            }
        }
        await using(var close=new NpgsqlCommand($"CLOSE \"{cursor}\"",c,tx)) await close.ExecuteNonQueryAsync(ct);
        if(matches==0) { await tx.CommitAsync(ct);return null; }
        if(matches!=1 || text is null)throw Unverified();
        DateTimeOffset visit=entitledVisit ?? rowVisit ?? DateTimeOffset.UtcNow;
        // Column names/signatures alone cannot establish that a changed routine returned the actual source row.
        await using(var verify=new NpgsqlCommand($"SELECT message::text,updateddate FROM {d.Schema}.opemrnotes_nlp WHERE id::text=@id AND opnumber=@op",c,tx))
        {
            verify.Parameters.AddWithValue("id",opNoteId);verify.Parameters.AddWithValue("op",NpgsqlTypes.NpgsqlDbType.Varchar,opNumber);
            await using var row=await verify.ExecuteReaderAsync(ct);
            if(!await row.ReadAsync(ct) || (row.IsDBNull(0)?"":row.GetString(0))!=text || Timestamp(row.GetValue(1))!=updated || await row.ReadAsync(ct))throw Unverified();
        }
        string store=await StoreIdentity(c,tx,d.Schema,ct);
        string clinicalText=ExtractRecommendations(text,d.MessageIsJsonb);
        string hash=EmrHash.Text(clinicalText);
        string rawHash=EmrHash.Text(text);
        await tx.CommitAsync(ct);
        // Exact-note V2 stamps updateddate on saving JSON, so content identity survives writeback-only timestamp updates
        // while SourceUpdatedAt preserves the exact observed timestamp for optimistic concurrency before writeback.
        string version = "ehis.content.v2:" + Version(opNoteId,opNumber,rawHash,null,store);
        return new(uhid,opNumber,opNoteId,visit,clinicalText,hash,version,SourceSystem:SystemName,SourceUpdatedAt:updated,SourceStoreIdentity:store,SourceReaderRole:configuration["ClinicalWorkspace:Ehis:ExpectedReadRole"],SourceRawMessage:d.MessageIsJsonb?text:null);
    }
}
