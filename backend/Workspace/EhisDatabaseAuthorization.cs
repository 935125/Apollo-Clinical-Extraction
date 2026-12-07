using Npgsql;

namespace Apollo.Backend.Workspace;

// Catalog-only validation of an explicitly approved database-principal authorization contract.
// Configuration fingerprints are deployment inputs, never browser input or proof of institutional approval.
internal static class EhisDatabaseAuthorization
{
    internal static async Task Verify(IConfiguration configuration, NpgsqlConnection connection,
        NpgsqlTransaction transaction, string schema, Guid? expectedSubject, CancellationToken ct)
    {
        string? digest = configuration["ClinicalWorkspace:WriteBack:ApprovedSecurityMigrationSha256"];
        string? guard = configuration["ClinicalWorkspace:WriteBack:ApprovedMutationGuardSha256"];
        string? owner = configuration["ClinicalWorkspace:WriteBack:ExpectedProcedureOwner"];
        if (digest is not { Length: 64 } || !digest.All(Uri.IsHexDigit)
            || guard is not { Length: 64 } || !guard.All(Uri.IsHexDigit) || string.IsNullOrWhiteSpace(owner))
            throw EhisRecommendationSource.Unverified();
        await using var check = new NpgsqlCommand($"""
            SELECT session_user=current_user AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolbypassrls
                AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication
                AND NOT EXISTS(SELECT 1 FROM pg_auth_members WHERE member=r.oid)
                AND c.relowner<>r.oid AND c.relrowsecurity AND c.relforcerowsecurity
                AND (SELECT count(*)=2 FROM pg_policy WHERE polrelid=c.oid)
                AND EXISTS(SELECT 1 FROM {schema}.apollo_security_migrations WHERE version='V0014' AND sha256=@digest)
                AND EXISTS(SELECT 1 FROM pg_trigger t JOIN pg_proc p ON p.oid=t.tgfoid
                    WHERE t.tgrelid=c.oid AND t.tgname='apollo_output_guard' AND t.tgenabled='O' AND NOT t.tgisinternal
                    AND NOT p.prosecdef AND p.proowner=c.relowner
                    AND encode(sha256(convert_to(pg_get_functiondef(p.oid),'UTF8')),'hex')=@guard)
                AND EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace JOIN pg_roles o ON o.oid=p.proowner
                    WHERE n.nspname=@schema AND p.proname='sp_update_opemrnotes_nlp_ai_extraction_v2'
                    AND p.prosecdef AND o.rolname=@owner AND NOT o.rolcanlogin AND NOT o.rolsuper AND NOT o.rolbypassrls
                    AND NOT o.rolcreatedb AND NOT o.rolcreaterole AND NOT o.rolreplication AND p.proowner<>c.relowner
                    AND NOT EXISTS(SELECT 1 FROM pg_auth_members WHERE member=o.oid)
                    AND p.proconfig=ARRAY['search_path=pg_catalog, pg_temp']::text[])
                AND {schema}.apollo_bound_subject() IS NOT NULL,
                {schema}.apollo_bound_subject()
            FROM pg_roles r JOIN pg_class c ON c.oid=to_regclass(@table) WHERE r.rolname=current_user
            """, connection, transaction);
        check.Parameters.AddWithValue("schema",schema.Trim('"'));
        check.Parameters.AddWithValue("table",schema+".opemrnotes_nlp");
        check.Parameters.AddWithValue("digest",digest.ToLowerInvariant());
        check.Parameters.AddWithValue("guard",guard.ToLowerInvariant());
        check.Parameters.AddWithValue("owner",owner);
        await using var reader=await check.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || reader.IsDBNull(0) || !reader.GetBoolean(0)
            || reader.IsDBNull(1) || expectedSubject is { } subject && reader.GetGuid(1)!=subject
            || await reader.ReadAsync(ct)) throw EhisRecommendationSource.Unverified();
    }
}
