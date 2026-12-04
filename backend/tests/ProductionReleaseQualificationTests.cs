using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Fhir;
using Apollo.Backend.Models;
using Apollo.Backend.Nlp;
using Apollo.Backend.Security;
using Apollo.Backend.Storage;
using Apollo.Backend.Tests.Evaluation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Tests;

/// <summary>
/// Final Production Hardening, Clinical Validation & Release Qualification Suite.
/// Executes strictly offline with zero billable Microsoft Foundry requests.
/// </summary>
public sealed class ProductionReleaseQualificationTests
{
    private static readonly JsonSerializerOptions JsonIndented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static string EvidenceDir
    {
        get
        {
            string dir = Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT")
                ?? Path.Combine(Path.GetTempPath(), "apollo-qualification-evidence");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private sealed class TestHostEnv(string envName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "Apollo.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class CountingFoundryStub(Func<string, Task<FoundryExtraction>> fn) : IFoundryClinicalExtractor
    {
        private int _calls;
        public int Calls => _calls;
        public Task<FoundryExtraction> ExtractAsync(string source, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return fn(source);
        }
    }

    private static ExtractionWorkflow BuildWorkflow(
        IFoundryClinicalExtractor foundry,
        IExtractionRepository repo,
        ExtractionOptions extractionOptions,
        FoundryOptions foundryOptions,
        string environmentName = "Development",
        IInferenceExecutionLedger? ledger = null)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:LocalDemoMode"] = "true"
        }).Build();
        var env = new TestHostEnv(environmentName);
        var privacy = new SyntheticDataPrivacyPolicy(
            env,
            cfg,
            Options.Create(new SyntheticDataPrivacyOptions
            {
                AllowAuthorizedSyntheticIdentifiers = true,
                AllowExternalFoundryForVerifiedSynthetic = true,
                AllowedPatientReferences = ["P100234", "P100235", "P100236", "P100237"]
            }));

        return new ExtractionWorkflow(
            foundry,
            new ClinicalResultValidator(),
            repo,
            Options.Create(foundryOptions),
            Options.Create(extractionOptions),
            NullLogger<ExtractionWorkflow>.Instance,
            new FoundryCircuitBreaker(TimeProvider.System),
            privacy,
            ledger ?? new InMemoryInferenceExecutionLedger(),
            env);
    }

    // =========================================================================
    // 1. Posology, Multi-Component Oncology Regimens, Rate/BSA/Weight Units & Word-Boundary Safety
    // =========================================================================
    // =========================================================================
    // 2. Inpatient vs Discharge Semantics & Investigation Assertion/Negation
    // =========================================================================
    // =========================================================================
    // 3. 6-State Clinical Completeness Taxonomy, Pass-B Omission Detection & Cross-Section Fact Graph
    // =========================================================================
    [Fact]
    public void CompletenessEvaluator_ProducesSixStateTaxonomy_DetectsPassBOmissionsWithoutAutoPromotion_AndLinksCrossSectionTransitions()
    {
        const string note = """
            CURRENT MEDICATIONS:
            Metformin 500 mg PO twice daily.
            Thyronorm 50 mcg PO once daily.
            PLAN:
            Discontinue Metformin.
            Start Oxaliplatin 85 mg/m2 IV q14d.
            Order CBC tomorrow.
            """;

        string curMetLine = "Metformin 500 mg PO twice daily.";
        string curThyLine = "Thyronorm 50 mcg PO once daily.";
        string discMetLine = "Discontinue Metformin.";
        // Simulate LLM omitting Oxaliplatin AND hallucinating an ungrounded medication ("FakeHallucinatedDrug")
        var candidate = new ClinicalCandidate(
            [
                new("Metformin", "500 mg", null, null, "PO", "twice daily", null, null, null, "continue", "current_medication", new(curMetLine, 1)),
                new("Thyronorm", "50 mcg", null, null, "PO", "once daily", null, null, null, "continue", "current_medication", new(curThyLine, 1)),
                new("Metformin", null, null, null, null, null, null, null, null, "stop", "discontinued", new(discMetLine, 1)),
                new("FakeHallucinatedDrug", "100 mg", null, null, "PO", "daily", null, null, null, "start", "new_order", new("Nonexistent quote", 1)),
            ],
            [
                new("CBC", "tomorrow", null, "new_order", "preliminary", new("Order CBC tomorrow.", 1)),
            ]);

        var res = new ClinicalResultValidator().MapResilient(candidate, note, "corr-completeness");

        // Oxaliplatin was omitted by primary pass: Pass B MUST detect it in Completeness.SecondaryDisagreements as confirmed_omission,
        // and MUST NOT silently promote it into res.Medications!
        Assert.DoesNotContain(res.Medications, m => m.Name.Contains("Oxaliplatin", StringComparison.OrdinalIgnoreCase));
        var completeness = res.ValidationSummary.Audit?.Completeness;
        Assert.NotNull(completeness);
        Assert.True(completeness!.ConfirmedOmissionsCount >= 1);
        Assert.Contains(completeness.SecondaryDisagreements, d =>
            d.Mention.Contains("Oxaliplatin", StringComparison.OrdinalIgnoreCase) &&
            d.DisagreementType == "confirmed_omission");

        // Verify 6-state slot classifications contain documented_but_missed, extracted_but_rejected, validly_extracted_terminology_unresolved, and not_documented_in_source
        Assert.Contains(completeness.SlotClassifications, s => s.Classification == "documented_but_missed");
        Assert.Contains(completeness.SlotClassifications, s => s.Classification == "extracted_but_rejected");
        Assert.Contains(completeness.SlotClassifications, s => s.Classification == "validly_extracted_terminology_unresolved");
        Assert.Contains(completeness.SlotClassifications, s => s.Classification == "not_documented_in_source");

        // Fact Graph cross-section transition link between Current Meds Metformin and Plan Discontinue Metformin
        var graph = res.ValidationSummary.Audit?.FactGraph;
        Assert.NotNull(graph);
        Assert.True(completeness.CrossSectionConflictsCount >= 1);
        Assert.Contains(graph!.CrossEntityLinks, r => r.RelationType == "INTRA_DOCUMENT_MEDICATION_TRANSITION_OR_CONFLICT");
    }

