using System.Net;
using System.Net.Http.Json;
using Apollo.Backend.Emr;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Apollo.Backend.Tests;

public class ClinicalWorkspacePostgresTests
{
    internal static async Task Seed(IsolatedDatabase db, string idColumn = "opnotesid")
    {
        Assert.Contains(idColumn, new[] { "opnotesid", "opnotestid" });
        await using var c = new NpgsqlConnection(db.ConnectionString); await c.OpenAsync();
        await EmrStore.Execute(c, $"""
            CREATE TABLE opnotes(opnumber text, {idColumn} text PRIMARY KEY, recommendations text);
            CREATE TABLE fixture_access(subject_id uuid, uhid text, opnumber text, opnote_id text, visit_date timestamptz);
            CREATE VIEW apollo_clinical_access AS SELECT * FROM fixture_access
              WHERE current_setting('transaction_read_only')='on';
            INSERT INTO opnotes VALUES('OP-10','note-A',@text),('OP-10','note-B','Order a CBC today.'),('OP-20','note-C',NULL);
            INSERT INTO fixture_access VALUES(@subject,'SYN-100','OP-10','note-A',now()),
              (@subject,'SYN-100','OP-10','note-B',now()),(@subject,'SYN-100','OP-20','note-C',now()),
              (@subject,'SYN-EMPTY',NULL,NULL,NULL);
            """, default, null, ("subject", SyntheticRecommendations.Subject), ("text", FoundryWorkflowTests.Note));
    }
    [PostgresFact]
    public async Task ReadOnlyHospitalAdapter_VerifiesBothSourceIdSpellings_ExactPatientJoinAndSourceIsolation()
    {
        foreach (string idColumn in new[] { "opnotesid", "opnotestid" })
        {
            await using var db = new IsolatedDatabase(); await db.Initialize(); await Seed(db, idColumn);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["ClinicalWorkspace:HospitalMappingVerified"] = "true", ["ClinicalWorkspace:SourceSchema"] = db.Schema,
                ["ConnectionStrings:HospitalReadOnly"] = db.ConnectionString,
            }).Build();
            var source = new HospitalRecommendationSource(config);
            var patient = await source.Search(SyntheticRecommendations.Subject, "SYN-100", default);
            Assert.Equal(3, patient!.Visits.Count);
            Assert.Empty((await source.Search(SyntheticRecommendations.Subject, "SYN-EMPTY", default))!.Visits);
            Assert.Null(await source.Search(Guid.NewGuid(), "SYN-100", default));
            Assert.Null(await source.Search(SyntheticRecommendations.Subject, "SYN-100' OR 1=1 --", default));
            var note = await source.Load(SyntheticRecommendations.Subject, "SYN-100", "OP-10", "note-A", default);
            Assert.Equal(FoundryWorkflowTests.Note, note!.Recommendations);
            Assert.Equal(EmrHash.Text(note.Recommendations), note.SourceHash);
            Assert.Equal("Order a CBC today.", (await source.Load(SyntheticRecommendations.Subject, "SYN-100", "OP-10", "note-B", default))!.Recommendations);
            Assert.Empty((await source.Load(SyntheticRecommendations.Subject, "SYN-100", "OP-20", "note-C", default))!.Recommendations);
            Assert.Null(await source.Load(SyntheticRecommendations.Subject, "SYN-100", "OP-20", "note-A", default));
            Assert.Null(await source.Load(Guid.NewGuid(), "SYN-100", "OP-10", "note-A", default));
            await using var c = new NpgsqlConnection(db.ConnectionString); await c.OpenAsync();
            await using var count = new NpgsqlCommand("SELECT count(*)::int FROM opnotes", c);
            Assert.Equal(3, await count.ExecuteScalarAsync());
        }
    }
    [PostgresFact]
    public async Task IntegratedApi_HospitalReadOnlySource_OfflineFoundry_SqlLedger_ValidatedPostgresRoundTrip()
    {
        await using var db = new IsolatedDatabase(); await db.Initialize(); await Seed(db);
        using var f = new WorkspaceFactory { DatabaseConnection = db.ConnectionString, HospitalSchema = db.Schema };
        using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c); var source = await WorkspaceFactory.Load(c);
        for (int i = 0; i < 2; i++)
        {
            using var response = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(source));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }
        var result = (await c.GetFromJsonAsync<WorkspaceResult>(WorkspaceFactory.ResultUrl(source)))!;
        Assert.Equal("Completed", result.State); Assert.True(result.Extraction!.Saved);
        Assert.Equal(source.SourceHash, result.Extraction.ModelMetadata.SourceIdentity!.SourceHash);
        Assert.Equal(source.OpNoteId, result.Extraction.ModelMetadata.SourceIdentity.OpNoteId);
        Assert.Equal(1, f.Azure.Calls); Assert.Equal(0, f.Local.Calls); Assert.Equal(1, await db.Count("extraction_runs"));
        Assert.Equal(3, await db.Count("extracted_medications")); Assert.Equal(2, await db.Count("extracted_investigations"));
        var other = await WorkspaceFactory.Load(c, "note-B");
        Assert.Null((await c.GetFromJsonAsync<WorkspaceResult>(WorkspaceFactory.ResultUrl(other)))!.Extraction);
        using var denied = f.AuthorizedClient(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync(WorkspaceFactory.ResultUrl(source))).StatusCode);
    }
}
