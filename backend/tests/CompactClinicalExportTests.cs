using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Emr;
using Apollo.Backend.Exports;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Apollo.Backend.Tests;

public sealed class CompactClinicalExportTests(ITestOutputHelper output)
{
    private const string Sample80Note =
        "SYNTHETIC DEVELOPMENT RECORD - NOT A REAL PATIENT.\n\n" +
        "Follow-up after left S1 root block. Procedure completed at the previous visit.\n" +
        "Leg pain improved.\n" +
        "Stop PROTHIADEN.\n" +
        "Continue back extension and stretching exercises.\n" +
        "Repeat MRI LS spine only if symptoms recur.\n" +
        "Review after three months.";

    private static (ClinicalExtractionResponse Saved, RecommendationSnapshot Source) BuildSample80Record()
    {
        string hash = EmrHash.Text(Sample80Note);
        var source = new RecommendationSnapshot("SYN-UHID-001", "SYN-OP-001-04", "SYN-NOTE-001-04",
            new DateTimeOffset(2026, 12, 3, 8, 15, 26, TimeSpan.Zero), Sample80Note, hash, hash);
        const string extractionId = "80cdb66a-b01a-fb1d-af47-c4d4d243e42c";

        var medEv = new EvidenceDto("Stop PROTHIADEN.", true, 150, 166);
        var invEv = new EvidenceDto("Repeat MRI LS spine only if symptoms recur.", true, 217, 260);
        var fu1Ev = new EvidenceDto("Follow-up after left S1 root block.", true, 52, 87);
        var fu2Ev = new EvidenceDto("Review after three months.", true, 261, 287);
        var careEv = new EvidenceDto("Continue back extension and stretching exercises.", true, 167, 216);

        var med = new ExtractedMedicationDto(
            "PROTHIADEN", null, null, null, null, null, null, null, "discontinued", medEv,
            ["TERMINOLOGY_UNMATCHED"],
            [new FindingDto("TERMINOLOGY_UNMATCHED", "warning", "name", "The supported terminology catalog could not confidently map this extracted term; review its source evidence.")],
            new NormalizationDto("unmatched", null, null, 0, "unresolved", null, "RxNorm", "02-Nov-2026", "Unlisted medication mention; routed to OOV quarantine."),
            null, "stop", "LLM_EXTRACTED",
            new EntityProvenanceDto("LLM_EXTRACTED", "foundry", false, null, "Unlisted medication mention; routed to OOV quarantine.", true, null,
                new ClinicalEntityContextDto("discontinued", "past", "OTHER", 155, 165, "foundry_strict_validated", null, "accepted_fact_verified", [],
                    GranularAssertionClass: "Discontinued", DoseCategory: "undocumented", VerificationOutcome: "Verified")));

        var inv = new ExtractedInvestigationDto(
            "MRI LS spine", null, null, "conditional", invEv,
            ["TERMINOLOGY_UNMATCHED"],
            [new FindingDto("TERMINOLOGY_UNMATCHED", "info", "name", "The supported terminology catalog could not confidently map this extracted term; review its source evidence.")],
            new NormalizationDto("unmatched", null, null, 0, "unresolved", null, "LOINC", "2.83", "Unlisted investigation mention; routed to OOV quarantine."),
            null, null, "preliminary", "imaging", null, null, "LLM_EXTRACTED",
            new EntityProvenanceDto("LLM_EXTRACTED", "foundry", false, null, "Unlisted investigation mention; routed to OOV quarantine.", true, null,
                new ClinicalEntityContextDto("conditional", "conditional", "OTHER", 224, 236, "foundry_strict_validated", null, "accepted_fact_verified", [],
                    GranularAssertionClass: "Conditional", VerificationOutcome: "Verified")));

        var factGraph = new ClinicalFactGraphDto(
            "stage17-factgraph-v1",
            [new MedicationFactNodeDto("med-0", "PROTHIADEN", null, null, "OTHER", "Discontinued", "past", "undocumented",
                null, null, null, null, null, null, null, null, "Verified", "unmatched", "verified_terminology_unresolved", medEv, [], [])],
            [new InvestigationFactNodeDto("inv-0", "MRI LS spine", "imaging", null, null, "Conditional", "conditional",
                "only if symptoms recur", "preliminary", null, null, null, "Verified", "unmatched", invEv)],
            []);

        var validation = new ValidationSummaryDto(false, 0, 4,
            [new ValidationDimensionDto("TerminologyNormalization", "PARTIAL", 2, 0, 2, 0, "0/2 exact concepts resolved.")],
            new ValidationAuditSummaryDto("stage18-prod-v2-followup", "Strict", true, 2, 2, 0, 0, 0, 0, 0, 2, 0, [],
                new ClinicalCompletenessReportDto("complete_facts_with_terminology_abstentions", "routine_investigation", false, 1, 1, ["OTHER"], 0, 1, 0, 0, [], []),
                factGraph));

        var coverage = new RecommendationCoverageDto("recommendation-coverage-v2", 6, 4, 2, false,
            [
                new(fu1Ev, "followUps", "represented", null),
                new(medEv, null, "requires_review", "Source instruction is missing, ambiguous, or only partially verified; review the exact source."),
                new(new EvidenceDto("Continue back extension", true, 167, 190), null, "requires_review", "Source instruction is missing, ambiguous, or only partially verified; review the exact source."),
                new(new EvidenceDto("stretching exercises.", true, 195, 216), "careAdvice", "represented", null),
                new(new EvidenceDto("MRI", true, 224, 227), "investigations", "represented", null),
                new(fu2Ev, "followUps", "represented", null)
            ],
            [new("careAdvice", "RECOMMENDATION_CATEGORY_OR_DUPLICATE_CONFLICT", careEv, "Quarantined")]);

        var response = new ClinicalExtractionResponse(
            "v1", extractionId, extractionId, "2026-12-03T08:15:26.3780932+00:00", 9240.0,
            new ModelMetadataDto("microsoft_foundry", "gpt-6.1-sol", "clinical-v5-stage18", 1970, 551, 2521, null, "foundry",
                "gpt-6.1-sol-2026-09-29", "gpt-6.1-sol", null, true,
                [new ProviderAttemptDto("foundry", "gpt-6.1-sol-2026-09-29", "gpt-6.1-sol", "accepted", null, 9238.96, true, 1970, 551, 2521, HttpAttempts: 1, CorrelationId: extractionId)],
                "passed", RequestedPrimaryProvider: "MicrosoftFoundry", FinalExecutedProvider: "MicrosoftFoundry", RoutingMode: "primary",
                PrimaryInvocationStatus: "accepted", FallbackTriggered: false, ExtractionStatus: "completed_partial_requires_clinical_verification",
                ValidationResult: "source_validated_requires_review", ValidatorVersion: "stage18-prod-v2-followup", ValidationMode: "FactLevelResilient",
                ExecutionKey: "emr-80cdb66ab01afb1daf47c4d4d243e42c-e69d7ffe2fc4b68bc20ca754", RecoveredFromStagedResponse: false,
                ClinicalApprovalStatus: "machine_validated_unapproved", SourceIdentity: source.Identity()),
            new PreprocessedDto(Sample80Note.Length, [new("OTHER", "OTHER", 0, Sample80Note.Length)]),
            [med], [inv], validation, [], Enumerable.Range(0, 384).Select(i => (float)(i % 11) * 0.05f).ToArray(),
            Sample80Note, "op_recommendations", null, true, [],
            [
                new FollowUpRecommendationDto("Follow-up after left S1 root block.", "after left S1 root block", null, [], null, false, null, fu1Ev, "Verified", "recommended", [], []),
                new FollowUpRecommendationDto("Review after three months.", "after three months", null, [], null, false, null, fu2Ev, "Verified", "recommended", [], [])
            ],
            [new CareAdviceRecommendationDto("exercise", "stretching exercises", null, null, null, null, careEv, "Verified", "recommended", [], [])],
            [], coverage);

        return (response, source);
    }

