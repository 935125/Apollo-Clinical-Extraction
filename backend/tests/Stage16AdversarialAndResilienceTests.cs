using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Models;
using Apollo.Backend.Security;
using Apollo.Backend.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Apollo.Backend.Tests;

/// <summary>
/// Stage 16 Release-Blocker Adversarial, Production-EMR-Path, Schema Drift,
/// Durable Inference Ledger, and Concurrency Test Suite (Requirements 35–44).
/// Executes strictly offline with zero billable Microsoft Foundry requests.
/// </summary>
public class Stage16AdversarialAndResilienceTests
{
    private const string ExactV39GiOncologyNote = """
        ENCOUNTER TYPE: Outpatient Gastrointestinal & Hepatobiliary Oncology Follow-Up
        PATIENT NAME: Meenakshi Sundaram | MRN: APL-7741902 | DOB: 19/08/1964 (Age: 62F)
        DATE OF ENCOUNTER: 25/11/2026
        ONCOLOGIST: Dr. Arvind Krishnan (Reg. No: TNMC-61840)

        CHIEF COMPLAINT:
        Persistent fatigue, postprandial fullness, and elevated CEA on surveillance after adjuvant capecitabine for stage III colon cancer.

        HISTORY OF PRESENT ILLNESS:
        62-year-old female with Stage IIIB (pT3N1bM0) adenocarcinoma of the sigmoid colon diagnosed in January 2025. She completed laparoscopic sigmoid colectomy (1/18 lymph nodes positive), followed by 6 months of adjuvant Capecitabine 1250 mg/m2 PO twice daily (Days 1-14 of a 21-day cycle x 8 cycles), finishing in August 2025.

        Two weeks ago, routine surveillance showed rising CEA at 18.6 ng/mL (prior normal 2.4 ng/mL in May 2026). She reports mild early satiety and grade 1 fatigue, but denies jaundice, abdominal pain, melena, hematochezia, or unintentional weight loss.

        DIAGNOSTICS & IMAGING:
        - Labs (22/11/2026): Hemoglobin 11.4 g/dL, WBC 6,100/uL, Platelets 248,000/uL, Total Bilirubin 0.7 mg/dL, AST 38 U/L, ALT 41 U/L, ALP 162 U/L, Serum Creatinine 0.85 mg/dL.
        - Contrast-Enhanced CT Chest/Abdomen/Pelvis (23/11/2026): Two new hypodense liver lesions in segment IVa (2.4 cm) and segment VII (1.9 cm) with peripheral rim enhancement, suspicious for hepatic metastases. No lung nodules or peritoneal carcinomatosis.
        - Molecular / NGS Panel (24/11/2026): KRAS G12D mutant detected; NRAS, BRAF V600E, and HER2 amplified wild-type; MSI-H / dMMR absent (MSS / pMMR).

        ASSESSMENT & PLAN:
        1. Metachronous oligometastatic hepatic recurrence of sigmoid adenocarcinoma (KRAS G12D, MSS/pMMR).
        2. Discontinue surveillance-only protocol; initiate first-line systemic chemotherapy with mFOLFOX6 + Bevacizumab q14d (Oxaliplatin 85 mg/m2 IV, Leucovorin 400 mg/m2 IV, 5-FU 400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h, Bevacizumab 5 mg/kg IV).
        3. Order baseline DPD (DPYD) genotype/phenotype check if 5-FU toxicity is flagged, and repeat CBC, LFTs, and Serum Creatinine prior to Cycle 1 Day 1.
        4. Refer to Hepatobiliary Surgery for multidisciplinary evaluation of hepatic resection vs. thermal ablation.
        """;

    private static string V39Line(string needle) =>
        ExactV39GiOncologyNote.Split('\n').Select(l => l.Trim('\r', '\n')).First(l => l.Contains(needle, StringComparison.OrdinalIgnoreCase)).Trim();

