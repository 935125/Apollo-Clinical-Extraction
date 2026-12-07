using Apollo.Backend.Security;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Apollo.Backend.Configuration;

// Production readiness inspects configuration/catalogs only. It never queries patient rows or calls inference.
public sealed class ClinicalReadinessHealthCheck(IConfiguration configuration, IHostEnvironment environment) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (environment.IsDevelopment()) return HealthCheckResult.Healthy("Development mode; institutional release prerequisites are not asserted.");
        var mapping = configuration.GetSection("Security:ClinicalSubjectMapping").Get<ClinicalSubjectMappingOptions>();
        if (mapping is null || string.IsNullOrWhiteSpace(mapping.ApprovalReference)
            || !mapping.Mappings.Any(m => m.Active && m.ClinicalSubjectId != Guid.Empty && !string.IsNullOrWhiteSpace(m.Issuer)
                && !string.IsNullOrWhiteSpace(m.Subject) && m.Role is "Doctor" or "ClinicalReviewer" or "Administrator")
            || mapping.Mappings.GroupBy(m => (m.Issuer, m.Subject)).Any(g => g.Count() != 1))
            return HealthCheckResult.Unhealthy("INSTITUTIONAL_IDENTITY_MAPPING_NOT_VERIFIED");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            async Task<bool> Store(string? connectionString, string[] required, bool migrations)
            {
                if (string.IsNullOrWhiteSpace(connectionString)) return false;
                await using var connection = new NpgsqlConnection(PostgresConnectionPolicy.Normalize(connectionString)); await connection.OpenAsync(timeout.Token);
                await using var query = new NpgsqlCommand("SELECT bool_and(to_regclass(name) IS NOT NULL) FROM unnest(@names::text[]) name", connection);
                query.Parameters.AddWithValue("names", required);
                if (await query.ExecuteScalarAsync(timeout.Token) is not true) return false;
                if (!migrations) return true;
                await using var versions = new NpgsqlCommand("SELECT count(*)=4 FROM platform_schema_migrations WHERE version IN ('V0010','V0011','V0012','V0013')", connection);
                return await versions.ExecuteScalarAsync(timeout.Token) is true;
            }
            string? platform = configuration.GetConnectionString("Postgres");
            if (!await Store(platform, ["inference_execution_ledger", "clinical_export_audit", "platform_schema_migrations"], true)
                || !await Store(configuration.GetConnectionString("Emr") ?? platform,
                    ["emr_doctors", "emr_sessions", "emr_outbox_events", "emr_processed_messages", "emr_extraction_links"], false))
                return HealthCheckResult.Unhealthy("REQUIRED_DURABLE_STORES_OR_MIGRATIONS_NOT_READY");
            if ((configuration["ClinicalWorkspace:SourceKind"] ?? "EhisProcedure") != "EhisProcedure")
                return HealthCheckResult.Unhealthy("CLINICAL_SOURCE_READINESS_NOT_VERIFIED");
            await new EhisRecommendationSource(configuration, environment).VerifyReadiness(timeout.Token);
            return HealthCheckResult.Healthy("Durable stores and approved EHIS metadata verified; external identity/provider authentication requires separate release evidence.");
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        { return HealthCheckResult.Unhealthy("CLINICAL_DEPENDENCY_NOT_READY: " + error.GetType().Name); }
    }
}
