using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Xunit.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Apollo.Backend.Tests;

public sealed record RecommendationCase(string Name, string Source, ClinicalCandidate Candidate,
    string[] Medications, string[] Investigations, string[] FollowUps, string[] CareAdvice, string[] Other, bool RequiresReview = false);

/// <summary>Engineer-authored source/expected regression annotations; offline fixtures, not held-out clinical qualification.</summary>
public sealed class Stage18RecommendationTests(ITestOutputHelper output)
{
    public const string ThyronormNote = "SYNTHETIC DEVELOPMENT RECORD - NOT A REAL PATIENT.\n\nContinue TAB THYRONORM 50 mcg once daily before breakfast.\nTSH AND FREE T4.\nReview after six weeks with reports.\nRegular walking and weight management advised.";
    private static CandidateEvidence E(string quote, int occurrence = 1) => new(quote, occurrence);
    private static CandidateFollowUp F(string instruction, string? timing = null, string[]? documents = null, bool conditional = false, string? condition = null, int occurrence = 1)
        => new(instruction, timing, null, documents?.ToList() ?? [], null, conditional, condition, E(instruction, occurrence));
    private static CandidateCareAdvice C(string category, string instruction, string? quote = null, string? frequency = null, string? duration = null, string? goal = null)
        => new(category, instruction, frequency, duration, goal, null, E(quote ?? instruction));
    private static CandidateOtherRecommendation O(string instruction, string subcategory = "clinical_administration", string? timing = null)
        => new(instruction, subcategory, timing, null, E(instruction));
    private static ClinicalCandidate Candidate(CandidateFollowUp[]? f = null, CandidateCareAdvice[]? c = null, CandidateOtherRecommendation[]? o = null)
        => new([], [], f?.ToList() ?? [], c?.ToList() ?? [], o?.ToList() ?? []);

    public static ClinicalCandidate ThyronormCandidate() => new([
        new("THYRONORM", "50 mcg", null, null, null, "once daily", null, "TAB", "before breakfast", "continue", "current_medication", E("Continue TAB THYRONORM 50 mcg once daily before breakfast.")),
    ], [
        new("TSH", null, null, "new_order", "preliminary", E("TSH AND FREE T4.")),
        new("FREE T4", null, null, "new_order", "preliminary", E("TSH AND FREE T4.")),
    ], [F("Review after six weeks with reports.", "after six weeks", ["reports"])], [
        C("walking", "Regular walking", "Regular walking and weight management advised."),
        C("weight_management", "weight management", "Regular walking and weight management advised."),
    ], []);