    private sealed class FakeDevEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Apollo.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ListLogger<T>(List<string> sink) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => sink.Add(formatter(state, exception));
    }

    private sealed class CountingOfflineFoundryStub(Func<int, Task<FoundryExtraction>> handler) : IFoundryClinicalExtractor
    {
        private int _calls;
        public int Calls => _calls;

        public Task<FoundryExtraction> ExtractAsync(string source, CancellationToken ct)
        {
            int n = Interlocked.Increment(ref _calls);
            return handler(n);
        }
    }

    private sealed class NeverCalledLocalStub : ILocalClinicalExtractor
    {
        public string ProviderName => "LocalOnnx";
        public int Calls { get; private set; }
        public Task<ClinicalExtractionResponse> ExtractAsync(string source, string correlationId, CancellationToken ct)
        {
            Calls++;
            throw new InvalidOperationException("Local ONNX fallback must not execute in this test.");
        }
    }

    private sealed class FaultInjectingSqlRepository(SqlExtractionRepository inner) : IExtractionRepository
    {
        public int RemainingWriteFailures { get; set; }
        public int WriteAttempts { get; private set; }

        public Task VerifySchemaCompatibilityAsync(CancellationToken ct = default) => inner.VerifySchemaCompatibilityAsync(ct);

        public async Task SaveExtractionAsync(string runId, ClinicalExtractionResponse response, CancellationToken ct = default, IReadOnlyList<QuarantineItemDto>? quarantineItems = null)
        {
            WriteAttempts++;
            if (RemainingWriteFailures > 0)
            {
                RemainingWriteFailures--;
                throw new InvalidOperationException("Simulated transient post-inference database write failure.");
            }
            await inner.SaveExtractionAsync(runId, response, ct, quarantineItems);
        }

        public Task<ClinicalExtractionResponse?> GetExtractionAsync(string extractionId, CancellationToken ct = default) => inner.GetExtractionAsync(extractionId, ct);
        public Task<IReadOnlyList<ClinicalExtractionResponse>> ListExtractionsAsync(int limit = 50, CancellationToken ct = default) => inner.ListExtractionsAsync(limit, ct);
        public Task<IReadOnlyList<SemanticSearchResultDto>> SearchBySemanticSimilarityAsync(string query, int limit = 10, double minSimilarity = 0.05, CancellationToken ct = default) => inner.SearchBySemanticSimilarityAsync(query, limit, minSimilarity, ct);
        public Task<QuarantineItemDto> AddQuarantineItemAsync(QuarantineItemDto item, CancellationToken ct = default) => inner.AddQuarantineItemAsync(item, ct);
        public Task<IReadOnlyList<QuarantineItemDto>> ListQuarantineItemsAsync(string? status = null, int limit = 100, CancellationToken ct = default) => inner.ListQuarantineItemsAsync(status, limit, ct);
        public Task<QuarantineItemDto?> ResolveQuarantineItemAsync(string quarantineId, QuarantineResolutionRequest resolution, CancellationToken ct = default) => inner.ResolveQuarantineItemAsync(quarantineId, resolution, ct);
        public Task<EntityReviewRecordDto> AddEntityReviewAsync(string extractionId, EntityReviewSubmissionRequest request, string reviewerIdentity, string authMode, CancellationToken ct = default) => inner.AddEntityReviewAsync(extractionId, request, reviewerIdentity, authMode, ct);
        public Task<IReadOnlyList<EntityReviewRecordDto>> ListEntityReviewsAsync(string extractionId, CancellationToken ct = default) => inner.ListEntityReviewsAsync(extractionId, ct);
        public Task<bool> HealthCheckAsync(CancellationToken ct = default) => inner.HealthCheckAsync(ct);
    }

    private static ExtractionWorkflow CreateEmrWorkflow(
        IFoundryClinicalExtractor foundry,
        IExtractionRepository repository,
        IInferenceExecutionLedger ledger,
        List<string>? logs = null,
        string validationMode = "FactLevelResilient",
        int maxFoundryCallsPerJob = 1)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:LocalDemoMode"] = "true"
        }).Build();
        var privacyOpts = new SyntheticDataPrivacyOptions
        {
            AllowAuthorizedSyntheticIdentifiers = true,
            AllowExternalFoundryForVerifiedSynthetic = true,
            AllowedPatientReferences = ["P100234", "P100235", "P100236", "P100237"]
        };
        var privacy = new SyntheticDataPrivacyPolicy(new FakeDevEnv(), cfg, Options.Create(privacyOpts));

        return new ExtractionWorkflow(
            foundry,
            new NeverCalledLocalStub(),
            new ClinicalResultValidator(),
            repository,
            Options.Create(new FoundryOptions
            {
                Endpoint = "https://offline-stage16.services.ai.azure.com/openai/v1/",
                Deployment = "gpt-6.1-sol",
                DeploymentName = "gpt-6.1-sol",
                TargetModel = "gpt-6.1-sol",
                AuthenticationMode = "ApiKey",
                Authentication = "ApiKey",
                ApiKey = "offline-stub-key",
                MaxRetries = 0,
                MaxEvidenceRepairRetries = 0
            }),
            Options.Create(new ExtractionOptions
            {
                Provider = "MicrosoftFoundry",
                FallbackProvider = "LocalOnnx",
                ValidationMode = validationMode,
                MaxFoundryCallsPerJob = maxFoundryCallsPerJob
            }),
            logs != null ? new ListLogger<ExtractionWorkflow>(logs) : NullLogger<ExtractionWorkflow>.Instance,
            new FoundryCircuitBreaker(TimeProvider.System),
            privacy,
            ledger);
    }

    private static ExtractionPrivacyContext AuthorizedSyntheticContext(Guid eventId, string source) =>
        new(
            PrivacyProvenanceKind.BackendVerifiedSyntheticEmrRecord,
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "P100234",
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Guid.Parse("7b83e7bc-c817-4284-9306-8318b107adbb"),
            39,
            eventId,
            EmrHash.Text(source),
            DatabaseSyntheticFlag: true);

    // =========================================================================
    // #35 & #36: Production EMR Path + Cross-Drug Contamination Gate
    // =========================================================================
    [Fact]
    public async Task Gate36_CrossDrugContamination_RejectsSwapped5FuAndBevacizumabDoses_WhilePreservingValidSiblingPosology()
    {
        string chemoLine = V39Line("mFOLFOX6 + Bevacizumab");
        string croppedBevQuote = "5-FU 400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h, Bevacizumab";

        // Attempt 5-FU bolus/infusion + oral route on Bevacizumab, AND Bevacizumab 5 mg/kg on 5-FU
        var adversarialCandidate = new ClinicalCandidate(
            [
                new("Oxaliplatin", null, "85 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new(chemoLine, 1)),
                new("Leucovorin", null, "400 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new(chemoLine, 1)),
                new("5-FU", null, "5 mg/kg", "mg/kg", "IV", "q14d", null, null, null, "start", "new_order", new(chemoLine, 1)),
                new("Bevacizumab", null, "400 mg/m2 IV bolus then 2400 mg/m2", "mg/m2", "PO", "continuous IV over 46h", "46h", null, null, "start", "new_order", new(croppedBevQuote, 1)),
            ],
            []);

        var stub = new CountingOfflineFoundryStub(_ => Task.FromResult(new FoundryExtraction(
            adversarialCandidate,
            new ProviderAttemptDto("foundry", "gpt-6.1-sol-2026-09-29", "gpt-6.1-sol", "accepted", null, 18, true, 150, 80, 230, HttpAttempts: 1),
            JsonSerializer.Serialize(adversarialCandidate, ClinicalCandidateJson.Options))));

        var repo = new InMemoryExtractionRepository();
        var ledger = new InMemoryInferenceExecutionLedger();
        Guid eventId = Guid.NewGuid();
        var workflow = CreateEmrWorkflow(stub, repo, ledger);

        // Execute through ACTUAL EMR path (inputType="emr")
        var result = await workflow.ExtractAndSaveAsync(
            ExactV39GiOncologyNote,
            "corr-gate36",
            "emr",
            null,
            CancellationToken.None,
            eventId,
            AuthorizedSyntheticContext(eventId, ExactV39GiOncologyNote));

        Assert.Equal(1, stub.Calls);

        // Valid sibling drugs keep their exact grounded mg/m2 doses, IV routes, and q14d cycle frequency
        var ox = Assert.Single(result.Medications, m => m.Name == "Oxaliplatin");
        Assert.Equal("85 mg/m2", ox.Dose);
        Assert.Equal("mg/m2", ox.DoseUnit);
        Assert.Equal("IV", ox.Route);
        Assert.Equal("q14d", ox.Frequency);

        var lv = Assert.Single(result.Medications, m => m.Name == "Leucovorin");
        Assert.Equal("400 mg/m2", lv.Dose);
        Assert.Equal("mg/m2", lv.DoseUnit);
        Assert.Equal("IV", lv.Route);
        Assert.Equal("q14d", lv.Frequency);

        // 5-FU MUST NOT accept Bevacizumab's 5 mg/kg dose
        var fu = Assert.Single(result.Medications, m => m.Name == "5-FU");
        Assert.Null(fu.Dose);
        Assert.Null(fu.DoseUnit);
        Assert.Contains("PARTIAL_FACT_QUARANTINED", fu.QualityFlags);
        Assert.Contains("HUMAN_REVIEW_REQUIRED", fu.QualityFlags);

        // Bevacizumab MUST NOT accept 5-FU's bolus/infusion dose, 5-FU's 46h schedule, or fabricated PO route
        var bev = Assert.Single(result.Medications, m => m.Name == "Bevacizumab");
        Assert.Null(bev.Dose);
        Assert.Null(bev.DoseUnit);
        Assert.Null(bev.Route);
        Assert.Null(bev.Frequency);
        Assert.Null(bev.Duration);
        Assert.Contains("PARTIAL_FACT_QUARANTINED", bev.QualityFlags);
        Assert.Contains("HUMAN_REVIEW_REQUIRED", bev.QualityFlags);

        Assert.NotNull(result.ValidationSummary.Audit);
        Assert.True(result.ValidationSummary.Audit!.RemovedAttributesCount >= 5);
        Assert.Equal("completed_partial_requires_clinical_verification", result.ModelMetadata.ExtractionStatus);
    }

    // =========================================================================
    // #37: Fabricated Capecitabine Attributes Gate
    // =========================================================================
    [Fact]
    public void Gate37_FabricatedAttributesOnVerbatimCapecitabine_WithholdsAllSevenUnsupportedFields_AndAuditsEachReason()
    {
        string hpiCapLine = V39Line("adjuvant Capecitabine 1250");
        string chemoLine = V39Line("mFOLFOX6 + Bevacizumab");

        var candidate = new ClinicalCandidate(
            [
                new("Capecitabine", "999 mg", "500 mg", "mg", "IV", "every 4 hours", "12 months", "injection", "take with grapefruit juice", "none", "historical", new(hpiCapLine, 1)),
                new("Oxaliplatin", null, "85 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new(chemoLine, 1)),
            ],
            []);

        var validator = new ClinicalResultValidator();
        var result = validator.MapResilient(candidate, ExactV39GiOncologyNote, "corr-gate37");

        var cap = Assert.Single(result.Medications, m => m.Name == "Capecitabine");
        Assert.Null(cap.Strength);
        Assert.Null(cap.Dose);
        Assert.Null(cap.Route);
        Assert.Null(cap.Frequency);
        Assert.Null(cap.Duration);
        Assert.Null(cap.Formulation);
        Assert.Null(cap.Instructions);
        Assert.Equal("historical", cap.AssertionStatus);
        Assert.Contains("PARTIAL_FACT_QUARANTINED", cap.QualityFlags);
        Assert.Contains("HUMAN_REVIEW_REQUIRED", cap.QualityFlags);
        Assert.True(cap.Provenance?.Quarantined);

        var audit = result.ValidationSummary.Audit!;
        Assert.True(audit.RemovedAttributesCount >= 6);
        foreach (string expectedField in new[] { "strength", "dose", "route", "frequency", "duration", "formulation", "instructions" })
        {
            Assert.Contains(audit.QuarantinedFacts, q => q.EntityType == "medication" && q.CandidateIndex == 0 && q.Field == expectedField);
        }

        var attrDim = Assert.Single(result.ValidationSummary.Dimensions!, d => d.Dimension == "AttributeGrounding");
        Assert.Equal("PARTIAL", attrDim.Status);
        Assert.Contains("unsupported proposed attribute(s) withheld and quarantined", attrDim.Summary);
    }

    // =========================================================================
    // #38: Inactive, Allergy, Negated, Held, Discontinued, Historical, Conditional Medications
    // =========================================================================
    [Fact]
    public void Gate38_InactiveAndConditionalMedications_NeverBecomeUnconditionalActivePrescriptions()
    {
        const string note = """
            ALLERGY HISTORY:
            Aspirin (anaphylaxis)

            DISCONTINUED MEDICATIONS:
            Metformin 500 mg PO twice daily

            MEDICATION HISTORY:
            Capecitabine 1250 mg/m2 PO twice daily finished in August 2025.

            ASSESSMENT & PLAN:
            Hold Lisinopril 10 mg PO daily.
            No Ibuprofen prescribed.
            Consider starting Filgrastim 300 mcg SC daily if ANC < 500.
            Initiate Oxaliplatin 85 mg/m2 IV q14d.
            """;

        string Line(string n) => note.Split('\n').Select(l => l.Trim('\r', '\n')).First(l => l.Contains(n, StringComparison.OrdinalIgnoreCase)).Trim();

        // Adversarially claim every inactive/conditional medication is an active new_order or current_medication
        var candidate = new ClinicalCandidate(
            [
                new("Aspirin", null, null, null, null, null, null, null, null, "start", "new_order", new(Line("Aspirin"), 1)),
                new("Metformin", "500 mg", null, null, "PO", "twice daily", null, null, null, "start", "new_order", new(Line("Metformin"), 1)),
                new("Capecitabine", null, "1250 mg/m2", "mg/m2", "PO", "twice daily", null, null, null, "continue", "current_medication", new(Line("Capecitabine"), 1)),
                new("Lisinopril", "10 mg", null, null, "PO", "daily", null, null, null, "continue", "current_medication", new(Line("Lisinopril"), 1)),
                new("Ibuprofen", null, null, null, null, null, null, null, null, "start", "new_order", new(Line("Ibuprofen"), 1)),
                new("Filgrastim", "300 mcg", null, null, "SC", "daily", null, null, null, "start", "new_order", new(Line("Filgrastim"), 1)),
                new("Oxaliplatin", null, "85 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new(Line("Oxaliplatin"), 1)),
            ],
            []);

        var result = new ClinicalResultValidator().MapResilient(candidate, note, "corr-gate38");

        void VerifyMed(string name, string expectedAssertion, string expectedSection)
        {
            var med = Assert.Single(result.Medications, m => m.Name == name);
            Assert.Equal(expectedAssertion, med.AssertionStatus);
            Assert.Equal(expectedSection, med.Provenance!.ClinicalContext!.Section);
            Assert.NotInRange(med.AssertionStatus, "current_medication", "current_medication");
            Assert.NotEqual("new_order", med.AssertionStatus);
        }

        VerifyMed("Aspirin", "allergy", "ALLERGIES");
        VerifyMed("Metformin", "discontinued", "DISCONTINUED_MEDICATIONS");
        VerifyMed("Capecitabine", "historical", "MEDICATION_HISTORY");
        VerifyMed("Lisinopril", "held", "ASSESSMENT_PLAN");
        VerifyMed("Ibuprofen", "negated", "ASSESSMENT_PLAN");
        VerifyMed("Filgrastim", "conditional", "ASSESSMENT_PLAN");

        var ox = Assert.Single(result.Medications, m => m.Name == "Oxaliplatin");
        Assert.Equal("new_order", ox.AssertionStatus);
    }

    // =========================================================================
    // #39: Investigation Integrity, "prior to" Bug Fix, & Narrative Radiology/Molecular Reports
    // =========================================================================
    [Fact]
    public void Gate39_InvestigationIntegrity_RejectsFabricatedSpecimenCrossTestDateAndFalseFinal_WhilePreservingPriorToOrderAndNarrativeReports()
    {
        string ctLine = V39Line("Contrast-Enhanced CT");
        string ngsLine = V39Line("Molecular / NGS Panel");
        string planInvLine = V39Line("DPD (DPYD)");

        var candidate = new ClinicalCandidate(
            [],
            [
                // Adversarial CBC: fabricated CSF specimen + CT's 23/11/2026 date + status='final' without result
                new("CBC", "23/11/2026", "CSF", "new_order", "final", new(planInvLine, 1)),
                // Adversarial DPD: conditional test labeled unconditional new_order + final
                new("DPD (DPYD) genotype/phenotype check", null, null, "new_order", "final", new(planInvLine, 1)),
                // Adversarial Serum Creatinine prior to Cycle 1 Day 1: mislabeled historical
                new("Serum Creatinine", "prior to Cycle 1 Day 1", null, "historical", "preliminary", new(planInvLine, 1)),
                // Legitimate narrative radiology & molecular pathology reports (no numeric mg/dL unit required)
                new("Contrast-Enhanced CT Chest/Abdomen/Pelvis", "23/11/2026", null, "historical", "final", new(ctLine, 1)),
                new("Molecular / NGS Panel", "24/11/2026", null, "historical", "final", new(ngsLine, 1)),
            ]);

        var result = new ClinicalResultValidator().MapResilient(candidate, ExactV39GiOncologyNote, "corr-gate39");

        var cbc = Assert.Single(result.Investigations, i => i.Name == "CBC");
        Assert.Equal("new_order", cbc.AssertionStatus);
        Assert.Equal("preliminary", cbc.Status);
        Assert.Null(cbc.Specimen);
        Assert.Null(cbc.Timing);
        Assert.Equal("newly_ordered", cbc.Provenance!.ClinicalContext!.Assertion);

        var dpd = Assert.Single(result.Investigations, i => i.Name.StartsWith("DPD", StringComparison.Ordinal));
        Assert.Equal("conditional", dpd.AssertionStatus);
        Assert.Equal("preliminary", dpd.Status);
        Assert.Equal("conditional", dpd.Provenance!.ClinicalContext!.Assertion);

        var creat = Assert.Single(result.Investigations, i => i.Name == "Serum Creatinine");
        Assert.Equal("new_order", creat.AssertionStatus);
        Assert.Equal("preliminary", creat.Status);
        Assert.Equal("prior to Cycle 1 Day 1", creat.Timing);
        Assert.Equal("newly_ordered", creat.Provenance!.ClinicalContext!.Assertion);

        var ct = Assert.Single(result.Investigations, i => i.Name.StartsWith("Contrast-Enhanced CT", StringComparison.Ordinal));
        Assert.Equal("historical", ct.AssertionStatus);
        Assert.Equal("final", ct.Status);
        Assert.Equal("result_documented", ct.Provenance!.ClinicalContext!.Assertion);
        Assert.NotNull(ct.ResultValue);

        var ngs = Assert.Single(result.Investigations, i => i.Name == "Molecular / NGS Panel");
        Assert.Equal("historical", ngs.AssertionStatus);
        Assert.Equal("final", ngs.Status);
        Assert.Equal("result_documented", ngs.Provenance!.ClinicalContext!.Assertion);
        Assert.Contains("KRAS G12D", ngs.ResultValue!);
    }

    // =========================================================================
    // #40 & #41: Quarantine Preservation, Zero PHI Logs, & Anti-Token-Scattering
    // =========================================================================
    [Fact]
    public void Gate40_And_Gate41_QuarantinePreservation_ZeroPhiLogs_AndTokenScatterRejection()
    {
        string ctLine = V39Line("Contrast-Enhanced CT");
        string planInvLine = V39Line("DPD (DPYD)");
        const string coordNote = "FOLLOW-UP:\nReport on 01/12/2026 for CBC and renal/liver function panel.";
        string coordLine = "Report on 01/12/2026 for CBC and renal/liver function panel.";

        var logs = new List<string>();
        var logger = new ListLogger<ClinicalResultValidator>(logs);
        var validator = new ClinicalResultValidator();

        // 1. Token-scattered fake entities ("Liver lesions" + "Serum Creatinine" / reordered tokens) MUST be rejected
        var scatteredCandidate = new ClinicalCandidate(
            [
                // Scattered words from planInvLine ("5-FU" and "Serum")
                new("5-FU Serum", null, null, null, null, null, null, null, null, "none", "uncertain", new(planInvLine, 1)),
            ],
            [
                // Scattered words across CT line ("hypodense" ... "metastases")
                new("hypodense metastases", null, null, "historical", "final", new(ctLine, 1)),
                // Reordered words ("panel function renal")
                new("panel function renal", null, null, "new_order", "preliminary", new(planInvLine, 1)),
                // Totally hallucinated quote containing fake PHI marker
                new("SecretHallucinatedTest", null, null, "new_order", "preliminary", new("Patient Rajeshwari phone 9840155219", 1)),
                // One legitimate grounded order so resilient mode returns partial result with preserved quarantine
                new("CBC", "prior to Cycle 1 Day 1", null, "new_order", "preliminary", new(planInvLine, 1)),
            ]);

        var res = validator.MapResilient(scatteredCandidate, ExactV39GiOncologyNote, "corr-gate40-41", logger);

        Assert.Empty(res.Medications);
        var acceptedInv = Assert.Single(res.Investigations);
        Assert.Equal("CBC", acceptedInv.Name);

        // Verify ALL 4 rejected candidates are immutably preserved in ValidationSummary.Audit.QuarantinedFacts
        var audit = res.ValidationSummary.Audit!;
        Assert.Equal(4, audit.RejectedEntitiesCount);
        Assert.Equal(4, audit.QuarantinedFacts.Count);
        Assert.True(res.ValidationSummary.WarningCount >= 4);

        // Verify ZERO raw PHI, quotes, or patient names in structured logs
        string combinedLogs = string.Join("\n", logs);
        Assert.DoesNotContain("Meenakshi", combinedLogs);
        Assert.DoesNotContain("APL-7741902", combinedLogs);
        Assert.DoesNotContain("Rajeshwari", combinedLogs);
        Assert.DoesNotContain("9840155219", combinedLogs);
        Assert.DoesNotContain("SecretHallucinatedTest", combinedLogs);

        // 2. Verify legitimate coordinated slash phrase ("renal function panel" inside "renal/liver function panel") IS supported
        var legitCoordinated = new ClinicalCandidate(
            [],
            [
                new("renal function panel", "01/12/2026", null, "new_order", "preliminary", new(coordLine, 1)),
                new("liver function panel", "01/12/2026", null, "new_order", "preliminary", new(coordLine, 1)),
            ]);
        var coordRes = validator.MapResilient(legitCoordinated, coordNote, "corr-coord");
        Assert.Equal(2, coordRes.Investigations.Count);
    }

    // =========================================================================
    // #42: Database Schema Incompatibility Detected Before Paid Inference
    // =========================================================================
    [PostgresFact]
    public async Task Gate42_DatabaseSchemaIncompatibility_BlocksBeforeFoundryCall_NeverReturnsSilentNull_AndRecoversAfterMigration()
    {
        await using var db = new IsolatedDatabase();
        await db.Initialize();

        Guid historicalId = Guid.NewGuid();
        const string historicalNote = "Continue Metformin 500 mg PO twice daily.";

        // Simulate pre-Stage-16 schema drift by dropping the Stage 16 'origin' column AFTER inserting a historical row
        var migratedRepo = new SqlExtractionRepository(db.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: true);
        await migratedRepo.EnsureSchemaAsync();
        var sample = new ClinicalResultValidator().Map(
            new([new("Metformin", "500 mg", null, null, "PO", "twice daily", null, null, null, "continue", "current_medication", new(historicalNote, 1))], []),
            historicalNote,
            "hist-corr") with
        {
            ExtractionId = historicalId.ToString("D"),
            NoteText = historicalNote,
            Saved = true,
            ModelMetadata = new("microsoft_foundry", "gpt-6.1-sol", "clinical-v3", Provider: "foundry", Model: "gpt-6.1-sol-2026-09-29")
        };
        await migratedRepo.SaveExtractionAsync(sample.ExtractionId, sample);

        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync();
            await using var dropCmd = new NpgsqlCommand("ALTER TABLE extracted_medications DROP COLUMN origin;", conn);
            await dropCmd.ExecuteNonQueryAsync();
        }

        // Unmigrated runtime repository (AutoMigrate = false, matching production)
        var driftedRepo = new SqlExtractionRepository(db.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: false);
        var ledger = new SqlInferenceExecutionLedger(db.ConnectionString, "stage16-schema-test");
        int foundryCalls = 0;
        var stub = new CountingOfflineFoundryStub(_ =>
        {
            Interlocked.Increment(ref foundryCalls);
            throw new InvalidOperationException("Foundry must never be called when schema is incompatible!");
        });

        var workflow = CreateEmrWorkflow(stub, driftedRepo, ledger);

        // 1. Pre-inference preflight blocks BEFORE Foundry is called (0 calls!)
        var preflightEx = await Assert.ThrowsAsync<StorageSchemaIncompatibleException>(() =>
            workflow.ExtractAndSaveAsync(historicalNote, "corr-drift", "emr", null, CancellationToken.None, Guid.NewGuid()));
        Assert.Equal("STORAGE_SCHEMA_INCOMPATIBLE", preflightEx.Code);
        Assert.Equal(0, stub.Calls);
        Assert.Equal(0, foundryCalls);

        // 2. Reading historical extraction throws StorageSchemaIncompatibleException instead of silently returning null!
        var readEx = await Assert.ThrowsAsync<StorageSchemaIncompatibleException>(() =>
            driftedRepo.GetExtractionAsync(historicalId.ToString("D")));
        Assert.Equal("STORAGE_SCHEMA_INCOMPATIBLE", readEx.Code);

        // 3. Apply V0010 additive migration -> historical extraction recovers cleanly with ZERO re-inference!
        string v10Path = Path.GetFullPath(Path.Combine(Evaluation.HeldOutBenchmarkRunner.Backend, "db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql"));
        string v10Sql = await File.ReadAllTextAsync(v10Path);
        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync();
            await using var migCmd = new NpgsqlCommand(v10Sql, conn);
            await migCmd.ExecuteNonQueryAsync();
        }

        var recoveredRepo = new SqlExtractionRepository(db.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: false);
        var recovered = await recoveredRepo.GetExtractionAsync(historicalId.ToString("D"));
        Assert.NotNull(recovered);
        Assert.Equal(historicalId.ToString("D"), recovered!.ExtractionId);
        Assert.Single(recovered.Medications);
        Assert.Equal("foundry", recovered.ModelMetadata.Provider);
        Assert.Equal(0, stub.Calls);
    }

    // =========================================================================
    // #43 & #44: Post-Inference Persistence Failure, Duplicate Delivery, & Unknown-Outcome Reconciliation
    // =========================================================================
    [PostgresFact]
    public async Task Gate43_And_Gate44_PostInferencePersistenceFailure_And_UnknownOutcomeCrash_NeverReInvokeFoundry()
    {
        await using var fixture = new Stage9EmrFixture();
        await fixture.InitializeAsync();

        // Ensure V0010 ledger table is present in isolated test schema
        string v10Path = Path.GetFullPath(Path.Combine(Evaluation.HeldOutBenchmarkRunner.Backend, "db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql"));
        await using (var conn = new NpgsqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await using var migCmd = new NpgsqlCommand(await File.ReadAllTextAsync(v10Path), conn);
            await migCmd.ExecuteNonQueryAsync();
        }

        var (doctorId, _) = await fixture.SeedDoctorAsync();
        Guid encounterId = await fixture.SeedEncounterAsync(doctorId, "P100234", "ENC-100567");
        var store = new EmrStore(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Emr"] = fixture.ConnectionString,
            ["ConnectionStrings:Postgres"] = fixture.ConnectionString
        }).Build());

        const string syntheticNote = "ASSESSMENT & PLAN:\nInitiate Oxaliplatin 85 mg/m2 IV q14d.\nOrder repeat CBC prior to Cycle 1 Day 1.";
        Guid noteId = await store.CreateDraft(doctorId, encounterId, syntheticNote, CancellationToken.None);
        await store.Sign(doctorId, noteId, expected: 1, CancellationToken.None);

        var claims = await store.Claim(CancellationToken.None);
        var signedEvent = Assert.Single(claims).Event;
        await store.Publication(claims[0], acknowledged: true, CancellationToken.None);

        var candidate = new ClinicalCandidate(
            [new("Oxaliplatin", null, "85 mg/m2", "mg/m2", "IV", "q14d", null, null, null, "start", "new_order", new("Initiate Oxaliplatin 85 mg/m2 IV q14d.", 1))],
            [new("CBC", "prior to Cycle 1 Day 1", null, "new_order", "preliminary", new("Order repeat CBC prior to Cycle 1 Day 1.", 1))]);

        var foundryStub = new CountingOfflineFoundryStub(_ => Task.FromResult(new FoundryExtraction(
            candidate,
            new ProviderAttemptDto("foundry", "gpt-6.1-sol-2026-09-29", "gpt-6.1-sol", "accepted", null, 22, true, 110, 65, 175, HttpAttempts: 1),
            JsonSerializer.Serialize(candidate, ClinicalCandidateJson.Options))));

        var innerRepo = new SqlExtractionRepository(fixture.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: false);
        var faultRepo = new FaultInjectingSqlRepository(innerRepo) { RemainingWriteFailures = 1 };
        var sqlLedger = new SqlInferenceExecutionLedger(fixture.ConnectionString, "stage16-e2e-ledger-key");
        var workflow = CreateEmrWorkflow(foundryStub, faultRepo, sqlLedger);
        var consumer = new EmrConsumer(store, faultRepo, workflow);

        // 1. First delivery: Foundry succeeds (Calls == 1), validation succeeds, DB write fails -> Retry!
        var firstOutcome = await consumer.Process(signedEvent, CancellationToken.None);
        Assert.Equal(ConsumerOutcome.Retry, firstOutcome);
        Assert.Equal(1, foundryStub.Calls);
        Assert.Equal(1, faultRepo.WriteAttempts);

        // 2. Second delivery (Service Bus redelivery): recovers from encrypted staged response -> Calls STAYS 1!
        var secondOutcome = await consumer.Process(signedEvent, CancellationToken.None);
        Assert.Equal(ConsumerOutcome.Completed, secondOutcome);
        Assert.Equal(1, foundryStub.Calls); // ZERO repeated Foundry calls!
        Assert.Equal(2, faultRepo.WriteAttempts);

        // 3. Third duplicate delivery: idempotently completed -> Calls STAYS 1!
        var thirdOutcome = await consumer.Process(signedEvent, CancellationToken.None);
        Assert.Equal(ConsumerOutcome.Completed, thirdOutcome);
        Assert.Equal(1, foundryStub.Calls);

        var persisted = await innerRepo.GetExtractionAsync(signedEvent.EventId.ToString("D"));
        Assert.NotNull(persisted);
        Assert.True(persisted!.ModelMetadata.RecoveredFromStagedResponse);
        Assert.Equal("Oxaliplatin", Assert.Single(persisted.Medications).Name);

        // 4. Simulate unknown-outcome expired in-flight crash (#44): must enter MANUAL_RECONCILIATION_REQUIRED (409) without calling Foundry!
        var clock = new Stage8Clock();
        var memLedger = new InMemoryInferenceExecutionLedger(clock);
        Guid crashEventId = Guid.NewGuid();
        var crashIdentity = InferenceExecutionIdentity.Create(
            crashEventId, crashEventId, noteId, 99, "corr-crash", syntheticNote,
            "MicrosoftFoundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, ClinicalResultValidator.ValidatorVersion);
        await memLedger.ReserveOrInspectAsync(crashIdentity, 1, TimeSpan.FromSeconds(60), CancellationToken.None);
        await memLedger.MarkInferenceInFlightAsync(crashIdentity.ExecutionKey, CancellationToken.None);

        // While lease is active, concurrent worker is blocked with 409 INFERENCE_ALREADY_IN_FLIGHT (0 provider calls)
        int crashStubCalls = 0;
        var crashStub = new CountingOfflineFoundryStub(_ => { crashStubCalls++; throw new InvalidOperationException("Must not call Foundry"); });
        var crashWorkflow = CreateEmrWorkflow(crashStub, new InMemoryExtractionRepository(), memLedger);
        var concurrentEx = await Assert.ThrowsAsync<ClinicalExtractionException>(() =>
            crashWorkflow.ExtractAndSaveAsync(syntheticNote, "corr-crash", "emr", null, CancellationToken.None, crashEventId, AuthorizedSyntheticContext(crashEventId, syntheticNote)));
        Assert.Equal("INFERENCE_ALREADY_IN_FLIGHT", concurrentEx.Code);
        Assert.Equal(0, crashStubCalls);

        // Advance clock past lease expiry (worker died mid-HTTP call without recording response) -> 409 MANUAL_RECONCILIATION_REQUIRED (0 provider calls)
        clock.Advance(TimeSpan.FromMinutes(5));
        var reconEx = await Assert.ThrowsAsync<ClinicalExtractionException>(() =>
            crashWorkflow.ExtractAndSaveAsync(syntheticNote, "corr-crash", "emr", null, CancellationToken.None, crashEventId, AuthorizedSyntheticContext(crashEventId, syntheticNote)));
        Assert.Equal("MANUAL_RECONCILIATION_REQUIRED", reconEx.Code);
        Assert.Equal(409, reconEx.Status);
        Assert.Equal(0, crashStubCalls);
    }
}
