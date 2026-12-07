using Apollo.Backend.Emr;
using Apollo.Backend.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class Phase2MigrationTests
{
    [PostgresFact]
    public async Task AdministrativeRunner_AppliesThroughV0013_WithoutNestedTransactions_AndCanReapply()
    {
        await using var database = new IsolatedDatabase(); await database.Initialize();
        var repository = new SqlExtractionRepository(database.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: true);
        await repository.EnsureSchemaAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Emr"] = database.ConnectionString });
        await EmrAdmin.Run(builder, migrate: true, seed: false);
        await EmrAdmin.Run(builder, migrate: true, seed: false);
        await using var connection = new NpgsqlConnection(database.ConnectionString); await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM platform_schema_migrations WHERE version IN ('V0010','V0011','V0012','V0013')", connection);
        Assert.Equal(4L, await command.ExecuteScalarAsync());
        await using var constraint = new NpgsqlCommand("SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid='clinical_export_audit'::regclass AND conname='clinical_export_audit_format_check'", connection);
        string definition = (string)(await constraint.ExecuteScalarAsync())!;
        Assert.Contains("compact-json", definition); Assert.Contains("audit-json", definition);
    }
}