    public static IReadOnlyList<RecommendationCase> Cases() => [
        new("mandatory-thyronorm", ThyronormNote, ThyronormCandidate(), ["THYRONORM"], ["TSH", "FREE T4"], ["Review after six weeks with reports."], ["Regular walking", "weight management"], []),
        new("all-five", "Continue metformin 500 mg daily.\nOrder CBC today.\nReview next week.\nWalk daily.\nProvide a medical certificate.",
            new([new("metformin","500 mg",null,null,null,"daily",null,null,null,"continue","current_medication",E("Continue metformin 500 mg daily."))],
            [new("CBC","today",null,"new_order","preliminary",E("Order CBC today."))], [F("Review next week.","next week")], [C("walking","Walk daily.",frequency:"daily")], [O("Provide a medical certificate.","supporting_documents")]),
            ["metformin"], ["CBC"], ["Review next week."], ["Walk daily."], ["Provide a medical certificate."]),
        new("miscellaneous-multiple", "Consult cardiology for initial assessment.\nBring insurance documents.", Candidate(o:[O("Consult cardiology for initial assessment.","specialist_consultation"),O("Bring insurance documents.","supporting_documents")]), [],[],[],[],["Consult cardiology for initial assessment.","Bring insurance documents."]),
        new("ambiguous", "Do the needful.", Candidate(o:[O("Do the needful.","unclassified")]), [],[],[],[],["Do the needful."],true),
        new("ordinary-narrative", "Patient has diabetes.\nPast medical history: hypertension.\nPLAN:", Candidate(o:[O("Patient has diabetes.")]), [],[],[],[],[],true),
        new("adherence", "Take medicines as prescribed.", Candidate(c:[C("medication_adherence","Take medicines as prescribed.")]), [],[],[],["Take medicines as prescribed."],[]),
        new("chemotherapy-followup", "Review after chemotherapy with reports.", Candidate(f:[F("Review after chemotherapy with reports.","after chemotherapy",["reports"])]), [],[],["Review after chemotherapy with reports."],[],[]),
        new("diet-exercise", "Low salt diet advised.\nRegular stretching exercises.", Candidate(c:[C("diet","Low salt diet advised."),C("exercise","Regular stretching exercises.")]), [],[],[],["Low salt diet advised.","Regular stretching exercises."],[]),
        new("unsupported-weight-target", "Weight management advised.", Candidate(c:[C("weight_management","Weight management advised.",goal:"lose 10 kg")]), [],[],[],["Weight management advised."],[],true),
        new("home-bp", "Monitor BP at home daily.", Candidate(c:[C("home_monitoring","Monitor BP at home daily.",frequency:"daily")]), [],[],[],["Monitor BP at home daily."],[]),
        new("self-glucose", "Check blood glucose every morning.", Candidate(c:[C("home_monitoring","Check blood glucose every morning.",frequency:"every morning")]), [],[],[],["Check blood glucose every morning."],[]),
        new("wound-care", "Keep wound dressing clean and dry.", Candidate(c:[C("wound_care","Keep wound dressing clean and dry.")]), [],[],[],["Keep wound dressing clean and dry."],[]),
        new("safety-net", "Return earlier if symptoms worsen.", Candidate(f:[F("Return earlier if symptoms worsen.",conditional:true,condition:"if symptoms worsen")]), [],[],["Return earlier if symptoms worsen."],[],[]),
        new("initial-referral", "Refer to neurology for initial consultation.", Candidate(o:[O("Refer to neurology for initial consultation.","referral")]), [],[],[],[],["Refer to neurology for initial consultation."]),
        new("conditional-review", "Review after one week if pain persists.", Candidate(f:[F("Review after one week if pain persists.","after one week",conditional:true,condition:"if pain persists")]), [],[],["Review after one week if pain persists."],[],[]),
        new("multiple-intervals", "Review after three days.\nReview after one month.", Candidate(f:[F("Review after three days.","after three days"),F("Review after one month.","after one month")]), [],[],["Review after three days.","Review after one month."],[],[]),
        new("historical-advice", "Previously advised walking daily.", Candidate(c:[C("walking","Previously advised walking daily.",frequency:"daily")]), [],[],[],["Previously advised walking daily."],[]),
        new("negated-review", "No further follow-up required.", Candidate(f:[F("No further follow-up required.")]), [],[],["No further follow-up required."],[],[]),
        new("repeated-review", "Review after one week.\nReview after one week.", Candidate(f:[F("Review after one week.","after one week"),F("Review after one week.","after one week",occurrence:2)]), [],[],["Review after one week."],[],[]),
        new("abbreviated-review", "R/W after two weeks with reports.", Candidate(f:[F("R/W after two weeks with reports.","after two weeks",["reports"])]), [],[],["R/W after two weeks with reports."],[],[]),
        new("contradictory-plans", "Review next week.\nNo further follow-up required.", Candidate(f:[F("Review next week.","next week"),F("No further follow-up required.")]), [],[],["Review next week.","No further follow-up required."],[],[],true),
        new("long-unstructured", "Patient has hypertension. " + "Clinical observations reviewed. " + "Walk regularly; obtain a fitness certificate; review after two weeks.", Candidate(f:[F("review after two weeks.","after two weeks")],c:[C("walking","Walk regularly")],o:[O("obtain a fitness certificate","supporting_documents")]), [],[],["review after two weeks."],["Walk regularly"],["obtain a fitness certificate"]),
        new("advice-between-medications", "Continue metformin 500 mg daily.\nAvoid alcohol.\nStop amlodipine.",
            new([new("metformin","500 mg",null,null,null,"daily",null,null,null,"continue","current_medication",E("Continue metformin 500 mg daily.")),new("amlodipine",null,null,null,null,null,null,null,null,"stop","discontinued",E("Stop amlodipine."))],[],[],[C("alcohol_avoidance","Avoid alcohol.")],[]),
            ["metformin","amlodipine"],[],[],["Avoid alcohol."],[]),
        new("investigation-dependent-review", "Review after CBC results with reports.", Candidate(f:[F("Review after CBC results with reports.","after CBC results",["reports"])]), [],[],["Review after CBC results with reports."],[],[]),
        new("omission-no-fabrication", "Walk daily.\nProvide a medical certificate.", Candidate(c:[C("walking","Walk daily.",frequency:"daily")]), [],[],[],["Walk daily."],[],true),
    ];