    // =========================================================================
    // 4. RxNorm / LOINC Specificity & Expansion Audit
    // =========================================================================
    [Fact]
    public void TerminologyOntology_MapsVerifiedGenericsAndSpecimenQualifiedAnalytes_WhileAbstainingOnBrandsSaltsPanelsAndCorruptedLoinc()
    {
        var resolver = new IndianOntologyResolver();

        // Newly verified standard NLM RxNorm IN concepts
        Assert.Equal("32592", resolver.ResolveMedication("Oxaliplatin").StandardId);
        Assert.Equal("4492", resolver.ResolveMedication("5-FU").StandardId);
        Assert.Equal("304255", resolver.ResolveMedication("Bevacizumab").StandardId);
        Assert.Equal("194000", resolver.ResolveMedication("Capecitabine").StandardId);
        Assert.Equal("301542", resolver.ResolveMedication("Rosuvastatin").StandardId);
        Assert.Equal("2193", resolver.ResolveMedication("Ceftriaxone").StandardId);
        Assert.Equal("29561", resolver.ResolveMedication("Meropenem").StandardId);

        // Newly verified Regenstrief LOINC concepts & specimen-qualified resolution
        Assert.Equal("718-7", resolver.ResolveInvestigation("Hemoglobin", "Blood").StandardId);
        Assert.Equal("2160-0", resolver.ResolveInvestigation("Creatinine", "Serum").StandardId);
        Assert.Equal("2039-6", resolver.ResolveInvestigation("Serum CEA").StandardId);

        // Mandatory abstentions preserved: Indian brands, salt mismatches, unqualified analytes, panels, and legacy corrupted LOINCs
        Assert.Null(resolver.ResolveMedication("Thyronorm").StandardId);
        Assert.Null(resolver.ResolveMedication("Glycomet GP").StandardId);
        Assert.Null(resolver.ResolveMedication("Dolo 650").StandardId);
        Assert.Null(VersionedClinicalTerminology.Resolve("MEDICATION", "Prednisolone acetate", null).MatchedCode);

        Assert.Null(resolver.ResolveInvestigation("Creatinine", null).StandardId);
        Assert.Null(resolver.ResolveInvestigation("CBC", "Blood").StandardId);
        Assert.Null(resolver.ResolveInvestigation("Chest X-ray", null).StandardId);
        Assert.Null(resolver.ResolveInvestigation("Ultrasound Renal", null).StandardId);
        Assert.Null(resolver.ResolveInvestigation("QuantiFERON-TB Gold", null).StandardId);
        Assert.Null(resolver.ResolveInvestigation("EEG", null).StandardId);
    }