    [Fact]
    public void Sample80_MatchesProposedCompactStructure_PreservesAllClinicalFacts_AndReducesSize()
    {
        var (saved, source) = BuildSample80Record();
        var persisted = new PersistedExportData(saved, JsonSerializer.SerializeToElement(new { snapshot = saved, quarantine = Array.Empty<object>() }, ClinicalExportProjection.Json), []);
        var canonical = ClinicalExportProjection.Build(persisted, source.Recommendations, new DateTimeOffset(2026, 12, 3, 8, 16, 9, TimeSpan.Zero));

        var compactFile = ClinicalExportFormats.Render(canonical, "json");
        var auditFile = ClinicalExportFormats.Render(canonical, "audit-json");
        var fhirFile = ClinicalExportFormats.Render(canonical, "fhir");
        var csvFile = ClinicalExportFormats.Render(canonical, "csv");

        Assert.Equal("json", compactFile.Extension);
        Assert.Equal("audit.json", auditFile.Extension);
        output.WriteLine($"SIZE_BENCHMARK|sample80_80cdb66a|auditBytes={auditFile.Bytes.Length}|compactBytes={compactFile.Bytes.Length}|reductionPct={100.0 * (auditFile.Bytes.Length - compactFile.Bytes.Length) / auditFile.Bytes.Length:F1}");
        Assert.True(compactFile.Bytes.Length < auditFile.Bytes.Length * 0.35,
            $"Expected compact ({compactFile.Bytes.Length} B) to be <35% of audit ({auditFile.Bytes.Length} B).");

        using var doc = JsonDocument.Parse(compactFile.Bytes);
        var root = doc.RootElement;
        Assert.Equal("apollo.clinical.compact.v1", root.GetProperty("schemaVersion").GetString());
        Assert.Equal("80cdb66a-b01a-fb1d-af47-c4d4d243e42c", root.GetProperty("extractionId").GetString());
        Assert.Equal("2026-12-03T08:15:26.3780932+00:00", root.GetProperty("extractedAt").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("exportedAt").GetString()));