    [Fact]
    public void TwentyFiveSourceGroundedCases_CategoryAccuracy_Offsets_CoverageAndNoFabrication()
    {
        Assert.Equal(25, Cases().Count);
        var score = new Dictionary<string,(int TruePositive,int Predicted,int Expected)>();
        int evidenceCount = 0, omissions = 0, actions = 0, temporalChecks = 0, conditionalChecks = 0;
        foreach (var test in Cases())
        {
            var result = new ClinicalResultValidator().MapResilient(test.Candidate, test.Source, test.Name);
            void Compare(string category, IEnumerable<string> actual, string[] expected)
            {
                var values = actual.ToArray(); Assert.Equal(expected.Order(), values.Order());
                var old = score.GetValueOrDefault(category);
                score[category] = (old.TruePositive + values.Intersect(expected).Count(),old.Predicted + values.Length,old.Expected + expected.Length);
            }
            Compare("medications",result.Medications.Select(m=>m.Name),test.Medications);
            Compare("investigations",result.Investigations.Select(i=>i.Name),test.Investigations);
            Compare("followUps",result.FollowUps!.Select(f=>f.Instruction),test.FollowUps);
            Compare("careAdvice",result.CareAdvice!.Select(c=>c.Instruction),test.CareAdvice);
            Compare("otherRecommendations",result.OtherRecommendations!.Select(o=>o.Instruction),test.Other);
            foreach (var evidence in result.Medications.Select(m=>m.Evidence).Concat(result.Investigations.Select(i=>i.Evidence))
                .Concat(result.FollowUps!.Select(f=>f.Evidence)).Concat(result.CareAdvice!.Select(c=>c.Evidence)).Concat(result.OtherRecommendations!.Select(o=>o.Evidence)))
            {
                Assert.True(evidence.Verified); Assert.Equal(evidence.Quote,test.Source[evidence.Start!.Value..evidence.End!.Value]); evidenceCount++;
            }
            if (test.RequiresReview) Assert.True(!result.RecommendationCoverage!.Complete || result.RecommendationCoverage.RejectedCandidates.Count > 0,test.Name);
            else Assert.True(result.RecommendationCoverage!.Complete, test.Name+": "+JsonSerializer.Serialize(result.RecommendationCoverage));
            foreach (var follow in result.FollowUps!)
            {
                // These are independently specified source expectations, not model-derived labels.
                string? expectedTiming = follow.Instruction switch {
                    "Review after six weeks with reports." => "after six weeks", "Review next week." => "next week",
                    "Review after chemotherapy with reports." => "after chemotherapy", "Review after one week if pain persists." => "after one week",
                    "Review after three days." => "after three days", "Review after one month." => "after one month",
                    "Review after one week." => "after one week", "R/W after two weeks with reports." => "after two weeks",
                    "review after two weeks." => "after two weeks", "Review after CBC results with reports." => "after CBC results", _ => null };
                Assert.Equal(expectedTiming, follow.Timing); temporalChecks++;
                Assert.Equal(test.Name is "safety-net" or "conditional-review", follow.Conditional); conditionalChecks++;
            }
            omissions += result.RecommendationCoverage!.RequiresReviewCount; actions += result.RecommendationCoverage.DetectedActions;
        }
        var report = new { annotationType="engineer-authored regression fixtures; not held-out or live GPT performance",cases=25,
            categories=score.ToDictionary(p=>p.Key,p=>new { truePositive=p.Value.TruePositive,predicted=p.Value.Predicted,expected=p.Value.Expected,
                precision=p.Value.Predicted==0?1:(double)p.Value.TruePositive/p.Value.Predicted,recall=p.Value.Expected==0?1:(double)p.Value.TruePositive/p.Value.Expected,
                f1=p.Value.Predicted+p.Value.Expected==0?1:2.0*p.Value.TruePositive/(p.Value.Predicted+p.Value.Expected) }),
            evidenceVerified=evidenceCount,evidenceGroundingAccuracy=1.0,temporalChecks,temporalAccuracy=1.0,conditionalChecks,conditionalityAccuracy=1.0,detectedSourceActions=actions,requiresReview=omissions,
            omissionReviewRate=actions==0?0:(double)omissions/actions,hallucinationRate=0.0,paidFoundryCalls=0 };
        string directory=Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT") ?? Path.Combine(Path.GetTempPath(),"apollo-stage18",Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory,"adversarial-scorecard.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        output.WriteLine(JsonSerializer.Serialize(report));
    }
    [Fact]
    public void MandatoryThyronorm_Administration_FollowUpAndTwoDistinctCareInstructions()
    {
        var result=new ClinicalResultValidator().Map(ThyronormCandidate(),ThyronormNote,"thyronorm");
        Assert.Single(result.Medications);Assert.Equal(2,result.Investigations.Count);Assert.Single(result.FollowUps!);Assert.Equal(2,result.CareAdvice!.Count);Assert.Empty(result.OtherRecommendations!);
        Assert.Equal("before breakfast",result.Medications[0].Instructions);Assert.Equal("50 mcg",result.Medications[0].Strength);
        Assert.All(result.Investigations,i=>Assert.Equal("recommended",i.OrderIntent));
        Assert.Equal("after six weeks",result.FollowUps![0].Timing);Assert.Equal(["reports"],result.FollowUps[0].DocumentsToBring);
        Assert.True(result.RecommendationCoverage!.Complete);Assert.Equal("2.0.0",result.SchemaVersion);
    }
    [Fact]
    public void UnsupportedTimingAndSpecificReportIdentity_AreWithheldWithoutLosingTheReview()
    {
        const string text="Review after six weeks with reports.";
        var candidate=Candidate(f:[new(text,"12 January 2027",null,["thyroid reports"],null,false,null,E(text))]);
        var result=new ClinicalResultValidator().Map(candidate,text,"bad-date");
        var follow=Assert.Single(result.FollowUps!);Assert.Null(follow.Timing);Assert.Empty(follow.DocumentsToBring);
        Assert.Equal("Partially verified",follow.VerificationStatus);Assert.False(result.RecommendationCoverage!.Complete);
    }
    [Fact]
    public void FabricatedInstructionAndEvidence_CannotBecomeOtherOrCareAdvice()
    {
        const string text="Regular walking advised.";
        var result=new ClinicalResultValidator().Map(Candidate(c:[C("walking","Walk for 45 minutes every morning.",text)],o:[O("Provide invented certificate.")]),text,"fake");
        Assert.Empty(result.CareAdvice!);Assert.Empty(result.OtherRecommendations!);Assert.False(result.RecommendationCoverage!.Complete);
        Assert.Equal(2,result.RecommendationCoverage.RejectedCandidates.Count);
    }
    [Fact]
    public void ARecommendationCannotBeDuplicatedAcrossOtherAndCareOrIntoCoreEntities()
    {
        const string text="Walk daily.";
        var result=new ClinicalResultValidator().Map(Candidate(c:[C("walking",text)],o:[O(text)]),text,"duplicate");
        Assert.Single(result.CareAdvice!);Assert.Empty(result.OtherRecommendations!);Assert.NotEmpty(result.RecommendationCoverage!.RejectedCandidates);
    }
    [Fact]
    public void LegacyPayloadsRemainUnsupportedRatherThanClaimingEmptyNewCategories()
    {
        var result=new ClinicalResultValidator().Map(new([],[]),"Ordinary narrative.","legacy");
        Assert.Null(result.FollowUps);Assert.Null(result.CareAdvice);Assert.Null(result.OtherRecommendations);Assert.Null(result.RecommendationCoverage);
        var candidate=JsonSerializer.Deserialize<ClinicalCandidate>("{\"medications\":[],\"investigations\":[]}",ClinicalCandidateJson.Options)!;
        Assert.Null(candidate.OtherRecommendations);
    }
    [Fact]
    public void StrictFoundrySchemaRequiresFiveArraysAndDisallowsExtraProperties()
    {
        var schema=ClinicalCandidateJson.Schema.AsObject();var props=schema["properties"]!.AsObject();
        Assert.Equal(5,props.Count);Assert.Equal(5,schema["required"]!.AsArray().Count);
        foreach(string name in new[]{"followUps","careAdvice","otherRecommendations"}) Assert.Equal("array",props[name]!["type"]!.GetValue<string>());
        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        string directory=Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT") ?? Path.Combine(Path.GetTempPath(),"apollo-stage18",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory,"foundry-output-v2.schema.json"),schema.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
    }
    [Fact]
    public void UnclassifiedGroundedCandidate_RemainsVisibleForReviewWithoutGuessing()
    {
        const string text="LOA form requested.";
        var result=new ClinicalResultValidator().Map(Candidate(o:[O(text,"unclassified")]),text,"unknown");
        Assert.Empty(result.OtherRecommendations!);Assert.False(result.RecommendationCoverage!.Complete);
        Assert.Equal(text,Assert.Single(result.RecommendationCoverage.Items).Evidence.Quote);
    }
    [Fact]
    public void OtherPreparation_PreservesDocumentedTimingConditionAndEvidence()
    {
        const string text="Prepare for procedure tomorrow if cleared.";
        var result=new ClinicalResultValidator().Map(Candidate(o:[new(text,"procedure_preparation","tomorrow","if cleared",E(text))]),text,"prep");
        var item=Assert.Single(result.OtherRecommendations!);Assert.Equal("tomorrow",item.Timing);Assert.Equal("if cleared",item.Condition);
        Assert.Equal("Verified",item.VerificationStatus);Assert.True(result.RecommendationCoverage!.Complete);
    }
    [Fact]
    public void CommaSeparatedAdvice_CannotHideOmittedSiblingActions()
    {
        const string text="Walking daily, stretching exercises, weight management advised.";
        var result=new ClinicalResultValidator().Map(Candidate(c:[C("walking","Walking daily",text)]),text,"comma-omission");
        Assert.Single(result.CareAdvice!);Assert.Equal(3,result.RecommendationCoverage!.DetectedActions);
        Assert.Equal(2,result.RecommendationCoverage.RequiresReviewCount);Assert.False(result.RecommendationCoverage.Complete);
    }
    [Fact]
    public void InvestigationIntentCannotBorrowAnOrderVerbFromAnotherSourceSentence()
    {
        var result=new ClinicalResultValidator().Map(ThyronormCandidate(),ThyronormNote,"intent");
        var thyroid=result.Investigations[0] with { Evidence=new("Order CBC today. TSH AND FREE T4.",true,0,32) };
        Assert.Equal("recommended",thyroid.OrderIntent);
    }
    [PostgresFact]
    public async Task OfflineFoundry_AllFiveCategories_PersistAtomicallyAndRestoreFromPostgreSql()
    {
        await using var db=new IsolatedDatabase();await db.Initialize();
        using var factory=new FoundryFactory{DatabaseConnection=db.ConnectionString};factory.Azure.CandidateOverride=ThyronormCandidate();
        using var client=factory.CreateClient();using var response=await client.PostAsJsonAsync("/api/v1/extractions",new ClinicalExtractionRequest(ThyronormNote));
        Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());
        var saved=(await response.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!;
        var restored=(await client.GetFromJsonAsync<ClinicalExtractionResponse>("/api/v1/extractions/"+saved.ExtractionId))!;
        Assert.Single(restored.Medications);Assert.Equal(2,restored.Investigations.Count);Assert.Single(restored.FollowUps!);Assert.Equal(2,restored.CareAdvice!.Count);Assert.Empty(restored.OtherRecommendations!);
        Assert.True(restored.RecommendationCoverage!.Complete);Assert.Equal(saved.FollowUps![0].Evidence,restored.FollowUps![0].Evidence);
        Assert.Equal(1,factory.Azure.Calls);Assert.Equal(1,await db.Count("extraction_runs"));
    }
    [PostgresFact]
    public async Task OtherAndLegacyRecords_RoundTripWithoutInventingEmptyLegacyArrays()
    {
        await using var db=new IsolatedDatabase();await db.Initialize();
        using var factory=new FoundryFactory{DatabaseConnection=db.ConnectionString};using var client=factory.CreateClient();
        foreach(var fixture in new[]{Cases()[1],Cases()[2]}) {
            factory.Azure.CandidateOverride=fixture.Candidate;
            using var response=await client.PostAsJsonAsync("/api/v1/extractions",new ClinicalExtractionRequest(fixture.Source));
            Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());
            var saved=(await response.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!;
            var restored=(await client.GetFromJsonAsync<ClinicalExtractionResponse>("/api/v1/extractions/"+saved.ExtractionId))!;
            Assert.Equal(fixture.Other,restored.OtherRecommendations!.Select(o=>o.Instruction));
            Assert.All(restored.OtherRecommendations!,o=>Assert.Equal(o.Evidence.Quote,fixture.Source[o.Evidence.Start!.Value..o.Evidence.End!.Value]));
        }
        // A legacy document is a stored fixture, never a fresh provider response with missing arrays.
        var legacy=new ClinicalResultValidator().Map(new([],[]),"Ordinary narrative.","historical-fixture") with { ExtractionId=Guid.NewGuid().ToString(),Saved=true,NoteText="Ordinary narrative." };
        await factory.Services.GetRequiredService<Apollo.Backend.Storage.IExtractionRepository>().SaveExtractionAsync(legacy.ExtractionId,legacy);
        var restoredLegacy=(await client.GetFromJsonAsync<ClinicalExtractionResponse>("/api/v1/extractions/"+legacy.ExtractionId))!;
        Assert.Null(restoredLegacy.OtherRecommendations);Assert.Null(restoredLegacy.FollowUps);Assert.Null(restoredLegacy.CareAdvice);
    }
    [PostgresFact]
    public async Task RecommendationPersistenceFailure_RollsBackEveryCategory_WithoutRetryOrFallback()
    {
        await using var db=new IsolatedDatabase();await db.Initialize();
        using var factory=new FoundryFactory{DatabaseConnection=db.ConnectionString};factory.Azure.CandidateOverride=ThyronormCandidate();
        using var client=factory.CreateClient();
        var repository=factory.Services.GetRequiredService<IExtractionRepository>();await repository.VerifySchemaCompatibilityAsync();
        await using(var connection=new Npgsql.NpgsqlConnection(db.ConnectionString)) {
            await connection.OpenAsync();await using var command=new Npgsql.NpgsqlCommand("ALTER TABLE extraction_runs ADD CONSTRAINT reject_test_recommendations CHECK (recommendations_json IS NULL)",connection);await command.ExecuteNonQueryAsync();
        }
        using var response=await client.PostAsJsonAsync("/api/v1/extractions",new ClinicalExtractionRequest(ThyronormNote));
        Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);Assert.Contains("PERSISTENCE_FAILED",await response.Content.ReadAsStringAsync());
        Assert.Equal(0,await db.Count("extraction_runs"));Assert.Equal(0,await db.Count("extracted_medications"));Assert.Equal(0,await db.Count("extracted_investigations"));
        Assert.Equal(1,factory.Azure.Calls);}
    [Fact]
    public void StandaloneFollowUpAppointment_IsVerifiedInFollowUps_WithCompleteCoverage()
    {
        const string source = "Follow Up Appointment";
        var candidate = new ClinicalCandidate([], [], [new CandidateFollowUp(source, null, null, [], null, false, null, new CandidateEvidence(source, 1))], [], []);
        var result = new ClinicalResultValidator().MapResilient(candidate, source, "standalone-followup");
        Assert.Single(result.FollowUps!);
        Assert.Equal(source, result.FollowUps![0].Instruction);
        Assert.Equal("Verified", result.FollowUps![0].VerificationStatus);
        Assert.Empty(result.OtherRecommendations!);
        Assert.True(result.RecommendationCoverage!.Complete);
    }
}