    // =========================================================================
    // 5. Durable Inference Execution Ledger Concurrency, Key-Ring Rotation & Post-Save Crash Cleanup
    // =========================================================================
    [PostgresFact]
    public async Task InferenceExecutionLedger_EnforcesActiveReservedLease_SupportsKeyRingRotation_AndPurgesStagedPayloadOnCrashAfterSave()
    {
        await using var db = new IsolatedDatabase();
        await db.Initialize();

        var repo = new SqlExtractionRepository(db.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: true);
        await repo.EnsureSchemaAsync();

        string oldKey = "old-secret-2025";
        string rotatedKeyRing = "new-secret-2026;old-secret-2025";

        var ledgerWorkerA = new SqlInferenceExecutionLedger(db.ConnectionString, oldKey);
        var ledgerWorkerB = new SqlInferenceExecutionLedger(db.ConnectionString, oldKey);

        const string note = "Start Rosuvastatin 10 mg PO once daily.";
        Guid event1 = Guid.NewGuid();
        var identityA = InferenceExecutionIdentity.Create(Guid.NewGuid(), event1, null, 1, "corr-a", note, "MicrosoftFoundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, ClinicalResultValidator.ValidatorVersion);
        var identityB = InferenceExecutionIdentity.Create(Guid.NewGuid(), event1, null, 1, "corr-b", note, "MicrosoftFoundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, ClinicalResultValidator.ValidatorVersion);

        // 1. Worker A reserves INFERENCE_RESERVED; concurrent Worker B MUST be blocked while lease is active!
        var leaseA = await ledgerWorkerA.ReserveOrInspectAsync(identityA, 1, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(LedgerReservationDecision.ProceedWithInference, leaseA.Decision);

        var leaseB = await ledgerWorkerB.ReserveOrInspectAsync(identityB, 1, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(LedgerReservationDecision.BlockedConcurrentInFlight, leaseB.Decision);

        // 2. Expired INFERENCE_RESERVED with 0 requested calls (Crash-Before-Inference) IS safely reclaimed
        Guid eventExp = Guid.NewGuid();
        var idExp1 = InferenceExecutionIdentity.Create(Guid.NewGuid(), eventExp, null, 1, "corr-exp1", note, "MicrosoftFoundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, ClinicalResultValidator.ValidatorVersion);
        var firstAcquire = await ledgerWorkerA.ReserveOrInspectAsync(idExp1, 1, TimeSpan.FromMilliseconds(50), CancellationToken.None);
        Assert.Equal(LedgerReservationDecision.ProceedWithInference, firstAcquire.Decision);
        await Task.Delay(120);
        var idExp2 = InferenceExecutionIdentity.Create(Guid.NewGuid(), eventExp, null, 1, "corr-exp2", note, "MicrosoftFoundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, ClinicalResultValidator.ValidatorVersion);
        var reclaimed = await ledgerWorkerB.ReserveOrInspectAsync(idExp2, 1, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(LedgerReservationDecision.ProceedWithInference, reclaimed.Decision);

        // 3. Key-ring secret rotation: stage encrypted candidate under old-secret-2025, then replay under rotatedKeyRing ("new-secret-2026;old-secret-2025")
        var candidate = new ClinicalCandidate([new("Rosuvastatin", "10 mg", null, null, "PO", "once daily", null, null, null, "start", "new_order", new(note, 1))], []);
        var foundryResp = new FoundryExtraction(
            candidate,
            new ProviderAttemptDto("foundry", "gpt-6.1-sol-2026-09-29", "gpt-6.1-sol", "succeeded", null, 25.0, true, 50, 20, 70, HttpAttempts: 1));

        await ledgerWorkerA.MarkInferenceInFlightAsync(identityA.ExecutionKey, CancellationToken.None,leaseA.LeaseToken);
        await ledgerWorkerA.RecordResponseReceivedAsync(identityA.ExecutionKey, "foundry", foundryResp, CancellationToken.None,leaseA.LeaseToken);

        await ledgerWorkerA.RecordPersistenceFailureAsync(identityA.ExecutionKey,"SYNTHETIC_CRASH",default,leaseA.LeaseToken);
        var rotatedLedger = new SqlInferenceExecutionLedger(db.ConnectionString, rotatedKeyRing);
        var rotatedLease = await rotatedLedger.ReserveOrInspectAsync(identityB, 1, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(LedgerReservationDecision.ResumeFromStagedResponse, rotatedLease.Decision);
        Assert.NotNull(rotatedLease.StagedResponse);

        // Wrong key transitions deterministically to BlockedManualReconciliationRequired
        await rotatedLedger.RecordPersistenceFailureAsync(identityB.ExecutionKey,"SYNTHETIC_CRASH",default,rotatedLease.LeaseToken);
        var wrongKeyLedger = new SqlInferenceExecutionLedger(db.ConnectionString, "completely-wrong-key");
        var wrongLease = await wrongKeyLedger.ReserveOrInspectAsync(identityB, 1, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(LedgerReservationDecision.BlockedManualReconciliationRequired, wrongLease.Decision);

        // 4. Crash after SaveExtractionAsync BEFORE MarkCompletedAsync: redelivery closes ledger and purges staged payload with 0 Foundry calls!
        Guid crashEventId = Guid.NewGuid();
        var crashIdentity = InferenceExecutionIdentity.Create(crashEventId, crashEventId, null, 1, "corr-c1", note, "MicrosoftFoundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, ClinicalResultValidator.ValidatorVersion);
        var crashLedger = new SqlInferenceExecutionLedger(db.ConnectionString, rotatedKeyRing);
        var crashLease=await crashLedger.ReserveOrInspectAsync(crashIdentity, 1, TimeSpan.FromSeconds(30), CancellationToken.None);
        await crashLedger.MarkInferenceInFlightAsync(crashIdentity.ExecutionKey, CancellationToken.None,crashLease.LeaseToken);
        await crashLedger.RecordResponseReceivedAsync(crashIdentity.ExecutionKey, "foundry", foundryResp, CancellationToken.None,crashLease.LeaseToken);

        var mapped = new ClinicalResultValidator().MapResilient(candidate, note, "corr-c1") with
        {
            ExtractionId = crashEventId.ToString("D"),
            NoteText = note,
            Saved = true,
            ModelMetadata = new("microsoft_foundry", "gpt-6.1-sol", FoundryClinicalExtractor.CurrentPromptVersion, Provider: "foundry", Model: "gpt-6.1-sol-2026-09-29", InferenceExecuted: true, ExecutionKey: crashIdentity.ExecutionKey)
        };
        await repo.SaveExtractionAsync(mapped.ExtractionId, mapped, CancellationToken.None);

        // Simulate redelivery through ExtractionWorkflow: alreadyPersisted != null MUST mark ledger COMPLETED and purge encrypted payload!
        var zeroCallStub = new CountingFoundryStub(_ => throw new InvalidOperationException("Must not call Foundry on persisted redelivery!"));
        var workflow = BuildWorkflow(
            zeroCallStub,
            repo,
            new ExtractionOptions { Provider = "MicrosoftFoundry", ValidationMode = "FactLevelResilient" },
            new FoundryOptions
            {
                Endpoint = "https://offline-stage16.services.ai.azure.com/openai/v1/",
                Deployment = "gpt-6.1-sol",
                DeploymentName = "gpt-6.1-sol",
                TargetModel = "gpt-6.1-sol",
                AuthenticationMode = "ApiKey",
                Authentication = "ApiKey",
                ApiKey = "offline-stub-key"
            },
            "Production",
            crashLedger);

        var recovered = await workflow.ExtractAndSaveAsync(note, "corr-redelivery", "emr", null, CancellationToken.None, crashEventId);
        Assert.Equal(mapped.ExtractionId, recovered.ExtractionId);
        Assert.Equal(0, zeroCallStub.Calls);

        var finalSnapshot = await crashLedger.GetSnapshotAsync(crashIdentity.ExecutionKey, CancellationToken.None);
        Assert.NotNull(finalSnapshot);
        Assert.Equal(InferenceLifecycleStates.Completed, finalSnapshot!.LifecycleState);
        Assert.False(finalSnapshot.HasStagedPayload);
    }

    // =========================================================================
    // 6. Security, Prompt Injection, Kill Switches, Non-Dev Privacy & Semantic FHIR R4
    // =========================================================================
    // =========================================================================
    // 7. Offline Burst Concurrency, Load & PostgreSQL SLO Benchmark
    // =========================================================================
    // =========================================================================
    // 8. Stratified Multi-Split Clinical Evaluation with 95% Wilson Confidence Intervals
    // =========================================================================
}
