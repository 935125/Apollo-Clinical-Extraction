using System.Text.Json;
using Npgsql;
using Apollo.Backend.Clinical;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Apollo.Backend.Tests;

public sealed class Phase2DatabaseBoundaryTests
{
    [PostgresFact]
    public async Task ProductionRejectsTheSameActualDatabaseEvenWhenCredentialsAndRoleOptionsDiffer()
    {
        await using var clone = new Stage20Clone(); await clone.Initialize();
        await using var platform = new NpgsqlConnection(clone.ApolloConnection); await platform.OpenAsync();
        await using var hospital = new NpgsqlConnection(clone.RoleConnection); await hospital.OpenAsync();
        await using var platformIdentity = new NpgsqlCommand("SELECT current_database()", platform);
        await using var hospitalIdentity = new NpgsqlCommand("SELECT current_database()", hospital);
        Assert.Equal(await platformIdentity.ExecuteScalarAsync(), await hospitalIdentity.ExecuteScalarAsync());
        using var factory = clone.Factory();
        var values = factory.ExtraConfiguration;
        values["ConnectionStrings:Postgres"] = clone.ApolloConnection;
        values["ConnectionStrings:HospitalReadOnly"] = new NpgsqlConnectionStringBuilder(clone.RoleConnection) { Host = "localhost" }.ConnectionString;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var production = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" }).Environment;
        var source = new EhisRecommendationSource(configuration, production);
        var error = await Assert.ThrowsAsync<ClinicalExtractionException>(() => source.SearchByOpNumber(SyntheticRecommendations.Subject, "SYN-OP-20", default));
        Assert.Equal("EHIS_SOURCE_NOT_VERIFIED", error.Code);
    }

    [PostgresFact]
    public async Task RuntimeRole_CannotDirectlyMutateAnUnassignedHospitalNote()
    {
        await using var clone = new Stage20Clone(); await clone.Initialize(deployableProcedure: true, intId: true, jsonbMessage: true);
        await clone.Execute($"DELETE FROM \"{clone.Schema}\".assignments WHERE opnote_id='3'");
        byte[] sourceBefore = await clone.MessageBytes("3");
        int affected = 0; bool denied = false; string? sqlState = null;
        await using (var connection = new NpgsqlConnection(clone.RoleConnection))
        {
            await connection.OpenAsync();
            await using var role = new NpgsqlCommand("SELECT current_user", connection);
            Assert.Equal(clone.Role, await role.ExecuteScalarAsync());
            try
            {
                // Intentionally bypass all application/procedure guards, on this disposable synthetic row only.
                await using var update = new NpgsqlCommand($"UPDATE \"{clone.Schema}\".opemrnotes_nlp SET ai_extraction_fields='{{\"qualificationTamper\":true}}'::jsonb,updateddate='2001-01-01T00:00:00Z' WHERE id=3", connection);
                affected = await update.ExecuteNonQueryAsync(); denied = affected == 0;
            }
            catch (PostgresException error) when (error.SqlState == "42501") { denied = true; sqlState = error.SqlState; }
        }
        byte[] sourceAfter = await clone.MessageBytes("3");
        bool sourcePreserved = sourceBefore.SequenceEqual(sourceAfter);
        bool unrelatedUnchanged = await clone.Json("1") is null && await clone.Json("2") is null;
        string directory = Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT") ?? Path.GetTempPath();
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "direct-dml-boundary.json"), JsonSerializer.Serialize(new
        {
            database = "disposable synthetic clone", deployedProcedure = "sp_update_opemrnotes_nlp_ai_extraction_v2",
            entitlementRemoved = true, directDmlDenied = denied, affectedRows = affected, sqlState,
            sourcePreserved, unrelatedUnchanged, applicationGuardsInvoked = false,
            releaseClassification = denied ? "VERIFIED" : "FAILED",
            originalAuditIssue = "APOLLO-P0-002"
        }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.True(sourcePreserved); Assert.True(unrelatedUnchanged);
        Assert.True(denied, "RELEASE BLOCKER APOLLO-P0-002: the SQL role directly mutated an unassigned synthetic note. Application guards do not enforce this database boundary.");
    }
}
