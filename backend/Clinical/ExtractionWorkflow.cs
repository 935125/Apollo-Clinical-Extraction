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

public sealed class ExtractionWorkflow(
    IFoundryClinicalExtractor foundry,
    ILocalClinicalExtractor local,
    ClinicalResultValidator validator,
    IExtractionRepository repository,
    IOptions<FoundryOptions> options,
    IOptions<ExtractionOptions> extractionOptions,
    ILogger<ExtractionWorkflow> logger,
    FoundryCircuitBreaker circuit,
    SyntheticDataPrivacyPolicy privacyPolicy,
    IInferenceExecutionLedger? executionLedger = null,
    IHostEnvironment? hostEnvironment = null)
{
    private readonly IInferenceExecutionLedger _ledger = executionLedger ?? new InMemoryInferenceExecutionLedger();

    public async Task<ClinicalExtractionResponse> ExtractAndSaveAsync(
        string noteText,
        string correlationId,
        string inputType,
        string? sourceFileName,
        CancellationToken ct,
        Guid? durableExtractionId = null,
        ExtractionPrivacyContext? privacyContext = null,
        bool foundryOnly = false,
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

        string primaryProvider = foundryOnly ? "MicrosoftFoundry" : (extractionOptions.Value.Provider ?? "MicrosoftFoundry").Trim();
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

        if (durableExtractionId.HasValue)
        {
            var alreadyPersisted = await repository.GetExtractionAsync(extractionId, ct);
            if (alreadyPersisted != null)
            {
                ClinicalObservability.RecordDuplicateInferencePrevented();
                if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
                {
                    await _ledger.MarkCompletedAsync(identity.ExecutionKey, alreadyPersisted.ModelMetadata.FinalExecutedProvider ?? "MicrosoftFoundry", CancellationToken.None);
                }
                return alreadyPersisted;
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

        if (primaryProvider.Equals("LocalOnnx", StringComparison.OrdinalIgnoreCase))
        {
            if (ProviderRoutingPolicy.DirectLocalFault(extractionOptions.Value) is string localFault)
                throw new ClinicalExtractionException(localFault, 503, "Direct LocalOnnx requires an explicit authorized offline or isolated-test selection.");
            ClinicalObservability.RecordProviderInvocation("LocalOnnx", isFallback: false);
            accepted = await local.ExtractAsync(noteText, correlationId, privacyDecision.AllowSyntheticIdentifiers, ct);
            accepted = accepted with
            {
                ModelMetadata = accepted.ModelMetadata with
                {
                    RoutingMode = "explicit_offline",
                    PrimaryInvocationStatus = "not_attempted_offline",
                    FallbackTriggered = false,
                    ValidatorVersion = ClinicalResultValidator.ValidatorVersion,
                    ValidationMode = "LocalDeterministic",
                    ExecutionKey = identity.ExecutionKey,
                    RecoveredFromStagedResponse = false
                }
            };
        }
        else if (!primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
        {
            throw new ClinicalExtractionException(
                "EXTRACTION_PROVIDER_INVALID",
                500,
                "Configured Extraction:Provider is not supported. Use MicrosoftFoundry or LocalOnnx.");
        }
        else
        {
            if (extractionOptions.Value.DisableCloudInference)
            {
                ClinicalObservability.RecordKillSwitchBlock();
                var killFailure = new FoundryAttemptException(
                    "AZURE_UNAVAILABLE",
                    new("foundry", options.Value.TargetModel, options.Value.EffectiveDeployment, "blocked_kill_switch", "CLOUD_INFERENCE_DISABLED_BY_OPERATOR", 0, false, HttpAttempts: 0, CorrelationId: correlationId));
                if (foundryOnly || !options.Value.AllowLocalFallback || !string.Equals(extractionOptions.Value.FallbackProvider, "LocalOnnx", StringComparison.OrdinalIgnoreCase))
                    throw new ClinicalExtractionException("CLOUD_INFERENCE_DISABLED_BY_OPERATOR", 503, "Cloud inference is disabled by operator kill switch and local fallback is disabled.");
                bool allowKillFallbackSynthetic = privacyPolicy.Evaluate(privacyContext, "LocalOnnx").AllowSyntheticIdentifiers;
                accepted = await Fallback(noteText, correlationId, killFailure, allowKillFallbackSynthetic, identity.ExecutionKey, ct);
                goto FinalizeExtraction;
            }

            FoundryExtraction? azure = null;
            string? configurationFault = ProviderRoutingPolicy.ConfigurationFault(options.Value);
            if (configurationFault != null)
                throw ProviderRoutingPolicy.Reject(new(configurationFault, new("foundry", options.Value.TargetModel, options.Value.EffectiveDeployment, "blocked_configuration", configurationFault, 0, false, HttpAttempts: 0, CorrelationId: correlationId), true));

            int maxRepairRetries = Math.Clamp(options.Value.MaxEvidenceRepairRetries, 0, 2);
            int maxProviderCalls = Math.Max(1, Math.Clamp(extractionOptions.Value.MaxFoundryCallsPerJob, 1, 3) + maxRepairRetries);
            var leaseDuration = TimeSpan.FromSeconds(Math.Clamp(extractionOptions.Value.LedgerLeaseSeconds, 30, 600));

            var reservation = await _ledger.ReserveOrInspectAsync(identity, maxProviderCalls, leaseDuration, ct);
            switch (reservation.Decision)
            {
                case LedgerReservationDecision.AlreadyCompleted:
                    ClinicalObservability.RecordDuplicateInferencePrevented();
                    var completed = await repository.GetExtractionAsync(extractionId, ct);
                    if (completed != null)
                        return completed;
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
                        "MANUAL_RECONCILIATION_REQUIRED",
                        409,
                        "A prior provider request had an unknown completion outcome; automatic paid re-inference is blocked pending operator reconciliation.");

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
                        await _ledger.RecordPreInferenceOrTransientFailureAsync(identity.ExecutionKey, "AZURE_CIRCUIT_OPEN", outcomeUnknown: false, CancellationToken.None);
                        throw new FoundryAttemptException("AZURE_CIRCUIT_OPEN", new("foundry", options.Value.TargetModel, options.Value.EffectiveDeployment, "circuit_open", "AZURE_CIRCUIT_OPEN", 0, false, HttpAttempts: 0, CorrelationId: correlationId));
                    }

                    using var invocation = FoundryInvocationContext.Begin(correlationId);
                    await _ledger.MarkInferenceInFlightAsync(identity.ExecutionKey, ct);
                    ClinicalObservability.RecordProviderInvocation("MicrosoftFoundry", isFallback: false);
                    azure = await foundry.ExtractAsync(noteText, ct);
                    capturedAzure = azure;
                    await _ledger.RecordResponseReceivedAsync(identity.ExecutionKey, "MicrosoftFoundry", azure, CancellationToken.None);
                }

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
                        await _ledger.RecordValidationOutcomeAsync(identity.ExecutionKey, accepted: true, errorCode: null, CancellationToken.None);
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
                        await _ledger.MarkInferenceInFlightAsync(identity.ExecutionKey, ct);
                        azure = await foundry.RepairAsync(noteText, azure.RawStructuredContent!, rejection.Diagnostic, ct);
                        capturedAzure = azure;
                        await _ledger.RecordResponseReceivedAsync(identity.ExecutionKey, "MicrosoftFoundry", azure, CancellationToken.None);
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
                        foundryAttempts.Sum(a => a.PromptTokens ?? 0) is > 0 ? foundryAttempts.Sum(a => a.PromptTokens ?? 0) : azure.Attempt.PromptTokens,
                        foundryAttempts.Sum(a => a.CompletionTokens ?? 0) is > 0 ? foundryAttempts.Sum(a => a.CompletionTokens ?? 0) : azure.Attempt.CompletionTokens,
                        foundryAttempts.Sum(a => a.TotalTokens ?? 0) is > 0 ? foundryAttempts.Sum(a => a.TotalTokens ?? 0) : azure.Attempt.TotalTokens,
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
                await _ledger.RecordValidationOutcomeAsync(identity.ExecutionKey, accepted: false, errorCode: "AZURE_INVALID_EVIDENCE", CancellationToken.None);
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
                    CancellationToken.None);

                if (ProviderRoutingPolicy.IsTransient(failure.Reason) && failure.Reason != "AZURE_CIRCUIT_OPEN")
                    circuit.TransientFailure(options.Value);
                else if (failure.Reason != "AZURE_CIRCUIT_OPEN")
                    circuit.Success();

                if (foundryOnly) throw ProviderRoutingPolicy.Reject(failure);
                bool allowFallbackSynthetic = privacyPolicy.Evaluate(privacyContext, "LocalOnnx").AllowSyntheticIdentifiers;
                accepted = await Fallback(noteText, correlationId, failure, allowFallbackSynthetic, identity.ExecutionKey, ct);
            }
            catch (ClinicalExtractionException) { circuit.Success(); throw; }
            catch (OperationCanceledException) { circuit.Success(); throw; }
        }

        FinalizeExtraction:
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
                FinalExecutedProvider = accepted.ModelMetadata.Provider == "foundry" ? "MicrosoftFoundry" : "LocalOnnx",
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
                await _ledger.MarkCompletedAsync(identity.ExecutionKey, accepted.ModelMetadata.FinalExecutedProvider ?? "MicrosoftFoundry", CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (StorageSchemaIncompatibleException schemaEx)
        {
            if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
                await _ledger.RecordPersistenceFailureAsync(identity.ExecutionKey, schemaEx.Code, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            ClinicalObservability.RecordPersistenceFailure();
            if (primaryProvider.Equals("MicrosoftFoundry", StringComparison.OrdinalIgnoreCase))
                await _ledger.RecordPersistenceFailureAsync(identity.ExecutionKey, "PERSISTENCE_FAILED", CancellationToken.None);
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

        if (extractionOptions.Value.EnableSyntheticDiagnosticCapture && (hostEnvironment == null || hostEnvironment.IsDevelopment()))
        {
            TryWriteSyntheticDiagnosticCapture(accepted, capturedAzure, quarantine);
        }

        return accepted;
    }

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
            string filePath = Path.Combine(outputDir, $"diagnostic-trace-{accepted.CorrelationId}-{accepted.ExtractionId}.json");
            File.WriteAllText(filePath, JsonSerializer.Serialize(capture, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        }
        catch
        {
            // Diagnostic capture never blocks extraction completion
        }
    }

    private async Task<ClinicalExtractionResponse> Fallback(
        string source,
        string correlationId,
        FoundryAttemptException failure,
        bool allowVerifiedSyntheticIdentifiers,
        string executionKey,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ClinicalObservability.RecordInferenceFailure();
        if (!ProviderRoutingPolicy.AllowsFallback(failure, options.Value, extractionOptions.Value))
            throw ProviderRoutingPolicy.Reject(failure);
        if (extractionOptions.Value.BlockHighRiskLocalFallback &&
            ClinicalCompletenessEvaluator.ClassifyDocumentComplexity(source) == "high_risk_oncology_chemotherapy")
        {
            throw new ClinicalExtractionException(
                "HIGH_RISK_FALLBACK_BLOCKED",
                422,
                "LocalOnnx fallback is blocked by clinical safety policy for high-risk oncology chemotherapy regimens; manual clinician review is required.");
        }
        logger.LogWarning("Eligible Foundry failure; executing verified fallback: {Reason}", failure.Reason);

        try
        {
            ClinicalObservability.RecordProviderInvocation("LocalOnnx", isFallback: true);
            var result = await local.ExtractAsync(source, correlationId, allowVerifiedSyntheticIdentifiers, ct);
            if (result.ValidationSummary.HasErrors)
                throw new ClinicalExtractionException("ONNX_VALIDATION_REJECTED", 422, "Fallback output requires clinical review and was not accepted.");
            string schemaStatus = failure.Reason == "AZURE_UNUSABLE_JSON" ? "failed" : failure.Reason == "AZURE_TRUNCATED" ? "incomplete" : "not_applicable";
            return result with
            {
                ModelMetadata = result.ModelMetadata with
                {
                    FallbackReason = failure.Reason,
                    FallbackTriggered = true,
                    RoutingMode = "fallback",
                    PrimaryInvocationStatus = failure.Attempt.Outcome,
                    SchemaValidationStatus = schemaStatus,
                    ValidatorVersion = ClinicalResultValidator.ValidatorVersion,
                    ValidationMode = "LocalDeterministicFallback",
                    ExecutionKey = executionKey,
                    RecoveredFromStagedResponse = false,
                    Attempts = [failure.Attempt, .. result.ModelMetadata.Attempts ?? []]
                }
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError("Local extractor unavailable; error type {ErrorType}", ex.GetType().Name);
            throw new ClinicalExtractionException("EXTRACTION_UNAVAILABLE", 503, "Neither clinical extractor could produce an accepted result.")
            { Routing = new("MicrosoftFoundry", [failure.Attempt, new("onnx", "bc5cdr_int8", null, "rejected", ex is ClinicalExtractionException localFailure ? localFailure.Code : "ONNX_UNAVAILABLE", 0, false, CorrelationId: correlationId)], true, failure.Reason, "failed_requires_review") };
        }
    }

    private static List<QuarantineItemDto> Quarantine(ClinicalExtractionResponse result)
    {
        var list = new List<QuarantineItemDto>();
        var entities = result.Medications.Select(m => (Category: "MEDICATION", m.Name, m.Normalization, m.Evidence))
            .Concat(result.Investigations.Select(i => (Category: "INVESTIGATION", i.Name, i.Normalization, i.Evidence)));
        foreach (var e in entities.Where(e => e.Normalization.Status != "matched" || e.Normalization.Confidence < SlidingWindowOnnxEngine.FailClosedConfidenceThreshold))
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
