using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Apollo.Backend.Exports;

namespace Apollo.Backend.Tests;

public sealed class RemediationExportReferenceTests
{
    [Fact]
    public async Task SeparateAuditDownloadResolvesTheExactCompactChecksumWithoutChangingTheSchemaOrHashDefinition()
    {
        using var factory = new WorkspaceFactory { AllowPartialExport = true };
        var source = Stage19ExportTests.Source(); factory.Source.Override = source;
        var saved = Stage19ExportTests.Saved(source);
        await factory.Repository.SaveExtractionAsync(saved.ExtractionId, saved);
        using var client = factory.AuthorizedClient();
        using var compactResponse = await client.GetAsync(Stage19ExportTests.Url(source, saved.ExtractionId, "json"));
        compactResponse.EnsureSuccessStatusCode();
        using var compact = JsonDocument.Parse(await compactResponse.Content.ReadAsByteArrayAsync());
        string hash = compact.RootElement.GetProperty("auditRef").GetProperty("auditExportSha256").GetString()!;
        string timestamp = compact.RootElement.GetProperty("exportedAt").GetString()!;
        Assert.Equal("apollo.clinical.compact.v1", compact.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal(hash, compactResponse.Headers.GetValues("X-Apollo-Audit-Sha256").Single());
        string url = Stage19ExportTests.Url(source, saved.ExtractionId, "audit-json")
            + "&auditExportedAt=" + Uri.EscapeDataString(timestamp) + "&auditSha256=" + hash;
        using var auditResponse = await client.GetAsync(url); auditResponse.EnsureSuccessStatusCode();
        byte[] bytes = await auditResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        using var repeat = await client.GetAsync(url); Assert.Equal(bytes, await repeat.Content.ReadAsByteArrayAsync());
        using var audit = JsonDocument.Parse(bytes);
        Assert.Equal(ClinicalExportProjection.Version, audit.RootElement.GetProperty("schemaVersion").GetString());
        using var tampered = await client.GetAsync(url.Replace(hash, new string('0', 64)));
        Assert.Equal(HttpStatusCode.Conflict, tampered.StatusCode);
        Assert.Contains("AUDIT_REFERENCE_UNAVAILABLE", await tampered.Content.ReadAsStringAsync());
        using var denied = factory.AuthorizedClient(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync(url)).StatusCode);
        Assert.Equal(0, factory.Azure.Calls);
    }
}
