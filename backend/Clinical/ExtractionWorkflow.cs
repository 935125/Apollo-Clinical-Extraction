// End-to-end clinical extraction orchestrator coordinating concurrency limits, privacy/PHI screening,
// database schema preflight, idempotent execution ledger leases, Foundry inference, validation, and atomic persistence.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apollo.Backend.Models;
using Apollo.Backend.Nlp;
using Apollo.Backend.Security;
using Apollo.Backend.Storage;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Orchestrates the complete lifecycle of a clinical note extraction request, guaranteeing
/// zero-leakage screening, duplicate-inference prevention via the execution ledger, bounded self-repair,
/// transactional persistence, and PHI-free observability.
/// </summary>
public sealed class ExtractionWorkflow(
    IFoundryClinicalExtractor foundry,
    ClinicalResultValidator validator,
    IExtractionRepository repository,
    IOptions<FoundryOptions> options,
    IOptions<ExtractionOptions> extractionOptions,
    ILogger<ExtractionWorkflow> logger,
    FoundryCircuitBreaker circuit,
    SyntheticDataPrivacyPolicy privacyPolicy,
    IInferenceExecutionLedger executionLedger,
    IHostEnvironment? hostEnvironment = null,
    ExtractionCapacity? capacity = null)
{
    private readonly IInferenceExecutionLedger _ledger = executionLedger;
    private readonly SemaphoreSlim _capacity = capacity?.Gate ?? new(4,4);

    /// <summary>
    /// Acquires a per-host concurrency slot without queueing and runs the full extract-validate-persist pipeline.
    /// Throws a 503 <see cref="ClinicalExtractionException"/> immediately if host extraction capacity is saturated.
    /// </summary>
    public async Task<ClinicalExtractionResponse> ExtractAndSaveAsync(
        string noteText,string correlationId,string inputType,string? sourceFileName,CancellationToken ct,
        Guid? durableExtractionId=null,ExtractionPrivacyContext? privacyContext=null,ClinicalSourceIdentityDto? sourceIdentity=null)
    {
        if(!await _capacity.WaitAsync(0,ct))
            throw new ClinicalExtractionException("EXTRACTION_CAPACITY_EXCEEDED",503,"Extraction capacity is busy. Retry later; no provider request was sent.");
        try { return await ExtractCoreAsync(noteText,correlationId,inputType,sourceFileName,ct,durableExtractionId,privacyContext,sourceIdentity); }
        finally { _capacity.Release(); }
    }

    private async Task<ClinicalExtractionResponse> ExtractCoreAsync(
        string noteText,
        string correlationId,
        string inputType,
        string? sourceFileName,
        CancellationToken ct,
        Guid? durableExtractionId = null,
        ExtractionPrivacyContext? privacyContext = null,
        ClinicalSourceIdentityDto? sourceIdentity = null)
    {
        ct.ThrowIfCancellationRequested();
        ClinicalObservability.RecordNoteReceived();
        if (extractionOptions.Value.PauseAllExtractions)
        {
            ClinicalObservability.RecordKillSwitchBlock();
            throw new ClinicalExtractionException("EXTRACTION_PAUSED_BY_OPERATOR", 503, "Clinical extraction processing is paused by operator kill switch. Signed notes remain safely queued.");
        }
        if (string.IsNullOrWhiteSpace(noteText))
            throw new ClinicalExtractionException("EMPTY_NOTE_TEXT", 400, "A clinical note is required.");
        if (noteText.Length > 65536)
            throw new ClinicalExtractionException("NOTE_EXCEEDS_64KIB_LIMIT", 400, "The note exceeds 65,536 characters.");

        string primaryProvider = extractionOptions.Value.Provider?.Trim() ?? "MicrosoftFoundry";
        if (!primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
            throw new ClinicalExtractionException("EXTRACTION_PROVIDER_INVALID", 503, "Microsoft Foundry is the only supported extraction provider.");
        var privacyDecision = privacyPolicy.Evaluate(privacyContext, primaryProvider);
        if (!privacyDecision.AllowSyntheticIdentifiers)
        {
            // Pattern-based identifier screening precedes inference; fail closed for all real, unknown, or unverified records.
            ZeroLeakageValidator.Validate(noteText);
        }
        else
        {
            var detected = ZeroLeakageValidator.Scan(noteText);
            if (detected.Count > 0)
            {
                logger.LogInformation(
                    "Authorized Development synthetic test record permitted under {PolicyReason}; provider={Provider}; patientRef={PatientRef}; eventId={EventId}; identifierCategories={Categories}",
                    privacyDecision.ReasonCode,
                    primaryProvider,
                    privacyContext?.PatientReference,
                    privacyContext?.EventId,
                    string.Join(",", detected.Select(d => d.Type).Distinct()));
            }
        }

        // Mandatory Stage 16/17 preflight: verify database connectivity & schema compatibility BEFORE any provider call.
        try
        {
            await repository.VerifySchemaCompatibilityAsync(ct);
        }
        catch (StorageSchemaIncompatibleException)
        {
            ClinicalObservability.RecordSchemaIncompatibility();
            throw;
        }

        Guid resolvedExtractionGuid = durableExtractionId ?? Guid.NewGuid();
        string extractionId = resolvedExtractionGuid.ToString("D");

        var identity = InferenceExecutionIdentity.Create(
            resolvedExtractionGuid,
            durableExtractionId,
            privacyContext?.NoteId,
            privacyContext?.NoteVersion,
            correlationId,
            noteText,
            primaryProvider,
            options.Value.EffectiveDeployment,
            FoundryClinicalExtractor.CurrentPromptVersion,
            ClinicalResultValidator.ValidatorVersion);

        // Enforce idempotency when a durable extraction ID is supplied, rejecting mismatched source notes or non-Foundry records.
        if (durableExtractionId.HasValue)
        {
            var alreadyPersisted = await repository.GetExtractionAsync(extractionId, ct);
            if (alreadyPersisted != null)
            {
                if (alreadyPersisted.NoteText != noteText || alreadyPersisted.ModelMetadata.SourceIdentity != sourceIdentity
                    || alreadyPersisted.ModelMetadata.Provider != "foundry" || alreadyPersisted.ModelMetadata.InferenceExecuted != true
                    || alreadyPersisted.ModelMetadata.FallbackTriggered == true)
                    throw new ClinicalExtractionException("EXISTING_EXTRACTION_REQUIRES_REVIEW", 409,
                        "The saved extraction does not match this source and the current Foundry-only contract. Existing data were preserved; review is required.");
                ClinicalObservability.RecordDuplicateInferencePrevented();
                if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
                {
                    await _ledger.MarkCompletedAsync(alreadyPersisted.ModelMetadata.ExecutionKey ?? identity.ExecutionKey, alreadyPersisted.ModelMetadata.FinalExecutedProvider ?? "MicrosoftFoundry", CancellationToken.None);
                }
                return alreadyPersisted with { ModelMetadata=alreadyPersisted.ModelMetadata with { ReusedPersistedResult=true } };
            }
        }

        string validationMode = (inputType.Equals("emr", StringComparison.OrdinalIgnoreCase)
                || inputType.Equals("op_recommendations", StringComparison.OrdinalIgnoreCase))
            && !string.Equals(extractionOptions.Value.ValidationMode, "Strict", StringComparison.OrdinalIgnoreCase)
            ? "FactLevelResilient"
            : "Strict";

        var watch = Stopwatch.StartNew();
        ClinicalExtractionResponse accepted;
        FoundryExtraction? capturedAzure = null;
        bool recoveredFromStaged = false;
        string? leaseToken=null;

        {
            if (extractionOptions.Value.DisableCloudInference)
            {
                ClinicalObservability.RecordKillSwitchBlock();
                throw new ClinicalExtractionException("CLOUD_INFERENCE_DISABLED_BY_OPERATOR", 503, "Microsoft Foundry inference is disabled by the operator.");
            }

            FoundryExtraction? azure = null;
            string? configurationFault = ProviderRoutingPolicy.ConfigurationFault(options.Value);
            if (configurationFault != null)
                throw ProviderRoutingPolicy.Reject(new(configurationFault, new("foundry", options.Value.TargetModel, options.Value.EffectiveDeployment, "blocked_configuration", configurationFault, 0, false, HttpAttempts: 0, CorrelationId: correlationId), true));

            int maxRepairRetries = Math.Clamp(options.Value.MaxEvidenceRepairRetries, 0, 2);
            int maxProviderCalls = Math.Max(1, Math.Clamp(extractionOptions.Value.MaxFoundryCallsPerJob, 1, 3) + maxRepairRetries);
            var leaseDuration = TimeSpan.FromSeconds(Math.Clamp(Math.Max(extractionOptions.Value.LedgerLeaseSeconds,
                options.Value.TimeoutSeconds*(1+maxRepairRetries)+30),30,1200));

            // Reserve an idempotent execution lease in the ledger to prevent duplicate paid calls or resume from a staged response.
            var reservation = await _ledger.ReserveOrInspectAsync(identity, maxProviderCalls, leaseDuration, ct);
            leaseToken=reservation.LeaseToken;
            switch (reservation.Decision)
            {
                case LedgerReservationDecision.AlreadyCompleted:
                    ClinicalObservability.RecordDuplicateInferencePrevented();
                    var completed = await repository.GetExtractionAsync(extractionId, ct);
                    if (completed != null)
                        return completed with { ModelMetadata=completed.ModelMetadata with { ReusedPersistedResult=true } };
                    throw new ClinicalExtractionException("EXTRACTION_RECORD_MISSING", 503, "Execution ledger marked completed, but persisted extraction record was not found.");

                case LedgerReservationDecision.BlockedTerminalRejection:
                    ClinicalObservability.RecordDuplicateInferencePrevented();
                    throw new ClinicalExtractionException(
                        reservation.LastErrorCode ?? "AZURE_INVALID_EVIDENCE",
                        422,
                        "Prior execution for this clinical event failed strict source validation; automatic re-inference is blocked.");

                case LedgerReservationDecision.BlockedConcurrentInFlight:
                    ClinicalObservability.RecordDuplicateInferencePrevented();
                    throw new ClinicalExtractionException(
                        "INFERENCE_ALREADY_IN_FLIGHT",
                        409,
                        "Another worker holds an active inference lease for this clinical event.");

                case LedgerReservationDecision.BlockedManualReconciliationRequired:
                    ClinicalObservability.RecordManualReconciliationBlock();
                    throw new ClinicalExtractionException(
                        reservation.LastErrorCode=="EXECUTION_CONFIGURATION_CHANGED" ? "EXECUTION_CONFIGURATION_CHANGED" : "MANUAL_RECONCILIATION_REQUIRED",
                        409,
                        "A prior execution requires operator reconciliation before another paid request. Automatic re-inference is blocked.");

                case LedgerReservationDecision.BlockedBudgetExceeded:
                    ClinicalObservability.RecordDuplicateInferencePrevented();
                    throw new ClinicalExtractionException(
                        "INFERENCE_BUDGET_EXCEEDED",
                        429,
                        "Configured provider call budget for this extraction job has been exhausted.");

                case LedgerReservationDecision.ResumeFromStagedResponse:
                    ClinicalObservability.RecordDuplicateInferencePrevented();
                    recoveredFromStaged = true;
                    azure = reservation.StagedResponse!;
                    capturedAzure = azure;
                    logger.LogInformation(
                        "Recovering extraction {ExtractionId} from durable staged response without invoking Microsoft Foundry (executionKey={ExecutionKey}).",
                        extractionId,
                        identity.ExecutionKey);
                    break;
            }

            try
            {
                var foundryAttempts = new List<ProviderAttemptDto>();
                if (!recoveredFromStaged)
                {
                    if (!circuit.Enter(options.Value))
                    {
                        throw new FoundryAttemptException("AZURE_CIRCUIT_OPEN", new("foundry", options.Value.TargetModel, options.Value.EffectiveDeployment, "circuit_open", "AZURE_CIRCUIT_OPEN", 0, false, HttpAttempts: 0, CorrelationId: correlationId));
                    }

                    using var invocation = FoundryInvocationContext.Begin(correlationId);
                    await _ledger.MarkInferenceInFlightAsync(identity.ExecutionKey, ct,leaseToken);
                    ClinicalObservability.RecordProviderInvocation("MicrosoftFoundry", isFallback: false);
                    azure = await foundry.ExtractAsync(noteText, ct);
                    capturedAzure = azure;
                    await _ledger.RecordResponseReceivedAsync(identity.ExecutionKey, "MicrosoftFoundry", azure, CancellationToken.None,leaseToken);
                }

                // Validate the provider candidate and perform bounded diagnostic-guided repair retries when configured.
                foundryAttempts.Add(azure!.Attempt);
                int repairAttempt = 0;
                while (true)
                {
                    try
                    {
                        accepted = validationMode == "FactLevelResilient"
                            ? validator.MapResilient(azure.Candidate, noteText, correlationId, logger)
                            : validator.Map(azure.Candidate, noteText, correlationId);
                        if (accepted.ValidationSummary.HasErrors)
                            throw new InvalidClinicalEvidenceException(ClinicalValidationRule.VALIDATION_SUMMARY_ERRORS);
                        await _ledger.RecordValidationOutcomeAsync(identity.ExecutionKey, accepted: true, errorCode: null, CancellationToken.None,leaseToken);
                        break;
                    }
                    catch (InvalidClinicalEvidenceException rejection) when (!recoveredFromStaged && repairAttempt < maxRepairRetries && !string.IsNullOrWhiteSpace(azure.RawStructuredContent))
                    {
                        repairAttempt++;
                        logger.LogWarning(
                            "Foundry evidence validation failed on attempt {Attempt}; triggering bounded self-repair ({RepairAttempt}/{MaxRepair}): rule={ValidationRuleId}; category={ValidationCategory}; entityType={ValidationEntityType}; entityIndex={ValidationEntityIndex}; field={ValidationField}",
                            repairAttempt, repairAttempt, maxRepairRetries, rejection.Diagnostic.RuleId, rejection.Diagnostic.Category,
                            rejection.Diagnostic.EntityType, rejection.Diagnostic.EntityIndex, rejection.Diagnostic.Field);
                        foundryAttempts[^1] = azure.Attempt with { Outcome = "rejected", Reason = "AZURE_INVALID_EVIDENCE" };
                        await _ledger.MarkInferenceInFlightAsync(identity.ExecutionKey, ct,leaseToken);
                        azure = await foundry.RepairAsync(noteText, azure.RawStructuredContent!, rejection.Diagnostic, ct);
                        capturedAzure = azure;
                        await _ledger.RecordResponseReceivedAsync(identity.ExecutionKey, "MicrosoftFoundry", azure, CancellationToken.None,leaseToken);
                        foundryAttempts.Add(azure.Attempt);
                    }
                }

                circuit.Success();
                bool hasPartialQuarantine = accepted.ValidationSummary.Audit?.PartiallyAcceptedEntities > 0
                    || accepted.ValidationSummary.Audit?.QuarantinedEntitiesCount > 0
                    || accepted.ValidationSummary.Audit?.RemovedAttributesCount > 0;

                string validationResultCode = accepted.ValidationSummary.HasErrors
                    ? "review_required"
                    : hasPartialQuarantine
                        ? "partially_validated_quarantined_requires_review"
                        : "source_validated_requires_review";

                accepted = accepted with
                {
                    ModelMetadata = new(
                        "microsoft_foundry",
                        azure.Attempt.Deployment!,
                        FoundryClinicalExtractor.CurrentPromptVersion,
                        foundryAttempts.All(a => a.PromptTokens.HasValue) ? foundryAttempts.Sum(a => a.PromptTokens!.Value) : null,
                        foundryAttempts.All(a => a.CompletionTokens.HasValue) ? foundryAttempts.Sum(a => a.CompletionTokens!.Value) : null,
                        foundryAttempts.All(a => a.TotalTokens.HasValue) ? foundryAttempts.Sum(a => a.TotalTokens!.Value) : null,
                        null,
                        "foundry",
                        azure.Attempt.Model,
                        azure.Attempt.Deployment,
                        null,
                        true,
                        foundryAttempts,
                        "passed",
                        RoutingMode: "primary",
                        PrimaryInvocationStatus: "accepted",
                        FallbackTriggered: false,
                        ValidationResult: validationResultCode,
                        ValidatorVersion: ClinicalResultValidator.ValidatorVersion,
                        ValidationMode: validationMode,
                        ExecutionKey: identity.ExecutionKey,
                        RecoveredFromStagedResponse: recoveredFromStaged)
                };
            }
            catch (InvalidClinicalEvidenceException rejection)
            {
                circuit.Success();
                await _ledger.RecordValidationOutcomeAsync(identity.ExecutionKey, accepted: false, errorCode: "AZURE_INVALID_EVIDENCE", CancellationToken.None,leaseToken);
                logger.LogWarning("Clinical evidence rejected: {Code}; rule={ValidationRuleId}; category={ValidationCategory}; entityType={ValidationEntityType}; entityIndex={ValidationEntityIndex}; field={ValidationField}",
                    "AZURE_INVALID_EVIDENCE", rejection.Diagnostic.RuleId, rejection.Diagnostic.Category,
                    rejection.Diagnostic.EntityType, rejection.Diagnostic.EntityIndex, rejection.Diagnostic.Field);
                var attempt = azure!.Attempt with { Outcome = "rejected", Reason = "AZURE_INVALID_EVIDENCE" };
                capturedAzure = azure with { Attempt = attempt };
                throw ProviderRoutingPolicy.Reject(new("AZURE_INVALID_EVIDENCE", attempt), rejection.Diagnostic);
            }
            catch (FoundryAttemptException failure)
            {
                await _ledger.RecordPreInferenceOrTransientFailureAsync(
                    identity.ExecutionKey,
                    failure.Reason,
                    outcomeUnknown: failure.OutcomeUnknown,
                    CancellationToken.None,leaseToken);

                if (ProviderRoutingPolicy.IsTransient(failure.Reason) && failure.Reason != "AZURE_CIRCUIT_OPEN")
                    circuit.TransientFailure(options.Value);
                else if (failure.Reason != "AZURE_CIRCUIT_OPEN")
                    circuit.Success();

                ClinicalObservability.RecordInferenceFailure();
                throw ProviderRoutingPolicy.Reject(failure);
            }
            catch (ClinicalExtractionException failure)
            {
                circuit.Success();
                if(failure.Code!="INFERENCE_LEASE_LOST")
                {
                    if(failure.Status==422)await _ledger.RecordValidationOutcomeAsync(identity.ExecutionKey,false,failure.Code,CancellationToken.None,leaseToken);
                    else await _ledger.RecordPreInferenceOrTransientFailureAsync(identity.ExecutionKey,failure.Code,false,CancellationToken.None,leaseToken);
                }
                throw;
            }
            catch (OperationCanceledException)
            {
                circuit.Success();
                await _ledger.RecordPreInferenceOrTransientFailureAsync(identity.ExecutionKey,"CALLER_CANCELLED_OUTCOME_UNKNOWN",true,CancellationToken.None,leaseToken);
                throw;
            }
        }

        ct.ThrowIfCancellationRequested();
        bool anyIncomplete = accepted.ValidationSummary.Audit?.PartiallyAcceptedEntities > 0
            || accepted.ValidationSummary.Audit?.RemovedAttributesCount > 0
            || accepted.Medications.Any(m => m.QualityFlags.Contains("PARTIAL_FACT_QUARANTINED"))
            || accepted.RecommendationCoverage is { Complete: false }
            || accepted.RecommendationCoverage?.RejectedCandidates.Count > 0;
        string finalExtractionStatus = accepted.ModelMetadata.ExtractionStatus is "partial_capability_limited_requires_clinical_verification"
            ? "partial_capability_limited_requires_clinical_verification"
            : anyIncomplete
                ? "completed_partial_requires_clinical_verification"
                : "completed_requires_review";

        accepted = accepted with
        {
            ModelMetadata = accepted.ModelMetadata with
            {
                RequestedPrimaryProvider = primaryProvider,
                SourceIdentity = sourceIdentity,
                FinalExecutedProvider = "MicrosoftFoundry",
                ExtractionStatus = finalExtractionStatus,
                ValidationResult = accepted.ModelMetadata.ValidationResult ?? (accepted.ValidationSummary.HasErrors ? "review_required" : "source_validated_requires_review"),
                Attempts = accepted.ModelMetadata.Attempts?.Select(a => a with { CorrelationId = correlationId }).ToList()
            },
            ExtractionId = extractionId,
            CorrelationId = correlationId,
            ExecutionDurationMs = Math.Round(watch.Elapsed.TotalMilliseconds, 2),
            InputType = inputType,
            SourceFileName = sourceFileName,
            NoteText = noteText,
            Saved = true
        };

        var quarantine = Quarantine(accepted);
        try
        {
            // One call, one transaction: provider failures cannot catch persistence failures.
            await repository.SaveExtractionAsync(extractionId, accepted, ct, quarantine);
            if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
            {
                await _ledger.MarkCompletedAsync(identity.ExecutionKey, accepted.ModelMetadata.FinalExecutedProvider ?? "MicrosoftFoundry", CancellationToken.None,leaseToken);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (StorageSchemaIncompatibleException schemaEx)
        {
            if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
                await _ledger.RecordPersistenceFailureAsync(identity.ExecutionKey, schemaEx.Code, CancellationToken.None,leaseToken);
            throw;
        }
        catch (Exception ex)
        {
            ClinicalObservability.RecordPersistenceFailure();
            if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
                await _ledger.RecordPersistenceFailureAsync(identity.ExecutionKey, "PERSISTENCE_FAILED", CancellationToken.None,leaseToken);
            logger.LogError("Persistence failed for {ExtractionId}; error type {ErrorType}", extractionId, ex.GetType().Name);
            throw new PersistenceFailureException();
        }

        ClinicalObservability.RecordCompletedExtraction(
            accepted.ExecutionDurationMs,
            accepted.Medications.Count,
            accepted.Investigations.Count,
            accepted.ValidationSummary.Audit?.RemovedAttributesCount ?? 0,
            anyIncomplete,
            accepted.ValidationSummary.Audit?.CompletenessWarningsCount ?? 0);

        if (extractionOptions.Value.EnableSyntheticDiagnosticCapture && hostEnvironment?.IsDevelopment() == true
            && privacyDecision.AllowSyntheticIdentifiers)
        {
            TryWriteSyntheticDiagnosticCapture(accepted, capturedAzure, quarantine);
        }

        return accepted;
    }

    // Emits a development-only synthetic diagnostic bundle when explicitly authorized by both options and privacy policy.
    private void TryWriteSyntheticDiagnosticCapture(
        ClinicalExtractionResponse accepted,
        FoundryExtraction? azure,
        IReadOnlyList<QuarantineItemDto> quarantine)
    {
        try
        {
            string? outputDir = extractionOptions.Value.SyntheticDiagnosticOutputDirectory;
            if (string.IsNullOrWhiteSpace(outputDir))
                return;
            Directory.CreateDirectory(outputDir);
            string sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accepted.NoteText ?? "")));
            var capture = new
            {
                capturedAt = DateTimeOffset.UtcNow,
                governancePolicy = "SYNTHETIC_TEST_INPUT_ONLY",
                documentIdentifier = accepted.SourceFileName ?? accepted.CorrelationId,
                documentSha256 = sha256,
                reconstructedText = accepted.NoteText,
                preprocessedSections = accepted.Preprocessed.Sections,
                modelProvenance = accepted.ModelMetadata,
                rawStructuredModelResponse = azure?.RawStructuredContent,
                deserializedCandidate = azure?.Candidate,
                validationSummary = accepted.ValidationSummary,
                medications = accepted.Medications,
                investigations = accepted.Investigations,
                quarantineItems = quarantine,
                safetyAlerts = accepted.SafetyAlerts,
                finalPersistedJson = accepted
            };
            string filePath = Path.Combine(outputDir, $"diagnostic-trace-{accepted.ExtractionId}.json");
            File.WriteAllText(filePath, JsonSerializer.Serialize(capture, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        }
        catch
        {
            // Diagnostic capture never blocks extraction completion
        }
    }

    // Collects unresolved/low-confidence terminology items and fact-level validation quarantines for human review queues.
    private static List<QuarantineItemDto> Quarantine(ClinicalExtractionResponse result)
    {
        var list = new List<QuarantineItemDto>();
        var entities = result.Medications.Select(m => (Category: "MEDICATION", m.Name, m.Normalization, m.Evidence))
            .Concat(result.Investigations.Select(i => (Category: "INVESTIGATION", i.Name, i.Normalization, i.Evidence)));
        foreach (var e in entities.Where(e => e.Normalization.Status != "matched" || e.Normalization.Confidence < ClinicalTextRules.NormalizationReviewThreshold))
        {
            list.Add(new QuarantineItemDto(
                Guid.NewGuid().ToString("D"),
                result.ExtractionId,
                e.Category,
                e.Name,
                e.Name.Trim().ToLowerInvariant(),
                e.Normalization.Confidence,
                e.Normalization.Status == "uncertain" ? "uncertain_strength" : e.Category == "MEDICATION" ? "unmapped_rxnorm" : "unmapped_loinc",
                e.Evidence.Start,
                e.Evidence.End,
                ZeroLeakageValidator.Scrub(e.Evidence.Quote),
                "pending"));
        }

        if (result.ValidationSummary.Audit?.QuarantinedFacts is { Count: > 0 } facts)
        {
            foreach (var qf in facts)
            {
                list.Add(new QuarantineItemDto(
                    Guid.NewGuid().ToString("D"),
                    result.ExtractionId,
                    qf.EntityType.ToUpperInvariant(),
                    $"{qf.EntityType}[{qf.CandidateIndex}].{qf.Field}",
                    $"{qf.EntityType.ToLowerInvariant()}.{qf.Field.ToLowerInvariant()}",
                    0.0,
                    qf.RuleId,
                    qf.SourceStart,
                    qf.SourceEnd,
                    qf.Reason,
                    "pending"));
            }
        }

        return list;
    }
}
