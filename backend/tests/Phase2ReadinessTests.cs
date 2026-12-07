using Apollo.Backend.Configuration;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Apollo.Backend.Tests;

public sealed class Phase2ReadinessTests
{
    private static IHostEnvironment EnvironmentFor(string name) => new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = name }).Environment;

    [Fact]
    public async Task ProductionReadinessFailsWithoutApprovedIdentityBeforeOpeningDependencies()
    {
        var check = new ClinicalReadinessHealthCheck(new ConfigurationBuilder().Build(), EnvironmentFor("Production"));
        var result = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, result.Status); Assert.Equal("INSTITUTIONAL_IDENTITY_MAPPING_NOT_VERIFIED", result.Description);
    }

    [PostgresFact]
    public async Task ProductionReadinessRejectsAReachableDatabaseWithoutRequiredDurableStores()
    {
        await using var database = new IsolatedDatabase(); await database.Initialize();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = database.ConnectionString,
            ["Security:ClinicalSubjectMapping:ApprovalReference"] = "SYNTHETIC-TEST-ONLY",
            ["Security:ClinicalSubjectMapping:Mappings:0:Issuer"] = "https://synthetic.invalid",
            ["Security:ClinicalSubjectMapping:Mappings:0:Subject"] = "synthetic",
            ["Security:ClinicalSubjectMapping:Mappings:0:ClinicalSubjectId"] = Guid.NewGuid().ToString(),
            ["Security:ClinicalSubjectMapping:Mappings:0:Role"] = "Doctor",
            ["Security:ClinicalSubjectMapping:Mappings:0:Active"] = "true"
        }).Build();
        var result = await new ClinicalReadinessHealthCheck(config, EnvironmentFor("Production")).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, result.Status); Assert.Equal("REQUIRED_DURABLE_STORES_OR_MIGRATIONS_NOT_READY", result.Description);
    }

    [PostgresFact]
    public async Task EhisCatalogReadinessRejectsRemovedEntitlementViewWithoutModifyingSource()
    {
        await using var clone = new Stage20Clone(); await clone.Initialize(); using var factory = clone.Factory();
        var values = factory.ExtraConfiguration; values["ConnectionStrings:Postgres"] = clone.ApolloConnection;
        var source = new EhisRecommendationSource(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), EnvironmentFor("Development"));
        byte[] before = await clone.MessageBytes(); await source.VerifyReadiness(default);
        await clone.Execute($"DROP VIEW \"{clone.Schema}\".apollo_clinical_access");
        await Assert.ThrowsAsync<Apollo.Backend.Clinical.ClinicalExtractionException>(() => source.VerifyReadiness(default));
        byte[] after = await clone.MessageBytes(); Assert.Equal(before, after); Assert.Null(await clone.Json());
    }
}