        // Source identity, exact original note (including unextracted historical procedure & symptom improvement), single offset convention
        var src = root.GetProperty("source");
        Assert.Equal(Sample80Note, src.GetProperty("text").GetString());
        Assert.Equal(source.SourceHash, src.GetProperty("sourceHash").GetString());
        Assert.Equal(EmrHash.Text(src.GetProperty("text").GetString()!), src.GetProperty("sourceHash").GetString());
        Assert.Contains("Procedure completed at the previous visit.", src.GetProperty("text").GetString());
        Assert.Contains("Leg pain improved.", src.GetProperty("text").GetString());
        Assert.Equal("UTF-16; zero-based; end-exclusive", src.GetProperty("offsetEncoding").GetString());

        // Meaningful false values, zeros, empty arrays preserved
        var status = root.GetProperty("status");
        Assert.True(status.GetProperty("saved").GetBoolean());
        Assert.Equal("partially_verified", status.GetProperty("verification").GetString());
        Assert.False(status.GetProperty("sourceCoverageComplete").GetBoolean());

        var med = root.GetProperty("medications")[0];
        Assert.Equal("8cddbe01-c018-5b6e-8701-66bf78d1dd07", med.GetProperty("id").GetString());
        Assert.Equal("PROTHIADEN", med.GetProperty("name").GetString());
        Assert.Equal("stop", med.GetProperty("action").GetString());
        Assert.Equal("discontinued", med.GetProperty("assertionStatus").GetString());
        Assert.Equal(0, med.GetProperty("normalization").GetProperty("confidence").GetDouble());
        Assert.True(med.GetProperty("quarantined").GetBoolean());
        Assert.False(med.TryGetProperty("strength", out _));
        Assert.False(med.TryGetProperty("dose", out _));
        Assert.False(med.TryGetProperty("route", out _));
        Assert.Equal("Stop PROTHIADEN.", Sample80Note[med.GetProperty("evidence").GetProperty("start").GetInt32()..med.GetProperty("evidence").GetProperty("end").GetInt32()]);

        // Unique factGraph conditionality preserved on investigation!
        var inv = root.GetProperty("investigations")[0];
        Assert.Equal(canonical.Investigations[0].Id, inv.GetProperty("id").GetString());
        Assert.Equal("only if symptoms recur", inv.GetProperty("condition").GetString());
        Assert.Equal("Repeat MRI LS spine only if symptoms recur.", Sample80Note[inv.GetProperty("evidence").GetProperty("start").GetInt32()..inv.GetProperty("evidence").GetProperty("end").GetInt32()]);

        // Follow-ups preserve conditional=false and exact spans
        var fu0 = root.GetProperty("followUps")[0];
        Assert.False(fu0.GetProperty("conditional").GetBoolean());
        Assert.Equal("Follow-up after left S1 root block.", Sample80Note[fu0.GetProperty("evidence").GetProperty("start").GetInt32()..fu0.GetProperty("evidence").GetProperty("end").GetInt32()]);

        // Empty captured category stays [] (not omitted, not null)
        Assert.Equal(JsonValueKind.Array, root.GetProperty("otherRecommendations").ValueKind);
        Assert.Equal(0, root.GetProperty("otherRecommendations").GetArrayLength());

        // Review issues, rejected candidates, terminology count, empty arrays preserved
        var review = root.GetProperty("review");
        Assert.True(review.GetProperty("required").GetBoolean());
        Assert.Equal(2, review.GetProperty("issues").GetArrayLength());
        Assert.Equal("Continue back extension", Sample80Note[review.GetProperty("issues")[1].GetProperty("evidence").GetProperty("start").GetInt32()..review.GetProperty("issues")[1].GetProperty("evidence").GetProperty("end").GetInt32()]);
        Assert.Equal("RECOMMENDATION_CATEGORY_OR_DUPLICATE_CONFLICT", review.GetProperty("rejectedCandidates")[0].GetProperty("reason").GetString());
        Assert.Equal(2, review.GetProperty("terminology").GetProperty("count").GetInt32());
        Assert.Equal(0, review.GetProperty("entityReviews").GetArrayLength());
        Assert.Equal(0, review.GetProperty("safetyAlerts").GetArrayLength());

        // Model/prompt/tokens/embedding kept in linked audit record, NOT duplicated in compact JSON
        string compactText = Encoding.UTF8.GetString(compactFile.Bytes);
        Assert.DoesNotContain("gpt-6.1-sol", compactText);
        Assert.DoesNotContain("promptTokens", compactText);
        Assert.DoesNotContain("embedding", compactText);

        var auditRef = root.GetProperty("auditRef");
        Assert.Equal(saved.ExtractionId, auditRef.GetProperty("extractionId").GetString());
        Assert.Equal("audit-json", auditRef.GetProperty("auditExportFormat").GetString());
        Assert.Equal(ClinicalExportProjection.Version, auditRef.GetProperty("auditExportSchemaVersion").GetString());
        string actualAuditSha = Convert.ToHexString(SHA256.HashData(auditFile.Bytes)).ToLowerInvariant();
        Assert.Equal(actualAuditSha, auditRef.GetProperty("auditExportSha256").GetString());

