using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Emr;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Apollo.Backend.Tests;

public sealed class WorkspaceCloudAuthorizationTests
{
    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Apollo.Backend.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    private static IConfiguration Config(string? disabled = null) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
        ["ClinicalWorkspace:CloudProcessingApproved"] = "false",
        ["ClinicalWorkspace:AllowVerifiedSyntheticFoundry"] = disabled == "workspace" ? "false" : "true",
        ["Security:LocalDemoMode"] = disabled == "demo" ? "false" : "true",
        ["Security:SyntheticData:AllowExternalFoundryForVerifiedSynthetic"] = disabled == "external" ? "false" : "true",
    }).Build();

    public static IEnumerable<RecommendationSnapshot> ManifestNotes()
    {
        using var stream = typeof(SyntheticWorkspaceManifest).Assembly.GetManifestResourceStream(SyntheticWorkspaceManifest.ResourceName)!;
        using var json = JsonDocument.Parse(stream);
        var notes = new List<RecommendationSnapshot>();
        foreach (var p in json.RootElement.GetProperty("patients").EnumerateArray())
            foreach (var n in p.GetProperty("encounters").EnumerateArray())
                notes.Add(new(p.GetProperty("uhid").GetString()!, n.GetProperty("opNumber").GetString()!, n.GetProperty("opNoteId").GetString()!,
                    n.GetProperty("visitDate").GetDateTimeOffset(), n.GetProperty("recommendations").GetString()!,
                    n.GetProperty("sourceHash").GetString()!, n.GetProperty("sourceHash").GetString()!, SyntheticWorkspaceManifest.DatasetId));
        return notes;
    }

    [Fact]
    public async Task PartiallyVerifiedDemoNote_DownloadsInAllFormats_WithReviewStatusAndNoRepeatInference()
    {
        var note = ManifestNotes().Single(n => n.Uhid == "SYN-UHID-003" && n.OpNumber == "SYN-OP-003-04");
        var config = Config();
        config["ClinicalWorkspace:Export:AllowVerifiedSyntheticPartialDownloads"] = "true";
        Assert.False(Exports.ClinicalExportEndpoint.PartialAllowed(config, note, new TestEnvironment("Production")));
        Assert.False(Exports.ClinicalExportEndpoint.PartialAllowed(config, note with { VerifiedSyntheticDatasetId = null }, new TestEnvironment("Development")));
        Assert.False(Exports.ClinicalExportEndpoint.PartialAllowed(config, note with { OpNoteId = "unbound" }, new TestEnvironment("Development")));

        using var factory = new WorkspaceFactory { ValidationMode = "FactLevelResilient" };
        factory.Source.Override = note;
        const string line = "Continue THYRONORM 50 mcg once daily before breakfast.";
        factory.Azure.CandidateOverride = new([new("THYRONORM", "50 mcg", null, null, null, "once daily", null, null,
            "before breakfast", "continue", "current_medication", new(line, 1))], [], [], [], []);
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);
        using var extracted = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        extracted.EnsureSuccessStatusCode();
        var result = (await extracted.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Partially Verified", result.State);
        Assert.True(result.ExportAllowed);
        foreach (string format in new[] { "fhir", "csv" })
        {
            using var download = await client.GetAsync(Stage19ExportTests.Url(note, result.ExtractionId.ToString(), format));
            download.EnsureSuccessStatusCode();
            Assert.NotNull(download.Content.Headers.ContentDisposition);
        }
        using var json = await client.PostAsJsonAsync($"{WorkspaceFactory.Base}/extractions/{result.ExtractionId}/save-json?download=true", WorkspaceFactory.Request(note));
        json.EnsureSuccessStatusCode();
        var document = await json.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("partially_verified", document.GetProperty("extraction").GetProperty("verificationStatus").GetString());
        Assert.Equal("Disabled", result.HospitalSave!.Status);
        Assert.False(json.Headers.Contains("X-Apollo-Writeback-Status"));
        Assert.Equal(1, factory.Azure.Calls);
    }

    [Fact]
    public void All53ExactSeededNotes_AreAllowedOnlyWithServerVerifiedProvenanceInDevelopment()
    {
        var notes = ManifestNotes().ToArray(); Assert.Equal(53, notes.Length);
        Assert.Equal(15, notes.Select(n => n.Uhid).Distinct().Count());
        foreach (var note in notes)
        {
            Assert.True(WorkspaceCloudAuthorization.Allows(note, Config(), new TestEnvironment("Development")));
            Assert.False(WorkspaceCloudAuthorization.Allows(note with { VerifiedSyntheticDatasetId = null }, Config(), new TestEnvironment("Development")));
            Assert.False(WorkspaceCloudAuthorization.Allows(note, Config(), new TestEnvironment("Production")));
            Assert.False(WorkspaceCloudAuthorization.Allows(note, Config(), new TestEnvironment("Staging")));
        }
    }
    [Theory]
    [InlineData("workspace")] [InlineData("demo")] [InlineData("external")]
    public void EverySyntheticOptInIsRequired(string disabled) => Assert.False(
        WorkspaceCloudAuthorization.Allows(ManifestNotes().First(), Config(disabled), new TestEnvironment("Development")));

    [Fact]
    public void SyntheticPrefixOrFlag_ChangedContent_CrossOpAndStaleHashes_NeverAuthorizeRealNotes()
    {
        var note = ManifestNotes().First();
        var modified = note.Recommendations + "\nUnreviewed new source content.";
        foreach (var invalid in new[] {
            note with { VerifiedSyntheticDatasetId = "browser-claims-synthetic" },
            note with { Recommendations = modified, SourceHash = EmrHash.Text(modified), SourceVersion = EmrHash.Text(modified) },
            note with { SourceHash = "old" }, note with { SourceVersion = "old" },
            note with { Uhid = "SYN-UHID-999" }, note with { OpNumber = "SYN-OP-002-01" },
            note with { OpNoteId = "SYN-NOTE-002-01" }, note with { VisitDate = note.VisitDate.AddDays(1) },
        }) Assert.False(WorkspaceCloudAuthorization.Allows(invalid, Config(), new TestEnvironment("Development")));
    }
    [Fact]
    public void InstitutionalApprovalStillRequiresBothConfigurationAndReference()
    {
        var note = ManifestNotes().First() with { VerifiedSyntheticDatasetId = null, Recommendations = "Unverified hospital note." };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["ClinicalWorkspace:CloudProcessingApproved"] = "true",
        }).Build();
        Assert.False(WorkspaceCloudAuthorization.Allows(note, config, new TestEnvironment("Production")));
        config["ClinicalWorkspace:CloudApprovalReference"] = "SYNTHETIC-POLICY-TEST-ONLY";
        Assert.True(WorkspaceCloudAuthorization.Allows(note, config, new TestEnvironment("Production")));
    }
    [Fact]
    public void SyntheticProvenanceIsNeverAcceptedThroughSerializedSourceData()
    {
        var note = ManifestNotes().First();
        string json = JsonSerializer.Serialize(note);
        Assert.DoesNotContain("VerifiedSyntheticDatasetId", json);
        var deserialized = JsonSerializer.Deserialize<RecommendationSnapshot>(json)!;
        Assert.Null(deserialized.VerifiedSyntheticDatasetId);
        Assert.False(WorkspaceCloudAuthorization.Allows(deserialized, Config(), new TestEnvironment("Development")));
    }
    [Fact]
    public async Task SeededS1Note_WithoutInstitutionalGrant_UsesOfflineFoundry_AndPersistsValidatedResults()
    {
        var note = ManifestNotes().Single(n => n.Uhid == "SYN-UHID-001" && n.OpNumber == "SYN-OP-001-03");
        using var factory = new WorkspaceFactory { CloudApproved = false };
        factory.Source.Override = note; factory.Azure.Mode = "workspace-s1";
        using var client = factory.AuthorizedClient(); await WorkspaceFactory.Csrf(client);
        for (int i = 0; i < 2; i++)
        {
            using var response = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var result = (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
            Assert.True(result.Extraction!.Saved); Assert.Empty(result.Extraction.Medications);
            Assert.Equal(3, result.Extraction.Investigations.Count);
            Assert.Equal("MicrosoftFoundry", result.Extraction.ModelMetadata.FinalExecutedProvider);
            Assert.Equal(note.SourceHash, result.Extraction.ModelMetadata.SourceIdentity!.SourceHash);
        }
        Assert.Equal(1, factory.Azure.Calls); Assert.Equal(0, factory.Local.Calls); Assert.Equal(1, factory.Repository.Saves);
    }
    [Fact]
    public async Task ExactSeededText_WithoutDatabaseProvenance_RemainsBlockedBeforeInference()
    {
        var note = ManifestNotes().First() with { VerifiedSyntheticDatasetId = null };
        using var factory = new WorkspaceFactory { CloudApproved = false }; factory.Source.Override = note;
        using var client = factory.AuthorizedClient(); await WorkspaceFactory.Csrf(client);
        using var response = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); Assert.Equal(0, factory.Azure.Calls); Assert.Equal(0, factory.Local.Calls);
    }
}
