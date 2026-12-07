using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Emr;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Tests;

public sealed class EhisRecommendationTextTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoteEnvelope_ReturnsOnlyEnteredText(bool isJsonb)
    {
        const string text="Blood tests for CBP, ESR, Creatinine and review. Protection from cold advised.";
        Assert.Equal(text,EhisRecommendationSource.ExtractRecommendations(JsonSerializer.Serialize(new { note=text }),isJsonb));
        const string multiline="  Review after one week.\nBring \"previous reports\".\n";
        Assert.Equal(multiline,EhisRecommendationSource.ExtractRecommendations(JsonSerializer.Serialize(new { note=multiline }),isJsonb));
    }

    [Theory]
    [InlineData("Blood tests for CBP, ESR, Creatinine and review.")]
    [InlineData("  Review after one week.\nBring reports.\n")]
    [InlineData("{Patient reports cold sensitivity; review advised.}")]
    public void UnwrappedFreeText_IsPreserved(string text) =>
        Assert.Equal(text,EhisRecommendationSource.ExtractRecommendations(text,false));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SupportedNestedAndStringEnvelopesPreserveUnicodeAndEscapes(bool jsonb)
    {
        const string text = "  🩺 Review \"reports\".\nहिंदी தமிழ் follow-up.  ";
        Assert.Equal(text, EhisRecommendationSource.ExtractRecommendations(JsonSerializer.Serialize(text), jsonb));
        Assert.Equal(text, EhisRecommendationSource.ExtractRecommendations(JsonSerializer.Serialize(new { message = new { note = text } }), jsonb));
        Assert.Equal("", EhisRecommendationSource.ExtractRecommendations(null, jsonb));
        Assert.Equal("", EhisRecommendationSource.ExtractRecommendations("{\"note\":null}", jsonb));
        // A clinical string containing JSON is not deserialized a second time.
        const string literal = "{\"note\":\"quoted source\"}";
        Assert.Equal(literal, EhisRecommendationSource.ExtractRecommendations(JsonSerializer.Serialize(literal), jsonb));
    }

    [Theory]
    [InlineData("{\"unrelated\":\"metadata\"}")]
    [InlineData("{\"note\":\"incomplete\"")]
    [InlineData("{\"note\":[\"unsupported\"]}")]
    [InlineData("{\"note\":\"one\",\"text\":\"different\"}")]
    [InlineData("[\"unsupported\"]")]
    public void UnsupportedOrAmbiguousStructuredContentNeverBecomesClinicalText(string raw)
    {
        foreach (bool jsonb in new[] { false, true })
        {
            var error = Assert.Throws<Apollo.Backend.Clinical.ClinicalExtractionException>(() => EhisRecommendationSource.ExtractRecommendations(raw, jsonb));
            Assert.Equal("EHIS_MESSAGE_FORMAT_UNSUPPORTED", error.Code);
        }
    }

    [PostgresFact]
    public async Task NoteEnvelope_LoadsAsFreeText_AndWriteBackPreservesOriginalMessage()
    {
        foreach(bool jsonb in new[]{false,true})
        {
            await using var db=new Stage20Clone();await db.Initialize(jsonbMessage:jsonb);
            await using(var connection=new NpgsqlConnection(db.ApolloConnection))
            {
                await connection.OpenAsync();
                await using var update=new NpgsqlCommand($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message=@message WHERE id='1'",connection);
                update.Parameters.AddWithValue("message",jsonb?NpgsqlDbType.Jsonb:NpgsqlDbType.Text,JsonSerializer.Serialize(new { note=Stage19ExportTests.Note }));
                await update.ExecuteNonQueryAsync();
            }
            var before=await db.MessageBytes();
            using var factory=db.Factory();factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
            using var client=factory.AuthorizedClient();await WorkspaceFactory.Csrf(client);
            var note=await Stage20Clone.Load(client);
            Assert.Equal(Stage19ExportTests.Note,note.Recommendations);
            Assert.Equal(EmrHash.Text(Stage19ExportTests.Note),note.SourceHash);
            var bound=(await factory.Services.GetRequiredService<IRecommendationSource>().Load(SyntheticRecommendations.Subject,note.Uhid,note.OpNumber,note.OpNoteId,default))!;
            Assert.NotNull(bound.SourceRawMessage);

            using var response=await client.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(note));
            response.EnsureSuccessStatusCode();
            var result=(await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
            Assert.Equal("Saved",result.HospitalSave!.Status);
            Assert.Equal(before,await db.MessageBytes());
            Assert.NotNull(await db.Json());Assert.Null(await db.Json("2"));
        }
    }
}