        // Stable IDs match across compact JSON, audit JSON, FHIR, and CSV
        string fhirText = Encoding.UTF8.GetString(fhirFile.Bytes);
        string csvText = Encoding.UTF8.GetString(csvFile.Bytes);
        foreach (var entity in canonical.Entities)
        {
            Assert.Contains(entity.Id, compactText);
            Assert.Contains(entity.Id, fhirText);
            Assert.Contains(entity.Id, csvText);
        }
    }

    [Fact]
    public void ComplexRecord_PreservesMultiComponentRegimen_Relationships_Alerts_Reviews_AndSurfacesConflicts()
    {
        const string note =
            "SYNTHETIC COMPLEX RECORD.\n" +
            "Allergies: Denies Penicillin allergy.\n" +
            "Child 20kg: Start Amoxicillin 125 mg/5 mL suspension 85 mg/m² IV loading then 40 mg/m² maintenance PO BD for 10 days if fever persists.\n" +
            "Serum creatinine 1.8 mg/dL reviewed on 2026-11-30; repeat renal panel in 1 week.";
        var source = Stage19ExportTests.Source(note);
        var amoxSpan = new EvidenceDto("Start Amoxicillin 125 mg/5 mL suspension 85 mg/m² IV loading then 40 mg/m² maintenance PO BD for 10 days if fever persists.", true, note.IndexOf("Start Amoxicillin", StringComparison.Ordinal), note.IndexOf("if fever persists.", StringComparison.Ordinal) + "if fever persists.".Length);
        var penSpan = new EvidenceDto("Denies Penicillin allergy.", true, note.IndexOf("Denies Penicillin", StringComparison.Ordinal), note.IndexOf("Denies Penicillin", StringComparison.Ordinal) + "Denies Penicillin allergy.".Length);
        var crSpan = new EvidenceDto("Serum creatinine 1.8 mg/dL reviewed on 2026-11-30; repeat renal panel in 1 week.", true, note.IndexOf("Serum creatinine", StringComparison.Ordinal), note.Length);

        var amox = new ExtractedMedicationDto(
            "Amoxicillin", "125 mg/5 mL", "85", "PO", "BD", "for 10 days", "suspension", "if fever persists", "new_order", amoxSpan,
            ["COMPLEX_REGIMEN_REVIEW"], [],
            new NormalizationDto("matched", "723", "amoxicillin", 0.99, "exact", null, "RxNorm", "02-Nov-2026", null, "exact"),
            "mg/m²", "start", "LLM_EXTRACTED",
            new EntityProvenanceDto("LLM_EXTRACTED", "foundry", true, ["normalized_frequency"], null, false, ["ALERT-RENAL-1"],
                new ClinicalEntityContextDto("new_order", "current", "PLAN", amoxSpan.Start!.Value, amoxSpan.End!.Value, "foundry", null, "accepted",
                    [new AttributeEvidenceDto("route", "PO", amoxSpan)],
                    Administration: "after food", StartTiming: "today", PrnIndication: "if fever persists",
                    AdministrationComponents: [
                        new(1, "loading", "85", "mg/m²", "IV", "once", null, amoxSpan),
                        new(2, "maintenance", "40", "mg/m²", "PO", "BD", "10 days", amoxSpan)
                    ],
                    RelationshipLinks: [new("DOSE_FOR", "med-0", "inv-0", "renal dose check", crSpan, "verified")],
                    DoseCategory: "weight_or_bsa_based", VerificationOutcome: "Verified")));

        var pen = new ExtractedMedicationDto(
            "Penicillin", null, null, null, null, null, null, null, "negated", penSpan,
            [], [], new NormalizationDto("matched", "7980", "penicillin", 0.98, "exact", null, "RxNorm", "02-Nov-2026"),
            null, "none", "LLM_EXTRACTED",
            new EntityProvenanceDto("LLM_EXTRACTED", "foundry", false, null, null, false, null,
                new ClinicalEntityContextDto("negated", "past", "ALLERGIES", penSpan.Start!.Value, penSpan.End!.Value, "foundry", null, "accepted", [], VerificationOutcome: "Verified")));

        var cr = new ExtractedInvestigationDto(
            "Serum creatinine", "in 1 week", "Serum", "historical", crSpan,
            [], [], new NormalizationDto("matched", "2160-0", "Creatinine", 0.99, "exact", null, "LOINC", "2.83"),
            "2160-0", "Creatinine", "final", "laboratory", "enzymatic", "1.8", "LLM_EXTRACTED",
            new EntityProvenanceDto("LLM_EXTRACTED", "foundry", false, null, null, false, ["ALERT-RENAL-1"],
                new ClinicalEntityContextDto("historical", "past", "LABS", crSpan.Start!.Value, crSpan.End!.Value, "foundry", null, "accepted", [],
                    VerificationOutcome: "Verified", ResultUnit: "mg/dL", RelevantDate: "2026-11-30")));

        // Deliberate conflict in factGraph: route="IV" disagrees with extracted route="PO" -> MUST surface for review!
        var factGraph = new ClinicalFactGraphDto("stage17-factgraph-v1",
            [new MedicationFactNodeDto("med-0", "Amoxicillin", "amoxicillin", "Amoxil", "PLAN", "NewOrder", "current", "weight_or_bsa_based",
                "125 mg/5 mL", "85", "mg/m²", "IV", "BD", "for 10 days", "if fever persists", "febrile illness", "Verified", "matched", "complete",
                amoxSpan, [], [])],
            [new InvestigationFactNodeDto("inv-0", "Serum creatinine", "laboratory", "Serum", "enzymatic", "Historical", "past", null,
                "final", "1.8", "mg/dL", "2026-11-30", "Verified", "matched", crSpan)],
            [new ClinicalRelationshipLinkDto("MONITOR_WITH", "med-0", "inv-0", "Renal function monitoring", crSpan, "verified")]);

        var alert = new ClinicalSafetyAlertDto("ALERT-RENAL-1", "high", "RENAL_DOSING", "Renal dose review",
            "Creatinine 1.8 mg/dL with amoxicillin regimen.", ["Amoxicillin", "Serum creatinine"], "Verify renal dosing.",
            "DERIVED_CLINICAL_INFERENCE", "CURRENT_ACTIVE", "Cr > 1.5 mg/dL", "1.8 mg/dL", crSpan.Quote, crSpan.Start, crSpan.End);

        var entityReview = new EntityReviewRecordDto("rev-1", ClinicalWorkspaceEndpoints.ExecutionId(source).ToString("D"),
            "medication", 0, "corrected", new() { ["route"] = "PO" }, new() { ["route"] = "IV then PO" },
            amoxSpan, "edit", "dr.synthetic", "cookie", "Clarified loading vs maintenance route", "2026-12-03T08:20:00Z", 1);

        var baseSaved = Stage19ExportTests.Saved();
        var complex = baseSaved with
        {
            ExtractionId = ClinicalWorkspaceEndpoints.ExecutionId(source).ToString("D"),
            NoteText = note,
            ModelMetadata = baseSaved.ModelMetadata with { SourceIdentity = source.Identity() },
            Medications = [amox, pen],
            Investigations = [cr],
            FollowUps = [],
            CareAdvice = [],
            OtherRecommendations = [],
            SafetyAlerts = [alert],
            EntityReviews = [entityReview],
            ValidationSummary = new ValidationSummaryDto(false, 0, 1, [],
                new ValidationAuditSummaryDto("v2", "Strict", true, 3, 3, 0, 1, 0, 0, 0, 0, 0,
                    [new QuarantinedFactRecordDto("medication", 0, "dose", "COMPLEX_DOSE_AUDIT", "Quarantined", "Multi-phase dosing", amoxSpan.Start, amoxSpan.End)],
                    new ClinicalCompletenessReportDto("complete", "complex", false, 3, 3, ["ALLERGIES", "PLAN", "LABS"], 0, 0, 0, 0,
                        [new SecondaryCandidateCoverageDto("investigation", "renal panel", "LABS", note.IndexOf("renal panel", StringComparison.Ordinal), note.IndexOf("renal panel", StringComparison.Ordinal) + "renal panel".Length, "omission", "review")], []),
                    factGraph)),
            RecommendationCoverage = new RecommendationCoverageDto("v2", 2, 2, 0, true, [], [])
        };

        var canonical = Stage19ExportTests.Projection(complex, note);
        var compactFile = ClinicalExportFormats.Render(canonical, "json");
        var auditFile = ClinicalExportFormats.Render(canonical, "audit-json");

        output.WriteLine($"SIZE_BENCHMARK|complex_oncology_alerts_reviews_conflicts|auditBytes={auditFile.Bytes.Length}|compactBytes={compactFile.Bytes.Length}|reductionPct={100.0 * (auditFile.Bytes.Length - compactFile.Bytes.Length) / auditFile.Bytes.Length:F1}");
        var mandatoryDoc = Stage19ExportTests.Projection();
        var mandatoryCompact = ClinicalExportFormats.Render(mandatoryDoc, "json");
        var mandatoryAudit = ClinicalExportFormats.Render(mandatoryDoc, "audit-json");
        output.WriteLine($"SIZE_BENCHMARK|stage19_mandatory_6_items|auditBytes={mandatoryAudit.Bytes.Length}|compactBytes={mandatoryCompact.Bytes.Length}|reductionPct={100.0 * (mandatoryAudit.Bytes.Length - mandatoryCompact.Bytes.Length) / mandatoryAudit.Bytes.Length:F1}");

        Assert.True(compactFile.Bytes.Length < auditFile.Bytes.Length);
        using var doc = JsonDocument.Parse(compactFile.Bytes);
        var root = doc.RootElement;

        var amoxJson = root.GetProperty("medications").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "Amoxicillin");
        Assert.Equal("125 mg/5 mL", amoxJson.GetProperty("strength").GetProperty("sourceText").GetString());
        Assert.Equal("source_text", amoxJson.GetProperty("strength").GetProperty("representation").GetString());
        Assert.Equal(85m, amoxJson.GetProperty("dose").GetProperty("value").GetDecimal());
        Assert.Equal("mg/m²", amoxJson.GetProperty("dose").GetProperty("unit").GetString());
        Assert.Equal(2, amoxJson.GetProperty("administrationComponents").GetArrayLength());
        Assert.Equal("febrile illness", amoxJson.GetProperty("relatedClinicalEvent").GetString());
        Assert.Equal("amoxicillin", amoxJson.GetProperty("context").GetProperty("normalizedIngredient").GetString());
        Assert.Equal("Amoxil", amoxJson.GetProperty("context").GetProperty("documentedBrand").GetString());
        Assert.Contains("COMPLEX_REGIMEN_REVIEW", amoxJson.GetProperty("qualityFlags").EnumerateArray().Select(x => x.GetString()));
        Assert.True(amoxJson.GetProperty("ruleModified").GetBoolean());
        Assert.Equal("DOSE_FOR", amoxJson.GetProperty("relationships")[0].GetProperty("relationType").GetString());

        // Conflict surfaced on entity AND review!
        Assert.Equal("requires_review", amoxJson.GetProperty("verification").GetString());
        Assert.Equal("route", amoxJson.GetProperty("conflicts")[0].GetProperty("field").GetString());
        Assert.Equal("partially_verified", root.GetProperty("status").GetProperty("verification").GetString());
        Assert.True(root.GetProperty("review").GetProperty("required").GetBoolean());
        Assert.Equal("route", root.GetProperty("review").GetProperty("conflicts")[0].GetProperty("field").GetString());

        // Negation preserved
        var penJson = root.GetProperty("medications").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "Penicillin");
        Assert.Equal("negated", penJson.GetProperty("assertionStatus").GetString());

        // Cross-entity relationship, safety alert (with span), entity review, quarantined fact, secondary disagreement all preserved
        Assert.Equal("MONITOR_WITH", root.GetProperty("relationships")[0].GetProperty("relationType").GetString());
        var alertJson = root.GetProperty("review").GetProperty("safetyAlerts")[0];
        Assert.Equal("ALERT-RENAL-1", alertJson.GetProperty("alertId").GetString());
        Assert.Equal(crSpan.Quote, note[alertJson.GetProperty("evidence").GetProperty("start").GetInt32()..alertJson.GetProperty("evidence").GetProperty("end").GetInt32()]);
        Assert.Equal("rev-1", root.GetProperty("review").GetProperty("entityReviews")[0].GetProperty("reviewId").GetString());
        Assert.Contains(root.GetProperty("review").GetProperty("rejectedCandidates").EnumerateArray(), r => r.GetProperty("reason").GetString() == "COMPLEX_DOSE_AUDIT");
        Assert.Contains(root.GetProperty("review").GetProperty("issues").EnumerateArray(), i => i.GetProperty("mention").GetString() == "renal panel");
    }

    [Fact]
    public void LegacyUncapturedCategories_Vs_CapturedEmpty_AreExplicitlyDistinguishedInCompactJson()
    {
        var saved = Stage19ExportTests.Saved();
        var legacyDoc = Stage19ExportTests.Projection(saved with
        {
            Medications = [], Investigations = [], FollowUps = null, CareAdvice = null, OtherRecommendations = null, RecommendationCoverage = null
        });
        var legacyBytes = ClinicalExportFormats.Render(legacyDoc, "json").Bytes;
        var legacyAuditBytes = ClinicalExportFormats.Render(legacyDoc, "audit-json").Bytes;
        output.WriteLine($"SIZE_BENCHMARK|legacy_pre_stage18|auditBytes={legacyAuditBytes.Length}|compactBytes={legacyBytes.Length}|reductionPct={100.0 * (legacyAuditBytes.Length - legacyBytes.Length) / legacyAuditBytes.Length:F1}");
        using var legacyJson = JsonDocument.Parse(legacyBytes);
        var lRoot = legacyJson.RootElement;
        Assert.Equal(JsonValueKind.Null, lRoot.GetProperty("followUps").ValueKind);
        Assert.Equal(JsonValueKind.Null, lRoot.GetProperty("careAdvice").ValueKind);
        Assert.Equal(JsonValueKind.Null, lRoot.GetProperty("otherRecommendations").ValueKind);
        Assert.Equal(JsonValueKind.Null, lRoot.GetProperty("status").GetProperty("sourceCoverageComplete").ValueKind);
        Assert.Equal("legacy_limited", lRoot.GetProperty("status").GetProperty("completenessStatus").GetString());
        Assert.True(lRoot.GetProperty("review").GetProperty("limitations").GetArrayLength() >= 3);

        var emptyDoc = Stage19ExportTests.Projection(saved with
        {
            Medications = [], Investigations = [], FollowUps = [], CareAdvice = [], OtherRecommendations = [],
            RecommendationCoverage = new RecommendationCoverageDto("v2", 0, 0, 0, true, [], [])
        });
        var emptyBytes = ClinicalExportFormats.Render(emptyDoc, "json").Bytes;
        using var emptyJson = JsonDocument.Parse(emptyBytes);
        var eRoot = emptyJson.RootElement;
        Assert.Equal(JsonValueKind.Array, eRoot.GetProperty("followUps").ValueKind);
        Assert.Equal(0, eRoot.GetProperty("followUps").GetArrayLength());
        Assert.Equal(JsonValueKind.Array, eRoot.GetProperty("careAdvice").ValueKind);
        Assert.Equal(JsonValueKind.Array, eRoot.GetProperty("otherRecommendations").ValueKind);
        Assert.True(eRoot.GetProperty("status").GetProperty("sourceCoverageComplete").GetBoolean());
    }

    [Fact]
    public void CompactSchema_AndConsistencyValidator_RejectTamperedSpansAndInvalidFields()
    {
        var canonical = Stage19ExportTests.Projection();
        var compact = ClinicalExportFormats.BuildCompact(canonical, out _);
        var baseline = JsonSerializer.SerializeToNode(compact, ClinicalExportProjection.Json)!;

        foreach (Action<JsonNode> mutate in new Action<JsonNode>[]
        {
            n => n["schemaVersion"] = "bad.version",
            n => n.AsObject().Remove("auditRef"),
            n => n["source"]!.AsObject().Remove("text"),
            n => n["unknownField"] = true,
            n => n["medications"]![0]!["evidence"]!["start"] = -1
        })
        {
            var bad = baseline.DeepClone();
            mutate(bad);
            Assert.Throws<InvalidOperationException>(() => ClinicalExportFormats.ValidateCompactJson(bad));
        }

        // Tampered span that does not reconstruct the original quote MUST fail consistency validation!
        var badSpan = compact with
        {
            Medications = [compact.Medications[0] with { Evidence = new(0, 5) }]
        };
        Assert.Throws<InvalidOperationException>(() => CompactClinicalExportProjection.ValidateConsistency(badSpan, canonical));
    }

    [Fact]
    public async Task Endpoints_CompactJsonIsDefault_AuditJsonIsSeparate_HistoricalProvenanceSurvivesModelChange()
    {
        using var f = new WorkspaceFactory { AllowPartialExport = true };
        var source = Stage19ExportTests.Source();
        f.Source.Override = source;
        var saved = Stage19ExportTests.Saved(source) with
        {
            ModelMetadata = Stage19ExportTests.Saved(source).ModelMetadata with
            {
                Model = "historical-gpt-model-2025-11",
                AzureDeployment = "historical-deployment-v1",
                PromptVersion = "clinical-v3-historical"
            }
        };
        await f.Repository.SaveExtractionAsync(saved.ExtractionId, saved);

        // Simulate changing default configured model/deployment AFTER extraction was saved!
        var cfg = f.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        cfg["Foundry:TargetModel"] = "future-gpt-model-2027-01";
        cfg["Foundry:Deployment"] = "future-deployment-v9";

        using var c = f.AuthorizedClient();
        using var compactResp = await c.GetAsync(Stage19ExportTests.Url(source, saved.ExtractionId, "json"));
        Assert.Equal(HttpStatusCode.OK, compactResp.StatusCode);
        Assert.EndsWith(".json", compactResp.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var compactJson = await compactResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("apollo.clinical.compact.v1", compactJson.GetProperty("schemaVersion").GetString());
        Assert.Equal("audit-json", compactJson.GetProperty("auditRef").GetProperty("auditExportFormat").GetString());

        using var auditResp = await c.GetAsync(Stage19ExportTests.Url(source, saved.ExtractionId, "audit-json"));
        Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
        Assert.EndsWith(".audit.json", auditResp.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var auditJson = await auditResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("apollo.clinical-extraction.export.v1", auditJson.GetProperty("schemaVersion").GetString());

        // Historical provenance MUST survive default model/deployment configuration changes!
        Assert.Equal("historical-gpt-model-2025-11", auditJson.GetProperty("extraction").GetProperty("model").GetString());
        Assert.Equal("historical-deployment-v1", auditJson.GetProperty("extraction").GetProperty("modelDeployment").GetString());
        Assert.Equal("clinical-v3-historical", auditJson.GetProperty("extraction").GetProperty("persistedProvenance").GetProperty("promptVersion").GetString());
        Assert.Equal(0, f.Azure.Calls);
    }

    [PostgresFact]
    public async Task V0013Migration_UpgradesExistingV0012PlatformDb_AndFreshDb_AllowsCompactAndAuditJsonInserts()
    {
        static string ReadEmbedded(string name)
        {
            using var stream = typeof(ClinicalExportEndpoint).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing embedded migration {name}");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        string v0012 = ReadEmbedded("Apollo.Backend.db.platform.migrations.V0012__structured_exports.sql");
        string v0013 = ReadEmbedded("Apollo.Backend.db.platform.migrations.V0013__compact_export_audit_formats.sql");

        // 1. Existing platform database (already at V0012 with original 3-format CHECK constraint and existing audit rows)
        await using (var existingDb = new IsolatedDatabase())
        {
            await existingDb.Initialize();
            await using var conn = new Npgsql.NpgsqlConnection(existingDb.ConnectionString);
            await conn.OpenAsync();
            // Create base platform tables without clinical_export_audit, then apply V0012 verbatim so it owns the pre-V0013 constraint.
            await using (var ddl = new Npgsql.NpgsqlCommand(SqlExtractionRepository.SchemaDdl, conn))
                await ddl.ExecuteNonQueryAsync();
            await using (var dropAudit = new Npgsql.NpgsqlCommand("DROP TABLE clinical_export_audit;", conn))
                await dropAudit.ExecuteNonQueryAsync();
            await using (var applyV12 = new Npgsql.NpgsqlCommand(v0012, conn))
                await applyV12.ExecuteNonQueryAsync();

            var saved = Stage19ExportTests.Saved();
            var repo = new SqlExtractionRepository(existingDb.ConnectionString, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlExtractionRepository>.Instance, false);
            await repo.SaveExtractionAsync(saved.ExtractionId, saved);
            var runId = Guid.Parse(saved.ExtractionId);
            var subjectId = Guid.NewGuid();

            var auditWriter = new SqlClinicalExportAudit(existingDb.ConnectionString);
            // Existing V0012 row succeeds for 'json'
            await auditWriter.Record(new(Guid.NewGuid(), runId, subjectId, "json", DateTimeOffset.UtcNow, "hash-pre", "source_grounded", 1024, new string('a', 64)), CancellationToken.None);
            // Before V0013, 'compact-json' and 'audit-json' MUST fail with 23514 check_violation
            foreach (string preFormat in new[] { "compact-json", "audit-json" })
            {
                var preEx = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
                    auditWriter.Record(new(Guid.NewGuid(), runId, subjectId, preFormat, DateTimeOffset.UtcNow, "hash-pre", "source_grounded", 512, new string('b', 64)), CancellationToken.None));
                Assert.Equal("23514", preEx.SqlState);
            }

            // Apply V0013 twice (verifies idempotency on existing DB!)
            for (int i = 0; i < 2; i++)
            {
                await using var applyV13 = new Npgsql.NpgsqlCommand(v0013, conn);
                await applyV13.ExecuteNonQueryAsync();
            }

            // After V0013, 'compact-json', 'audit-json', 'json', 'fhir', 'csv' ALL succeed while invalid 'pdf' still fails!
            foreach (string fmt in new[] { "compact-json", "audit-json", "json", "fhir", "csv" })
                await auditWriter.Record(new(Guid.NewGuid(), runId, subjectId, fmt, DateTimeOffset.UtcNow, "hash-post", "source_grounded", 512, new string('c', 64)), CancellationToken.None);

            var badEx = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
                auditWriter.Record(new(Guid.NewGuid(), runId, subjectId, "pdf", DateTimeOffset.UtcNow, "hash-post", "source_grounded", 512, new string('d', 64)), CancellationToken.None));
            Assert.Equal("23514", badEx.SqlState);

            await using (var check = new Npgsql.NpgsqlCommand(
                "SELECT (SELECT count(*) FROM clinical_export_audit), (SELECT count(*) FROM platform_schema_migrations WHERE version='V0013'), " +
                "has_table_privilege('cx_runtime','clinical_export_audit','INSERT'), has_table_privilege('cx_runtime','clinical_export_audit','UPDATE'), has_table_privilege('cx_runtime','clinical_export_audit','DELETE')", conn))
            {
                await using var r = await check.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal(6L, r.GetInt64(0)); // 1 pre-existing + 5 post-V0013 rows preserved
                Assert.Equal(1L, r.GetInt64(1));
                Assert.True(r.GetBoolean(2));
                Assert.False(r.GetBoolean(3));
                Assert.False(r.GetBoolean(4));
            }
        }

        // 2. Fresh isolated database initialized via SchemaDdl + V0013
        await using (var freshDb = new IsolatedDatabase())
        {
            await freshDb.Initialize();
            await using var conn = new Npgsql.NpgsqlConnection(freshDb.ConnectionString);
            await conn.OpenAsync();
            await using (var ddl = new Npgsql.NpgsqlCommand(SqlExtractionRepository.SchemaDdl, conn))
                await ddl.ExecuteNonQueryAsync();
            await using (var applyV13 = new Npgsql.NpgsqlCommand(v0013, conn))
                await applyV13.ExecuteNonQueryAsync();

            var saved = Stage19ExportTests.Saved();
            var repo = new SqlExtractionRepository(freshDb.ConnectionString, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlExtractionRepository>.Instance, false);
            await repo.SaveExtractionAsync(saved.ExtractionId, saved);
            var runId = Guid.Parse(saved.ExtractionId);
            var subjectId = Guid.NewGuid();

            var auditWriter = new SqlClinicalExportAudit(freshDb.ConnectionString);
            await auditWriter.Record(new(Guid.NewGuid(), runId, subjectId, "compact-json", DateTimeOffset.UtcNow, "hash-fresh", "source_grounded", 4200, new string('e', 64)), CancellationToken.None);
            await auditWriter.Record(new(Guid.NewGuid(), runId, subjectId, "audit-json", DateTimeOffset.UtcNow, "hash-fresh", "source_grounded", 46000, new string('f', 64)), CancellationToken.None);

            await using var verify = new Npgsql.NpgsqlCommand(
                "SELECT array_agg(format ORDER BY format) FROM clinical_export_audit WHERE extraction_id=@id", conn);
            verify.Parameters.AddWithValue("id", runId);
            var formats = (string[])(await verify.ExecuteScalarAsync())!;
            Assert.Equal(["audit-json", "compact-json"], formats);
        }
    }
}
