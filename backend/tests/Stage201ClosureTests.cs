using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Workspace;
using Apollo.Backend.Exports;

namespace Apollo.Backend.Tests;

public class Stage201ClosureTests
{
    [Theory]
    [InlineData("Prednisolone", null, null, "8638", "8638", "exact")]
    [InlineData("Prednisolone acetate", null, null, "8638", null, "broader")]
    [InlineData("Prednisolone", "ophthalmic suspension", null, "8638", "8638", "exact")]
    [InlineData("Prednisolone acetate", "ophthalmic suspension", "1%", "8638", null, "broader")]
    [InlineData("Moxifloxacin", "ophthalmic solution", null, "139462", "139462", "exact")]
    [InlineData("Methotrexate", null, null, "6851", "6851", "exact")]
    [InlineData("Glycomet GP", null, null, "6809", null, "ambiguous")]
    [InlineData("Dolo", null, null, "161", null, "broader")]
    public void DocumentedIngredientIdentity(string name, string? form, string? strength,
        string candidate, string? accepted, string classification)
    {
        string note = string.Join(" ", new[] {name, strength, form}.Where(x => x != null)) + ".";
        var item = FoundryValidatorOncologyTests.Med(name, note, formulation:form, strength:strength);
        var result = new ClinicalResultValidator().Map(new([item], []), note, "synthetic-identity");
        var medication = Assert.Single(result.Medications);
        Assert.Equal(name, medication.Name);
        Assert.Equal(candidate, medication.Normalization.CandidateCode);
        Assert.Equal(accepted, medication.Normalization.MatchedCode);
        Assert.Equal(classification, medication.Normalization.SemanticStatus);
        Assert.Equal(accepted is null ? "uncertain" : "matched", medication.Normalization.Status);
        Assert.Equal(strength, medication.Strength);
        Assert.Equal(form, medication.Formulation);
        Assert.True(medication.Evidence!.Verified);
        Assert.Equal(note, note[medication.Evidence.Start!.Value..medication.Evidence.End!.Value]);
    }

    [PostgresFact]
    public async Task ExactFiveLineNote_ProducesSixGroundedFacts_FromPersistedResult()
    {
        const string note = """
            MRI LS spine report reviewed.

            Continue physiotherapy and regular back exercises.

            Continue GABAPIN 300 mg twice daily for one month.

            Left S1 root block to be considered if leg pain persists.

            Do not lift weights for three months.
            """;
        await using var db = new Stage20Clone();
        await db.Initialize();
        await using (var connection = new Npgsql.NpgsqlConnection(db.ApolloConnection))
        {
            await connection.OpenAsync();
            await using var command = new Npgsql.NpgsqlCommand($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message=@note WHERE id='1'", connection);
            command.Parameters.AddWithValue("note", note);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }
        using var factory = db.Factory();
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);
        var source = await Stage20Clone.Load(client);
        Assert.Equal(note, source.Recommendations);
        using var extract = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(source));
        extract.EnsureSuccessStatusCode();
        var result = await extract.Content.ReadFromJsonAsync<WorkspaceResult>();
        using var save = await client.PostAsJsonAsync($"{WorkspaceFactory.Base}/extractions/{result!.ExtractionId}/save-json?download=true", WorkspaceFactory.Request(source));
        save.EnsureSuccessStatusCode();
        var document = await save.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Saved",result.HospitalSave!.Status);
        Stage21ProcedureTests.AssertSameExtraction(document, (await db.Json())!.Value);
        string[] groups = ["medications", "investigations", "followUps", "careAdvice", "otherRecommendations"];
        Assert.Equal(new[] {1,1,0,3,1}, groups.Select(key => document.GetProperty(key).GetArrayLength()));
        foreach (var fact in groups.SelectMany(key => document.GetProperty(key).EnumerateArray()))
        {
            var evidence = fact.GetProperty("evidence");
            Assert.True(evidence.GetProperty("sourceGrounded").GetBoolean());
            Assert.Equal(evidence.GetProperty("quote").GetString(), note[evidence.GetProperty("startChar").GetInt32()..evidence.GetProperty("endChar").GetInt32()]);
        }
        Assert.Equal("report_reviewed", document.GetProperty("investigations")[0].GetProperty("orderIntent").GetString());
        Assert.Equal("under_consideration", document.GetProperty("otherRecommendations")[0].GetProperty("procedureIntent").GetString());
        Assert.Equal(1, factory.Azure.Calls);
        Assert.Equal(0, factory.Local.Calls);
    }
}
