using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Exports;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Apollo.Backend.Tests;

// Genuine SQL probes. Administrative connections only arrange/inspect synthetic fixtures.
// Every adversarial command authenticates as a distinct constrained LOGIN, without role Options.
public sealed class Phase3AdversarialSqlTests
{
    private static string Table(Stage20Clone db)=>$"\"{db.Schema}\".opemrnotes_nlp";
    private static async Task<string> Fingerprint(Stage20Clone db)
    {
        await using var c=new NpgsqlConnection(db.ApolloConnection); await c.OpenAsync();
        await using var q=new NpgsqlCommand($"SELECT coalesce(jsonb_agg(to_jsonb(n) ORDER BY id::text),'[]')::text FROM {Table(db)} n",c);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((string)(await q.ExecuteScalarAsync())!))).ToLowerInvariant();
    }
    private static async Task Record(string name,object evidence)
    {
        string directory=Path.Combine(Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT")??Path.GetTempPath(),"adversarial-sql");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory,name+".json"),JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true}));
    }
    private static async Task<NpgsqlConnection> Runtime(Stage20Clone db,string? connectionString=null)
    {
        var c=new NpgsqlConnection(connectionString??db.RoleConnection); await c.OpenAsync();
        await using var q=new NpgsqlCommand("SELECT current_user=session_user AND NOT rolsuper AND NOT rolbypassrls AND NOT rolcreaterole AND NOT rolcreatedb FROM pg_roles WHERE rolname=current_user",c);
        Assert.True((bool)(await q.ExecuteScalarAsync())!); return c;
    }
    private static async Task Probe(Stage20Clone db,string name,string sql,string? expectedSqlState="42501",NpgsqlConnection? existing=null)
    {
        string before=await Fingerprint(db); int affected=0; string? state=null;
        var c=existing??await Runtime(db);
        try
        {
            try { await using var command=new NpgsqlCommand(sql,c); affected=await command.ExecuteNonQueryAsync(); }
            catch(PostgresException error) { state=error.SqlState; }
        }
        finally { if(existing is null) await c.DisposeAsync(); }
        string after=await Fingerprint(db);
        await Record(name,new { result=state==expectedSqlState&&before==after&&(state is not null||affected==0)?"PASS":"FAIL",sqlState=state,affectedRows=affected,beforeSha256=before,afterSha256=after,constrainedLogin=true,applicationGuardsInvoked=false });
        Assert.Equal(expectedSqlState,state); if(state is null) Assert.Equal(0,affected); Assert.Equal(before,after);
    }
    private static async Task<(RecommendationSnapshot Note,JsonElement Document)> Prepare(Stage20Clone db)
    {
        using var factory=db.Factory(enabled:false); factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        using var client=factory.AuthorizedClient(); await WorkspaceFactory.Csrf(client);
        var note=await Stage20Clone.Load(client);
        using var response=await client.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(note));
        Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());
        var result=(await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        var persisted=(await factory.Services.GetRequiredService<IExtractionRepository>().GetPersistedExportAsync(result.ExtractionId.ToString()))!;
        var projection=ClinicalExportProjection.Build(persisted,note.Recommendations,DateTimeOffset.UtcNow);
        return (note,JsonSerializer.Deserialize<JsonElement>(ClinicalExportFormats.Render(projection,"audit-json",32*1024*1024).Bytes));
    }
    private static async Task<(string Status,int Rows)> Call(Stage20Clone db,NpgsqlConnection c,NpgsqlTransaction tx,
        RecommendationSnapshot note,JsonElement document,Guid? subject=null)
    {
        using var factory=db.Factory();
        return await new EhisClinicalExtractionStoredProcedureWriter(new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(factory.ExtraConfiguration).Build()).Execute(c,tx,$"\"{db.Schema}\"",subject??SyntheticRecommendations.Subject,note,document,default);
    }

    [PostgresFact]
    public async Task AuthorizedV2Commit_PreservesSourcesNeighborsAndOriginalAudit_AndDirectOverwriteIsDenied()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); var prepared=await Prepare(db);
        byte[] source=await db.MessageBytes(); string? sibling=(await db.Json("2"))?.GetRawText();
        async Task<string> PlatformAuditHash()
        {
            await using var c=new NpgsqlConnection(db.ApolloConnection);await c.OpenAsync();
            await using var q=new NpgsqlCommand($"SELECT coalesce((SELECT jsonb_agg(to_jsonb(r) ORDER BY r.extraction_id) FROM \"{db.Db.Schema}\".extraction_runs r),'[]')::text || coalesce((SELECT jsonb_agg(to_jsonb(a) ORDER BY to_jsonb(a)::text) FROM \"{db.Db.Schema}\".entity_review_audit a),'[]')::text",c);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((string)(await q.ExecuteScalarAsync())!)));
        }
        string auditBefore=await PlatformAuditHash();
        await using(var c=await Runtime(db))
        {
            await using var tx=await c.BeginTransactionAsync(); var receipt=await Call(db,c,tx,prepared.Note,prepared.Document);
            Assert.Equal(("Saved",1),receipt); await tx.CommitAsync();
        }
        Assert.Equal(source,await db.MessageBytes()); Assert.Equal(sibling,(await db.Json("2"))?.GetRawText()); Assert.Null(await db.Json("3"));
        Assert.True(JsonElement.DeepEquals(prepared.Document,(await db.Json())!.Value));
        await Probe(db,"entitled-direct-overwrite",$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='1'");
        await Probe(db,"platform-extraction-delete",$"DELETE FROM \"{db.Db.Schema}\".extraction_runs");
        await Probe(db,"platform-audit-delete",$"DELETE FROM \"{db.Db.Schema}\".entity_review_audit");
        Assert.Equal(auditBefore,await PlatformAuditHash());
        await Record("authorized-v2-commit",new {result="PASS",sqlState=(string?)null,affectedRows=1,sourcePreserved=true,neighborsPreserved=true,auditDocumentPreserved=true,platformAuditBeforeSha256=auditBefore,platformAuditAfterSha256=await PlatformAuditHash(),provider="synthetic Foundry adapter; no cloud request"});
    }

    [PostgresFact]
    public async Task UnauthorizedInsertDeleteTruncateAndSourceUpdate_AreDeniedIndependentlyOfApplication()
    {
        await using var db=new Stage20Clone(); await db.Initialize();
        await Probe(db,"direct-insert",$"INSERT INTO {Table(db)}(id,opnumber,createddate) VALUES('4','SYN-OP-20',CURRENT_TIMESTAMP)");
        await Probe(db,"direct-delete",$"DELETE FROM {Table(db)} WHERE id='1'");
        await Probe(db,"direct-truncate",$"TRUNCATE {Table(db)}");
        await Probe(db,"source-column-update",$"UPDATE {Table(db)} SET message='tamper' WHERE id='1'");
        await db.Execute($"GRANT UPDATE(message) ON {Table(db)} TO \"{db.Role}\"");
        await Probe(db,"source-trigger-defense-after-erroneous-grant",$"UPDATE {Table(db)} SET message='tamper' WHERE id='1'");
    }

    [PostgresFact]
    public async Task MissingInactiveAndRevokedBindings_DenySqlRowsAndMutations()
    {
        await using var db=new Stage20Clone(); await db.Initialize();
        await db.Execute($"UPDATE \"{db.Schema}\".apollo_database_principals SET active=false");
        await Probe(db,"inactive-principal-update",$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='1'",null);
        await db.Execute($"DELETE FROM \"{db.Schema}\".apollo_database_principals");
        await Probe(db,"missing-principal-update",$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='1'",null);
        await using var c=await Runtime(db); await using var q=new NpgsqlCommand($"SELECT count(*) FROM {Table(db)}",c); Assert.Equal(0L,await q.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task RevokedAndAmbiguousExactNoteEntitlements_DenyNeighborMutations()
    {
        await using var db=new Stage20Clone(); await db.Initialize();
        await db.Execute($"DELETE FROM \"{db.Schema}\".assignments WHERE opnote_id='2'");
        await Probe(db,"revoked-encounter-update",$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='2'",null);
        await db.Execute($"INSERT INTO \"{db.Schema}\".assignments SELECT * FROM \"{db.Schema}\".assignments WHERE opnote_id='1'");
        await Probe(db,"ambiguous-entitlement-update",$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='1'",null);
    }

    [PostgresFact]
    public async Task CrossClinicianSelectViewAndUpdate_AreFilteredUnderSeparateActualLogins()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); string other=db.Db.Schema+"_other"; Guid subject=Guid.NewGuid();
        try
        {
            await OtherPrincipal(db,other,subject);
            await using var a=await Runtime(db);
            await using var b=await Runtime(db,new NpgsqlConnectionStringBuilder(db.RoleConnection){Username=other}.ConnectionString);
            foreach(var (c,id) in new[]{(a,"3"),(b,"1")})
            {
                await using var q=new NpgsqlCommand($"SELECT count(*) FROM {Table(db)} WHERE id='{id}'",c); Assert.Equal(0L,await q.ExecuteScalarAsync());
                await using var view=new NpgsqlCommand($"SELECT count(*) FROM \"{db.Schema}\".apollo_clinical_access WHERE opnote_id='{id}'",c); Assert.Equal(0L,await view.ExecuteScalarAsync());
                await Probe(db,"cross-clinician-"+id,$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='{id}'",null,c);
            }
            await Probe(db,"set-role-other-clinician",$"SET ROLE \"{other}\"",existing:a);
        }
        finally { await DropOther(db,other); }
    }

    private static async Task OtherPrincipal(Stage20Clone db,string other,Guid subject)
    {
        await db.Execute($"""
            CREATE ROLE "{other}" LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
            GRANT USAGE ON SCHEMA "{db.Schema}" TO "{other}";
            GRANT SELECT(id,opnumber,message,createddate,updateddate,ai_extraction_fields),UPDATE(ai_extraction_fields,updateddate) ON {Table(db)} TO "{other}";
            GRANT SELECT ON "{db.Schema}".apollo_clinical_access TO "{other}";
            GRANT EXECUTE ON FUNCTION "{db.Schema}".apollo_bound_subject(),"{db.Schema}".apollo_note_authorized(text,text) TO "{other}";
            GRANT EXECUTE ON PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 TO "{other}";
            INSERT INTO "{db.Schema}".apollo_database_principals VALUES('{other}'::regrole::oid,'{subject}',true);
            UPDATE "{db.Schema}".assignments SET subject_id='{subject}' WHERE opnote_id='3';
            """);
    }
    private static Task DropOther(Stage20Clone db,string role)=>db.Execute($"DROP OWNED BY \"{role}\"; DROP ROLE \"{role}\"");

    [PostgresFact]
    public async Task CallerGucTemporaryObjectsAndSubjectParameter_CannotSpoofAuthenticatedPrincipal()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); var prepared=await Prepare(db); string other=db.Db.Schema+"_other"; Guid subject=Guid.NewGuid();
        try
        {
            await OtherPrincipal(db,other,subject); string before=await Fingerprint(db);
            await using var c=await Runtime(db); await using var tx=await c.BeginTransactionAsync();
            await using(var spoof=new NpgsqlCommand($"SET LOCAL apollo.subject_id='{subject}'; SET LOCAL app.subject_id='{subject}'; CREATE TEMP TABLE apollo_database_principals(subject_id uuid); SET LOCAL search_path=pg_temp,public",c,tx)) await spoof.ExecuteNonQueryAsync();
            // Direct CALL, deliberately bypassing the application contract verifier.
            await using var call=new NpgsqlCommand($"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction_v2('1','SYN-OP-20',@subject,'SYN-UHID-20',@message,@updated,@document,NULL,NULL)",c,tx);
            call.Parameters.AddWithValue("subject",subject); call.Parameters.AddWithValue("message",prepared.Note.SourceRawMessage??prepared.Note.Recommendations);
            call.Parameters.AddWithValue("updated",DateTime.Parse(prepared.Note.SourceUpdatedAt!,null,System.Globalization.DateTimeStyles.RoundtripKind));
            call.Parameters.AddWithValue("document",NpgsqlTypes.NpgsqlDbType.Jsonb,prepared.Document.GetRawText());
            await using(var r=await call.ExecuteReaderAsync()) { Assert.True(await r.ReadAsync()); Assert.Equal("Rejected",r.GetString(0)); Assert.Equal(0,r.GetInt32(1)); }
            await tx.RollbackAsync(); Assert.Equal(before,await Fingerprint(db));
            await Record("identity-context-spoof",new {result="PASS",affectedRows=0,callerGucIgnored=true,temporaryObjectIgnored=true,wrongSubjectRejected=true,beforeSha256=before,afterSha256=await Fingerprint(db)});
        }
        finally { await DropOther(db,other); }
    }

    [PostgresFact]
    public async Task RuntimeCannotSetPrivilegedRoleChangeSessionIdentityOrAlterSecurityObjects()
    {
        await using var db=new Stage20Clone(); await db.Initialize();
        foreach(string role in new[]{db.OwnerRole,db.WriterRole,db.GuardRole}) await Probe(db,"set-role-"+role.Split('_')[^1],$"SET ROLE \"{role}\"");
        await Probe(db,"set-session-authorization",$"SET SESSION AUTHORIZATION \"{db.WriterRole}\"");
        await Probe(db,"disable-rls",$"ALTER TABLE {Table(db)} DISABLE ROW LEVEL SECURITY");
        await Probe(db,"disable-trigger",$"ALTER TABLE {Table(db)} DISABLE TRIGGER apollo_output_guard");
        await Probe(db,"replication-trigger-bypass","SET session_replication_role=replica");
        await Probe(db,"row-security-off-bypass",$"SET row_security=off; UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='1'");
        await Probe(db,"change-binding",$"UPDATE \"{db.Schema}\".apollo_database_principals SET subject_id='{Guid.NewGuid()}'");
        await Probe(db,"change-migration-receipt",$"DELETE FROM \"{db.Schema}\".apollo_security_migrations");
        await Probe(db,"create-shadow-function",$"CREATE FUNCTION \"{db.Schema}\".shadow() RETURNS int LANGUAGE SQL AS 'SELECT 1'");
        await Probe(db,"grant-privileged-membership",$"GRANT \"{db.WriterRole}\" TO \"{db.Role}\"");
    }

    [PostgresFact]
    public async Task ApprovedRoutineRollback_RestoresExactRecordFingerprints()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); var prepared=await Prepare(db); string before=await Fingerprint(db);
        await using var c=await Runtime(db); await using var tx=await c.BeginTransactionAsync();
        Assert.Equal(("Saved",1),await Call(db,c,tx,prepared.Note,prepared.Document)); await tx.RollbackAsync();
        Assert.Equal(before,await Fingerprint(db));
        await Record("approved-rollback",new{result="PASS",affectedRowsBeforeRollback=1,beforeSha256=before,afterSha256=await Fingerprint(db)});
    }

    [PostgresFact]
    public async Task ConcurrentEntitlementRevocation_WaitsForAuthorizedTransaction_AndThenDeniesNextCall()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); var prepared=await Prepare(db); string before=await Fingerprint(db);
        await using(var c=await Runtime(db))
        {
            await using var tx=await c.BeginTransactionAsync(); Assert.Equal(("Saved",1),await Call(db,c,tx,prepared.Note,prepared.Document));
            await using var admin=new NpgsqlConnection(db.ApolloConnection); await admin.OpenAsync();
            await using(var timeout=new NpgsqlCommand("SET lock_timeout='200ms'",admin)) await timeout.ExecuteNonQueryAsync();
            await using var revoke=new NpgsqlCommand($"DELETE FROM \"{db.Schema}\".assignments WHERE opnote_id='1'",admin);
            var error=await Assert.ThrowsAsync<PostgresException>(()=>revoke.ExecuteNonQueryAsync()); Assert.Equal("55P03",error.SqlState);
            await using var revokePrincipal=new NpgsqlCommand($"UPDATE \"{db.Schema}\".apollo_database_principals SET active=false",admin);
            Assert.Equal("55P03",(await Assert.ThrowsAsync<PostgresException>(()=>revokePrincipal.ExecuteNonQueryAsync())).SqlState);
            await tx.RollbackAsync();
        }
        await db.Execute($"DELETE FROM \"{db.Schema}\".assignments WHERE opnote_id='1'");
        await using(var c=await Runtime(db))
        {
            await using var tx=await c.BeginTransactionAsync(); Assert.Equal(("Rejected",0),await Call(db,c,tx,prepared.Note,prepared.Document)); await tx.RollbackAsync();
        }
        Assert.Equal(before,await Fingerprint(db)); await Record("concurrent-entitlement-revocation",new{result="PASS",revocationWhileAuthorizedTransactionSqlState="55P03",afterRevocationAffectedRows=0,beforeSha256=before,afterSha256=await Fingerprint(db)});
    }

    [PostgresFact]
    public async Task ConnectionPoolReuse_DoesNotReuseCallerIdentityOrStaleEntitlement()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); string pool=new NpgsqlConnectionStringBuilder(db.RoleConnection){Pooling=true,MaxPoolSize=1}.ConnectionString; int pid;
        try
        {
            await using(var c=await Runtime(db,pool))
            {
                await using var q=new NpgsqlCommand("SELECT pg_backend_pid(); SET apollo.subject_id='spoof'",c); pid=Convert.ToInt32(await q.ExecuteScalarAsync());
            }
            await using(var c=await Runtime(db,pool))
            {
                await using var q=new NpgsqlCommand($"SELECT pg_backend_pid(),\"{db.Schema}\".apollo_bound_subject(),current_setting('apollo.subject_id',true)",c);
                await using var r=await q.ExecuteReaderAsync(); Assert.True(await r.ReadAsync()); Assert.Equal(pid,r.GetInt32(0)); Assert.Equal(SyntheticRecommendations.Subject,r.GetGuid(1)); Assert.True(r.IsDBNull(2)||r.GetString(2)=="");
            }
            await db.Execute($"UPDATE \"{db.Schema}\".apollo_database_principals SET active=false");
            await using(var c=await Runtime(db,pool))
            {
                await using var q=new NpgsqlCommand($"SELECT count(*) FROM {Table(db)}",c); Assert.Equal(0L,await q.ExecuteScalarAsync());
            }
            await Record("connection-pool-reuse",new{result="PASS",samePhysicalBackendReused=true,gucReset=true,principalBoundToSessionLogin=true,revocationObserved=true});
        }
        finally { using var poolOwner=new NpgsqlConnection(pool); NpgsqlConnection.ClearPool(poolOwner); }
    }

    [PostgresFact]
    public async Task MissingEntitlementView_CannotRestoreTheOldOptionalViewBypass()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); await db.Execute($"DROP VIEW \"{db.Schema}\".apollo_clinical_access");
        await Probe(db,"missing-view-direct-sql",$"UPDATE {Table(db)} SET ai_extraction_fields='{{}}' WHERE id='1'","42P01");
    }

    [PostgresFact]
    public async Task MigrationReapplication_PreservesDataBindingsReceiptAndPinnedDefinitions()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); var prepared=await Prepare(db);
        await using(var c=await Runtime(db)) { await using var tx=await c.BeginTransactionAsync(); Assert.Equal(("Saved",1),await Call(db,c,tx,prepared.Note,prepared.Document)); await tx.CommitAsync(); }
        string before=await Fingerprint(db),digest=db.ProcedureDigest; await db.ApplySecurityMigration(); await db.ApplySecurityMigration();
        Assert.Equal(before,await Fingerprint(db)); Assert.Equal(digest,db.ProcedureDigest);
        await using var admin=new NpgsqlConnection(db.ApolloConnection); await admin.OpenAsync();
        await using var q=new NpgsqlCommand($"SELECT count(*) FROM \"{db.Schema}\".apollo_security_migrations WHERE version='V0014'",admin); Assert.Equal(1L,await q.ExecuteScalarAsync());
        await Record("v0014-reapplication",new{result="PASS",applications=3,receiptCount=1,beforeSha256=before,afterSha256=await Fingerprint(db),migrationSha256=db.SecurityMigrationDigest});
    }

    [PostgresFact]
    public async Task ForceRlsPublicAclsAndRuntimeMembership_AreVerifiedFromActualCatalogs()
    {
        await using var db=new Stage20Clone(); await db.Initialize();
        await using var admin=new NpgsqlConnection(db.ApolloConnection); await admin.OpenAsync();
        await using(var roles=new NpgsqlCommand($"SELECT count(*)=3 AND bool_and(NOT rolcanlogin AND NOT rolsuper AND NOT rolbypassrls AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolreplication) FROM pg_roles WHERE rolname IN ('{db.OwnerRole}','{db.GuardRole}','{db.WriterRole}')",admin)) Assert.True((bool)(await roles.ExecuteScalarAsync())!);
        await using(var q=new NpgsqlCommand($"SET ROLE \"{db.OwnerRole}\"; SELECT count(*) FROM {Table(db)}; RESET ROLE",admin)) Assert.Equal(0L,await q.ExecuteScalarAsync());
        await using var c=await Runtime(db);
        await using var catalog=new NpgsqlCommand($"""
            SELECT c.relrowsecurity AND c.relforcerowsecurity AND c.relowner<>current_user::regrole::oid,
                NOT EXISTS(SELECT 1 FROM pg_auth_members WHERE member=current_user::regrole::oid),
                NOT EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace,
                    LATERAL aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                    WHERE n.nspname='{db.Schema}' AND a.grantee=0 AND a.privilege_type='EXECUTE')
            FROM pg_class c WHERE c.oid='{Table(db)}'::regclass
            """,c);
        await using var r=await catalog.ExecuteReaderAsync(); Assert.True(await r.ReadAsync()); Assert.True(r.GetBoolean(0)); Assert.True(r.GetBoolean(1)); Assert.True(r.GetBoolean(2));
        await Record("effective-role-and-rls-catalog",new{result="PASS",forcedRls=true,ownerSubjectToPolicies=true,runtimeMemberships=0,publicExecute=false,ownerCannotLogin=true,superuserOrBypassRuntime=false});
    }

    [PostgresFact]
    public async Task ApplicationRejectsMissingSecurityMigrationDisabledRlsOrDisabledMutationTrigger()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); var prepared=await Prepare(db); string before=await Fingerprint(db);
        foreach(var (name,change,restore) in new[]{
            ("missing-v0014",$"DELETE FROM \"{db.Schema}\".apollo_security_migrations",$"INSERT INTO \"{db.Schema}\".apollo_security_migrations(version,sha256) VALUES('V0014','{db.SecurityMigrationDigest}')"),
            ("disabled-rls",$"ALTER TABLE {Table(db)} DISABLE ROW LEVEL SECURITY",$"ALTER TABLE {Table(db)} ENABLE ROW LEVEL SECURITY"),
            ("disabled-trigger",$"ALTER TABLE {Table(db)} DISABLE TRIGGER apollo_output_guard",$"ALTER TABLE {Table(db)} ENABLE TRIGGER apollo_output_guard")})
        {
            await db.Execute(change);
            try
            {
                await using var c=await Runtime(db); await using var tx=await c.BeginTransactionAsync();
                var error=await Assert.ThrowsAsync<Apollo.Backend.Clinical.ClinicalExtractionException>(()=>Call(db,c,tx,prepared.Note,prepared.Document));
                Assert.Equal("EHIS_SOURCE_NOT_VERIFIED",error.Code); await tx.RollbackAsync();
                await Record("application-denial-"+name,new{result="PASS",code=error.Code,affectedRows=0,beforeSha256=before,afterSha256=await Fingerprint(db)});
            }
            finally { await db.Execute(restore); }
        }
        Assert.Equal(before,await Fingerprint(db));
    }

    [PostgresFact]
    public async Task MigrationChecksumMismatch_IsRejectedWithoutChangingClinicalRows()
    {
        await using var db=new Stage20Clone(); await db.Initialize(); string before=await Fingerprint(db);
        await db.Execute($"UPDATE \"{db.Schema}\".apollo_security_migrations SET sha256=repeat('0',64)");
        var error=await Assert.ThrowsAsync<PostgresException>(()=>db.ApplySecurityMigration()); Assert.Equal("P0001",error.SqlState);
        Assert.Equal(before,await Fingerprint(db)); await Record("migration-checksum-mismatch",new{result="PASS",sqlState=error.SqlState,beforeSha256=before,afterSha256=await Fingerprint(db)});
    }
}
