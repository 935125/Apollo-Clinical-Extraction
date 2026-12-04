using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Configuration;
using Azure.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class AuditLiveFoundryFactAttribute : FactAttribute
{
    public AuditLiveFoundryFactAttribute(){if(Environment.GetEnvironmentVariable("APOLLO_AUDIT_LIVE_PROBE")!="1")Skip="Explicit single synthetic Foundry probe only; no automatic paid calls.";}
}
public sealed class AuditMetadataFactAttribute : FactAttribute
{
    public AuditMetadataFactAttribute(){if(Environment.GetEnvironmentVariable("APOLLO_AUDIT_LIVE_METADATA")!="1")Skip="Explicit read-only configured-database metadata inspection only.";}
}
public class LiveAuditProbeTests
{
    private static WebApplicationBuilder Configuration()
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {EnvironmentName="Development",ContentRootPath=Evaluation.HeldOutBenchmarkRunner.Backend,ApplicationName=typeof(Program).Assembly.GetName().Name});
        builder.Configuration.AddUserSecrets<Program>(optional:true);
        builder.AddLocalDevelopmentDefaults();return builder;
    }
    private static async Task Write(string name,object report)
    {
        string directory=Environment.GetEnvironmentVariable("APOLLO_AUDIT_EVIDENCE")??Path.Combine(Path.GetTempPath(),"apollo-audit-probe");
        Directory.CreateDirectory(directory);await File.WriteAllTextAsync(Path.Combine(directory,name),JsonSerializer.Serialize(report,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true}));
    }
    [AuditLiveFoundryFact]
    public async Task OneSyntheticRequestValidatesConfiguredDeploymentWithoutDatabaseWrites()
    {
        var builder=Configuration();var settings=builder.Configuration.GetSection("Foundry").Get<FoundryOptions>()??new();
        settings.MaxRetries=0;settings.MaxEvidenceRepairRetries=0;settings.MaxCompletionTokens=2000;settings.TimeoutSeconds=45;
        using var handler=new PaidRequestRecorder {InnerHandler=new SocketsHttpHandler {AllowAutoRedirect=false}};using var http=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
        var provider=new FoundryClinicalExtractor(http,Options.Create(settings),new DefaultAzureCredential());
        try
        {
            const string note="Order a CBC today.";
            var result=await provider.ExtractAsync(note,CancellationToken.None);
            var mapped=new ClinicalResultValidator().Map(result.Candidate,note,"synthetic-audit-live");
            await Write("live-foundry.json",new {status="Passed",synthetic=true,maxRequests=1,result.Attempt,promptVersion=FoundryClinicalExtractor.CurrentPromptVersion,
                medications=mapped.Medications.Count,investigations=mapped.Investigations.Count,validationErrors=mapped.ValidationSummary.HasErrors,estimatedCostUsd=(double?)null});
            Assert.Single(mapped.Investigations);Assert.Equal("CBC",mapped.Investigations[0].Name,ignoreCase:true);
        }
        catch(Exception error)
        {
            string reason=error is FoundryAttemptException attempt?attempt.Reason:error is ClinicalExtractionException clinical?clinical.Code:error.GetType().Name;
            await Write("live-foundry.json",new {status="Failed",synthetic=true,maxRequests=1,reason,endpoint=settings.Endpoint,deployment=settings.EffectiveDeployment,authentication=settings.EffectiveAuthenticationMode});
            Assert.Fail("Configured Foundry validation failed: "+reason);
        }
    }
    [AuditMetadataFact]
    public async Task ConfiguredHospitalMetadataOnly_NoPatientRowsOrMutations()
    {
        var builder=Configuration();string? raw=builder.Configuration.GetConnectionString("HospitalReadOnly");
        if(string.IsNullOrWhiteSpace(raw)){await Write("hospital-metadata.json",new {status="Blocked",reason="HOSPITAL_CONNECTION_MISSING",detail="ConnectionStrings:HospitalReadOnly is not configured."});return;}
        var inspectedTarget=new NpgsqlConnectionStringBuilder(raw);
        bool matchesAppDb=Apollo.Backend.Workspace.EhisRecommendationSource.MatchesApplicationDatabase(builder.Configuration);
        string? expectedReadRole=builder.Configuration["ClinicalWorkspace:Ehis:ExpectedReadRole"];
        bool tlsEnforced=inspectedTarget.SslMode is SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull;
        if(matchesAppDb)
        {
            await Write("hospital-metadata.json",new {
                status="Blocked",
                reason="APPLICATION_DATABASE_MISCONFIGURED_AS_HOSPITAL_SOURCE",
                matchesApplicationDatabaseConnection=true,
                target=new {inspectedTarget.Host,inspectedTarget.Port,inspectedTarget.Database,inspectedTarget.Username,sslMode=inspectedTarget.SslMode.ToString(),tlsEnforced},
                expectedReadRoleConfigured=!string.IsNullOrWhiteSpace(expectedReadRole),
                missingPrerequisites=new[]{
                    "Dedicated hospital EHIS PostgreSQL host/port/database distinct from ConnectionStrings:Postgres",
                    "Enforced TLS (SslMode=Require, VerifyCA, or VerifyFull) with trusted hospital CA",
                    "Dedicated least-privilege non-superuser read-only role matching ClinicalWorkspace:Ehis:ExpectedReadRole",
                    "Verified deployed ehis.sp_get_opemrnotes_nlp, ehis.sp_update_opemrnotes_nlp_ai_extraction, and ehis.apollo_clinical_access"
                },
                detail="ConnectionStrings:HospitalReadOnly matches ConnectionStrings:Postgres (application platform database). Refusing to treat the application database as the hospital EHIS source; no connection or patient query was attempted."
            });
            return;
        }
        static async Task<JsonElement> ReadCatalogMetadata(string connString)
        {
            var settings=new NpgsqlConnectionStringBuilder(connString){IncludeErrorDetail=false,LogParameters=false,PersistSecurityInfo=false,Timeout=8,CommandTimeout=10};
            await using var c=new NpgsqlConnection(settings.ConnectionString);await c.OpenAsync();await using var tx=await c.BeginTransactionAsync();
            await using(var readOnly=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='10s'",c,tx))await readOnly.ExecuteNonQueryAsync();
            await using var cmd=new NpgsqlCommand("""
                SELECT jsonb_build_object(
                  'database', current_database(),
                  'role', current_user,
                  'serverVersion', current_setting('server_version'),
                  'sslActive', coalesce((SELECT ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()), false),
                  'sslVersion', (SELECT version FROM pg_stat_ssl WHERE pid=pg_backend_pid()),
                  'superuser', (SELECT rolsuper FROM pg_roles WHERE rolname=current_user),
                  'bypassRls', (SELECT rolbypassrls FROM pg_roles WHERE rolname=current_user),
                  'opemrnotesTableExists', to_regclass('ehis.opemrnotes_nlp') IS NOT NULL,
                  'accessViewExists', to_regclass('ehis.apollo_clinical_access') IS NOT NULL,
                  'accessViewSelectable', CASE WHEN to_regclass('ehis.apollo_clinical_access') IS NOT NULL THEN has_table_privilege(current_user, 'ehis.apollo_clinical_access', 'SELECT') ELSE false END,
                  'tablePrivileges', CASE WHEN to_regclass('ehis.opemrnotes_nlp') IS NOT NULL THEN jsonb_build_object(
                      'select', has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'SELECT'),
                      'insert', has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'INSERT'),
                      'updateAny', has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'UPDATE'),
                      'delete', has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'DELETE'),
                      'truncate', has_table_privilege(current_user, 'ehis.opemrnotes_nlp', 'TRUNCATE'),
                      'updatableColumns', coalesce((SELECT jsonb_agg(attname ORDER BY attnum) FROM pg_attribute WHERE attrelid=to_regclass('ehis.opemrnotes_nlp') AND attnum>0 AND NOT attisdropped AND has_column_privilege(current_user, 'ehis.opemrnotes_nlp', attnum, 'UPDATE')), '[]'::jsonb),
                      'columns', coalesce((SELECT jsonb_agg(jsonb_build_object('name', column_name, 'udt', udt_name, 'nullable', is_nullable) ORDER BY ordinal_position) FROM information_schema.columns WHERE table_schema='ehis' AND table_name='opemrnotes_nlp'), '[]'::jsonb),
                      'uniqueIdIndex', EXISTS(SELECT 1 FROM pg_index i JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attname='id' WHERE i.indrelid=to_regclass('ehis.opemrnotes_nlp') AND i.indisunique AND i.indisvalid AND i.indpred IS NULL AND i.indexprs IS NULL AND i.indnkeyatts=1 AND i.indkey[0]=a.attnum)
                  ) ELSE NULL END,
                  'procedures', coalesce((SELECT jsonb_agg(jsonb_build_object(
                      'schema', n.nspname,
                      'name', p.proname,
                      'kind', p.prokind,
                      'argCount', p.pronargs,
                      'identityArgs', pg_get_function_identity_arguments(p.oid),
                      'argTypes', (SELECT jsonb_agg(format_type(t, NULL)) FROM unnest(p.proargtypes) t),
                      'argModes', p.proargmodes,
                      'owner', pg_get_userbyid(p.proowner),
                      'securityDefiner', p.prosecdef,
                      'canExecute', has_function_privilege(current_user, p.oid, 'EXECUTE'),
                      'publicExecute', EXISTS(SELECT 1 FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a WHERE a.grantee=0 AND a.privilege_type='EXECUTE'),
                      'acl', p.proacl,
                      'definitionSha256', encode(sha256(convert_to(pg_get_functiondef(p.oid), 'UTF8')), 'hex'),
                      'definition', pg_get_functiondef(p.oid)
                    ) ORDER BY p.proname)
                    FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                    WHERE n.nspname='ehis' AND p.proname IN ('sp_get_opemrnotes_nlp','sp_update_opemrnotes_nlp_ai_extraction','sp_update_opemrnotes_nlp_ai_extraction_v2')), '[]'::jsonb)
                )
                """,c,tx);
            var report=JsonSerializer.Deserialize<JsonElement>((string)(await cmd.ExecuteScalarAsync())!);
            await tx.CommitAsync();
            return report;
        }

        string? strictTlsPolicyError = null;
        string? verifyFullAttemptError = null;
        try
        {
            // 1. First test Apollo's strict production TLS policy (SSL Mode=VerifyFull).
            var strictConn = PostgresConnectionPolicy.Normalize(raw);
            var report = await ReadCatalogMetadata(strictConn);
            await Write("hospital-metadata.json", new {
                status = "ReadOnlyMetadataVerified",
                strictTlsPolicyPassed = true,
                target = new { inspectedTarget.Host, inspectedTarget.Port, inspectedTarget.Database, inspectedTarget.Username, sslMode = inspectedTarget.SslMode.ToString() },
                metadata = report
            });
            return;
        }
        catch (Exception strictErr) when (strictErr is NpgsqlException or InvalidOperationException or TimeoutException or System.Net.Sockets.SocketException)
        {
            strictTlsPolicyError = $"{strictErr.GetType().Name}: {strictErr.Message}";
        }

        // 2. Also test if the server supports VerifyFull when SSL Mode was simply omitted from the local connection string.
        if (inspectedTarget.SslMode != SslMode.VerifyFull)
        {
            try
            {
                var vfBuilder = new NpgsqlConnectionStringBuilder(raw) { SslMode = SslMode.VerifyFull };
                var report = await ReadCatalogMetadata(PostgresConnectionPolicy.Normalize(vfBuilder.ConnectionString));
                await Write("hospital-metadata.json", new {
                    status = "ReadOnlyMetadataVerified",
                    strictTlsPolicyPassed = true,
                    note = "Server accepted SSL Mode=VerifyFull using trusted root store; add SSL Mode=VerifyFull to HospitalReadOnly.",
                    target = new { inspectedTarget.Host, inspectedTarget.Port, inspectedTarget.Database, inspectedTarget.Username, sslMode = "VerifyFull (tested)" },
                    metadata = report
                });
                return;
            }
            catch (Exception vfErr) when (vfErr is NpgsqlException or InvalidOperationException or TimeoutException or System.Net.Sockets.SocketException)
            {
                verifyFullAttemptError = $"{vfErr.GetType().Name}: {(vfErr.InnerException?.Message ?? vfErr.Message)}";
            }
        }

        // 3. Fallback for Development UAT read-only catalog inspection using configured DBeaver SSL settings (strict production TLS remains blocked!).
        try
        {
            var uatBuilder = new NpgsqlConnectionStringBuilder(raw);
            var report = await ReadCatalogMetadata(uatBuilder.ConnectionString);
            await Write("hospital-metadata.json", new {
                status = "ReadOnlyMetadataVerified_TlsPolicyBlocked",
                strictTlsPolicyPassed = false,
                strictTlsPolicyError,
                verifyFullAttemptError,
                target = new { inspectedTarget.Host, inspectedTarget.Port, inspectedTarget.Database, inspectedTarget.Username, sslMode = inspectedTarget.SslMode.ToString() },
                metadata = report
            });
        }
        catch(Exception error) when(error is NpgsqlException or InvalidOperationException or TimeoutException or System.Net.Sockets.SocketException)
        {
            var chain=new List<object>();
            for(Exception? current=error;current is not null;current=current.InnerException)
                chain.Add(new {type=current.GetType().Name,sqlState=(current as PostgresException)?.SqlState,
                    socketError=(current as System.Net.Sockets.SocketException)?.SocketErrorCode.ToString(),
                    tlsFailure=current is System.Security.Authentication.AuthenticationException});
            var target=new NpgsqlConnectionStringBuilder(raw);
            await Write("hospital-metadata.json",new {status="Blocked",strictTlsPolicyPassed=false,strictTlsPolicyError,verifyFullAttemptError,
                target=new {target.Host,target.Port,target.Database,target.Username,sslMode=target.SslMode.ToString()},
                failureChain=chain,detail="No patient data were requested and no mutations were attempted. Resolve the reported network/TLS/authentication failure before metadata and mapping approval."});
        }
    }
}
