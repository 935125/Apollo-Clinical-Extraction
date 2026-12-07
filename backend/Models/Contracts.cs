// ============================================================================
// Contracts.cs — Shared API, Persistence, Review, Quarantine & Event DTOs
//
// Central record definitions for the Apollo Clinical Extraction Platform:
// extraction requests/responses, source-grounded evidence spans, validation
// audit summaries and clinical fact graphs, five-category recommendations,
// clinician entity-level review records, legacy Bento/NER projections,
// PII/PHI error envelopes, active-learning OOV quarantine, and semantic search.
// ============================================================================
using System.Text.Json.Serialization;

namespace Apollo.Backend.Models;

// ============================================================================
// Platform & Review UI Contracts (cx-review-ui & platform-api.v1.yaml)
// ============================================================================

// Primary clinical extraction input/output models, evidence spans, and terminology normalization DTOs.
public record ClinicalExtractionRequest(
    [property: JsonPropertyName("noteText")] string NoteText,
    [property: JsonPropertyName("patientId")] string? PatientId = null,
    [property: JsonPropertyName("encounterId")] string? EncounterId = null,
    [property: JsonPropertyName("options")] Dictionary<string, object?>? Options = null
);

public record EvidenceDto(
    [property: JsonPropertyName("quote")] string Quote,
    [property: JsonPropertyName("verified")] bool Verified,
    [property: JsonPropertyName("start")] int? Start,
    [property: JsonPropertyName("end")] int? End
);

public record FindingDto(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("field")] string? Field,
    [property: JsonPropertyName("message")] string Message
);

public record NormalizationDto(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("matchedCode")] string? MatchedCode,
    [property: JsonPropertyName("displayName")] string? DisplayName,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("semanticStatus")] string? SemanticStatus = null,
    [property: JsonPropertyName("candidateCode")] string? CandidateCode = null,
    [property: JsonPropertyName("terminologySource")] string? TerminologySource = null,
    [property: JsonPropertyName("terminologyVersion")] string? TerminologyVersion = null,
    [property: JsonPropertyName("mappingNote")] string? MappingNote = null,
    [property: JsonPropertyName("matchType")] string? MatchType = null
);

public record AttributeEvidenceDto(string Field, string Value, EvidenceDto Evidence);

public record MedicationAdministrationComponentDto(
    [property: JsonPropertyName("componentIndex")] int ComponentIndex,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("dose")] string Dose,
    [property: JsonPropertyName("doseUnit")] string? DoseUnit,
    [property: JsonPropertyName("route")] string? Route,
    [property: JsonPropertyName("frequency")] string? Frequency,
    [property: JsonPropertyName("duration")] string? Duration,
    [property: JsonPropertyName("evidence")] EvidenceDto Evidence
);

public record ClinicalRelationshipLinkDto(
    [property: JsonPropertyName("relationType")] string RelationType,
    [property: JsonPropertyName("sourceNodeId")] string SourceNodeId,
    [property: JsonPropertyName("targetFieldOrNode")] string TargetFieldOrNode,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("evidence")] EvidenceDto? Evidence,
    [property: JsonPropertyName("status")] string Status = "verified"
);

/// <summary>Additive, source-grounded local details; legacy assertionStatus retains its existing meaning.</summary>
public record ClinicalEntityContextDto(
    string Assertion, string Temporality, string Section, int SourceStart, int SourceEnd,
    string DetectionMethod, double? RawNerScore, string MentionStatus,
    List<AttributeEvidenceDto> Attributes,
    string? Administration = null, string? StartTiming = null, string? StopTiming = null,
    string? PrnIndication = null, string? AdministrationSchedule = null,
    List<MedicationAdministrationComponentDto>? AdministrationComponents = null,
    List<ClinicalRelationshipLinkDto>? RelationshipLinks = null,
    string? GranularAssertionClass = null, string? DoseCategory = null,
    string? VerificationOutcome = null, string? ResultUnit = null, string? RelevantDate = null);

public record EntityProvenanceDto(
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("ruleModified")] bool RuleModified = false,
    [property: JsonPropertyName("modifications")] List<string>? Modifications = null,
    [property: JsonPropertyName("uncertaintyReason")] string? UncertaintyReason = null,
    [property: JsonPropertyName("quarantined")] bool Quarantined = false,
    [property: JsonPropertyName("triggeredAlertIds")] List<string>? TriggeredAlertIds = null,
    [property: JsonPropertyName("clinicalContext")] ClinicalEntityContextDto? ClinicalContext = null
);

// Primary extracted medication and investigation DTOs with provenance, quality flags, and normalization.
public record ExtractedMedicationDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("strength")] string? Strength,
    [property: JsonPropertyName("dose")] string? Dose,
    [property: JsonPropertyName("route")] string? Route,
    [property: JsonPropertyName("frequency")] string? Frequency,
    [property: JsonPropertyName("duration")] string? Duration,
    [property: JsonPropertyName("formulation")] string? Formulation,
    [property: JsonPropertyName("instructions")] string? Instructions,
    [property: JsonPropertyName("assertionStatus")] string AssertionStatus,
    [property: JsonPropertyName("evidence")] EvidenceDto Evidence,
    [property: JsonPropertyName("qualityFlags")] List<string> QualityFlags,
    [property: JsonPropertyName("findings")] List<FindingDto> Findings,
    [property: JsonPropertyName("normalization")] NormalizationDto Normalization,
    [property: JsonPropertyName("doseUnit")] string? DoseUnit = null,
    [property: JsonPropertyName("action")] string? Action = null,
    [property: JsonPropertyName("origin")] string Origin = "LLM_EXTRACTED",
    [property: JsonPropertyName("provenance")] EntityProvenanceDto? Provenance = null
);

public record ExtractedInvestigationDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("timing")] string? Timing,
    [property: JsonPropertyName("specimen")] string? Specimen,
    [property: JsonPropertyName("assertionStatus")] string AssertionStatus,
    [property: JsonPropertyName("evidence")] EvidenceDto Evidence,
    [property: JsonPropertyName("qualityFlags")] List<string> QualityFlags,
    [property: JsonPropertyName("findings")] List<FindingDto> Findings,
    [property: JsonPropertyName("normalization")] NormalizationDto Normalization,
    [property: JsonPropertyName("matchedCode")] string? MatchedCode = null,
    [property: JsonPropertyName("displayName")] string? DisplayName = null,
    [property: JsonPropertyName("status")] string Status = "preliminary",
    [property: JsonPropertyName("clinicalCategory")] string? ClinicalCategory = null,
    [property: JsonPropertyName("method")] string? Method = null,
    [property: JsonPropertyName("resultValue")] string? ResultValue = null,
    [property: JsonPropertyName("origin")] string Origin = "LLM_EXTRACTED",
    [property: JsonPropertyName("provenance")] EntityProvenanceDto? Provenance = null
)
{
    // A recommendation list does not prove that an electronic order was placed.
    [JsonPropertyName("orderIntent")]
    public string OrderIntent
    {
        get
        {
            if (AssertionStatus != "new_order") return AssertionStatus;
            int at = Evidence.Quote.IndexOf(Name, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return "recommended";
            string scope = Apollo.Backend.Clinical.ClinicalScope.Around(Evidence.Quote, at, at + Name.Length);
            bool Has(string pattern) => System.Text.RegularExpressions.Regex.IsMatch(scope, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return Has(@"\b(?:order|ordered|request|requested|repeat)\b") ? "new_order"
                : Has(@"\bscheduled\b") ? "scheduled" : Has(@"\bplan\w*\b") ? "planned" : "recommended";
        }
    }
}

public record SectionSpanDto(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("heading")] string Heading,
    [property: JsonPropertyName("start")] int Start,
    [property: JsonPropertyName("end")] int End
);

public record PreprocessedDto(
    [property: JsonPropertyName("charLength")] int CharLength,
    [property: JsonPropertyName("sections")] List<SectionSpanDto> Sections
);

// Execution metadata, provider routing provenance, and external hospital source-binding identity.
public record ModelMetadataDto(
    [property: JsonPropertyName("adapterType")] string AdapterType,
    [property: JsonPropertyName("modelDeployment")] string ModelDeployment,
    [property: JsonPropertyName("promptVersion")] string PromptVersion,
    [property: JsonPropertyName("promptTokens")] int? PromptTokens = null,
    [property: JsonPropertyName("completionTokens")] int? CompletionTokens = null,
    [property: JsonPropertyName("totalTokens")] int? TotalTokens = null,
    [property: JsonPropertyName("estimatedCostUsd")] double? EstimatedCostUsd = null,
    [property: JsonPropertyName("provider")] string? Provider = null,
    [property: JsonPropertyName("model")] string? Model = null,
    [property: JsonPropertyName("azureDeployment")] string? AzureDeployment = null,
    [property: JsonPropertyName("fallbackReason")] string? FallbackReason = null,
    [property: JsonPropertyName("inferenceExecuted")] bool? InferenceExecuted = null,
    [property: JsonPropertyName("attempts")] List<ProviderAttemptDto>? Attempts = null,
    [property: JsonPropertyName("schemaValidationStatus")] string? SchemaValidationStatus = null,
    [property: JsonPropertyName("modelSha256")] string? ModelSha256 = null,
    [property: JsonPropertyName("tokenizerSha256")] string? TokenizerSha256 = null,
    [property: JsonPropertyName("executionMode")] string? ExecutionMode = null,
    [property: JsonPropertyName("reviewCandidates")] List<SourceReviewCandidateDto>? ReviewCandidates = null,
    [property: JsonPropertyName("requestedPrimaryProvider")] string? RequestedPrimaryProvider = null,
    [property: JsonPropertyName("finalExecutedProvider")] string? FinalExecutedProvider = null,
    [property: JsonPropertyName("routingMode")] string? RoutingMode = null,
    [property: JsonPropertyName("primaryInvocationStatus")] string? PrimaryInvocationStatus = null,
    [property: JsonPropertyName("fallbackTriggered")] bool? FallbackTriggered = null,
    [property: JsonPropertyName("extractionStatus")] string? ExtractionStatus = null,
    [property: JsonPropertyName("validationResult")] string? ValidationResult = null,
    [property: JsonPropertyName("localPipelineVersion")] string? LocalPipelineVersion = null,
    [property: JsonPropertyName("recognitionCatalogVersion")] string? RecognitionCatalogVersion = null,
    [property: JsonPropertyName("validatorVersion")] string? ValidatorVersion = null,
    [property: JsonPropertyName("validationMode")] string? ValidationMode = null,
    [property: JsonPropertyName("executionKey")] string? ExecutionKey = null,
    [property: JsonPropertyName("recoveredFromStagedResponse")] bool? RecoveredFromStagedResponse = null,
    [property: JsonPropertyName("clinicalApprovalStatus")] string? ClinicalApprovalStatus = "machine_validated_unapproved",
    [property: JsonPropertyName("documentComplexityClass")] string? DocumentComplexityClass = null,
    [property: JsonPropertyName("sourceIdentity")] ClinicalSourceIdentityDto? SourceIdentity = null,
    [property: JsonPropertyName("reusedPersistedResult")] bool? ReusedPersistedResult = null
);

public record ClinicalSourceIdentityDto(string Uhid, string OpNumber, string OpNoteId, string SourceHash, string SourceVersion,
    string? SourceSystem = null, string? SourceUpdatedAt = null);

public record ProviderAttemptDto(
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("model")] string? Model,
    [property: JsonPropertyName("deployment")] string? Deployment,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("durationMs")] double DurationMs,
    [property: JsonPropertyName("inferenceExecuted")] bool InferenceExecuted,
    [property: JsonPropertyName("promptTokens")] int? PromptTokens = null,
    [property: JsonPropertyName("completionTokens")] int? CompletionTokens = null,
    [property: JsonPropertyName("totalTokens")] int? TotalTokens = null,
    [property: JsonPropertyName("onnxWindows")] int? OnnxWindows = null,
    [property: JsonPropertyName("inferenceDurationMs")] double? InferenceDurationMs = null,
    [property: JsonPropertyName("modelMedicationMentions")] int? ModelMedicationMentions = null,
    [property: JsonPropertyName("ruleMedicationMentions")] int? RuleMedicationMentions = null,
    [property: JsonPropertyName("ruleInvestigationMentions")] int? RuleInvestigationMentions = null,
    [property: JsonPropertyName("httpAttempts")] int? HttpAttempts = null,
    [property: JsonPropertyName("correlationId")] string? CorrelationId = null
);

// Multi-dimensional validation audit, completeness diagnostics, and structured clinical fact graph DTOs.
public record ValidationDimensionDto(
    [property: JsonPropertyName("dimension")] string Dimension,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("evaluatedCount")] int EvaluatedCount,
    [property: JsonPropertyName("passedCount")] int PassedCount,
    [property: JsonPropertyName("warningCount")] int WarningCount,
    [property: JsonPropertyName("errorCount")] int ErrorCount,
    [property: JsonPropertyName("summary")] string Summary
);

public record QuarantinedFactRecordDto(
    [property: JsonPropertyName("entityType")] string EntityType,
    [property: JsonPropertyName("candidateIndex")] int CandidateIndex,
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("ruleId")] string RuleId,
    [property: JsonPropertyName("disposition")] string Disposition,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("sourceStart")] int? SourceStart = null,
    [property: JsonPropertyName("sourceEnd")] int? SourceEnd = null
);

public record CompletenessItemClassificationDto(
    [property: JsonPropertyName("entityType")] string EntityType,
    [property: JsonPropertyName("entityName")] string EntityName,
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("classification")] string Classification,
    [property: JsonPropertyName("detail")] string Detail
);

public record SecondaryCandidateCoverageDto(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("mention")] string Mention,
    [property: JsonPropertyName("section")] string Section,
    [property: JsonPropertyName("startChar")] int StartChar,
    [property: JsonPropertyName("endChar")] int EndChar,
    [property: JsonPropertyName("disagreementType")] string DisagreementType,
    [property: JsonPropertyName("resolution")] string Resolution
);

public record ClinicalCompletenessReportDto(
    [property: JsonPropertyName("completenessStatus")] string CompletenessStatus,
    [property: JsonPropertyName("documentComplexityClass")] string DocumentComplexityClass,
    [property: JsonPropertyName("inputTruncated")] bool InputTruncated,
    [property: JsonPropertyName("sectionsDetectedCount")] int SectionsDetectedCount,
    [property: JsonPropertyName("sectionsWithEntitiesCount")] int SectionsWithEntitiesCount,
    [property: JsonPropertyName("sectionsProcessed")] List<string> SectionsProcessed,
    [property: JsonPropertyName("secondaryMedicationCandidatesCount")] int SecondaryMedicationCandidatesCount,
    [property: JsonPropertyName("secondaryInvestigationCandidatesCount")] int SecondaryInvestigationCandidatesCount,
    [property: JsonPropertyName("confirmedOmissionsCount")] int ConfirmedOmissionsCount,
    [property: JsonPropertyName("crossSectionConflictsCount")] int CrossSectionConflictsCount,
    [property: JsonPropertyName("secondaryDisagreements")] List<SecondaryCandidateCoverageDto> SecondaryDisagreements,
    [property: JsonPropertyName("slotClassifications")] List<CompletenessItemClassificationDto> SlotClassifications
);

public record MedicationFactNodeDto(
    [property: JsonPropertyName("nodeId")] string NodeId,
    [property: JsonPropertyName("mention")] string Mention,
    [property: JsonPropertyName("normalizedIngredient")] string? NormalizedIngredient,
    [property: JsonPropertyName("documentedBrand")] string? DocumentedBrand,
    [property: JsonPropertyName("section")] string Section,
    [property: JsonPropertyName("assertionClass")] string AssertionClass,
    [property: JsonPropertyName("temporalStatus")] string TemporalStatus,
    [property: JsonPropertyName("doseCategory")] string DoseCategory,
    [property: JsonPropertyName("strength")] string? Strength,
    [property: JsonPropertyName("dose")] string? Dose,
    [property: JsonPropertyName("doseUnit")] string? DoseUnit,
    [property: JsonPropertyName("route")] string? Route,
    [property: JsonPropertyName("frequency")] string? Frequency,
    [property: JsonPropertyName("duration")] string? Duration,
    [property: JsonPropertyName("conditionality")] string? Conditionality,
    [property: JsonPropertyName("relatedClinicalEvent")] string? RelatedClinicalEvent,
    [property: JsonPropertyName("verificationOutcome")] string VerificationOutcome,
    [property: JsonPropertyName("normalizationStatus")] string NormalizationStatus,
    [property: JsonPropertyName("completenessStatus")] string CompletenessStatus,
    [property: JsonPropertyName("evidence")] EvidenceDto Evidence,
    [property: JsonPropertyName("administrationComponents")] List<MedicationAdministrationComponentDto> AdministrationComponents,
    [property: JsonPropertyName("relationships")] List<ClinicalRelationshipLinkDto> Relationships
);

public record InvestigationFactNodeDto(
    [property: JsonPropertyName("nodeId")] string NodeId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("specimen")] string? Specimen,
    [property: JsonPropertyName("method")] string? Method,
    [property: JsonPropertyName("intentClass")] string IntentClass,
    [property: JsonPropertyName("temporalStatus")] string TemporalStatus,
    [property: JsonPropertyName("conditionality")] string? Conditionality,
    [property: JsonPropertyName("resultStatus")] string ResultStatus,
    [property: JsonPropertyName("resultValue")] string? ResultValue,
    [property: JsonPropertyName("resultUnit")] string? ResultUnit,
    [property: JsonPropertyName("relevantDate")] string? RelevantDate,
    [property: JsonPropertyName("verificationOutcome")] string VerificationOutcome,
    [property: JsonPropertyName("normalizationStatus")] string NormalizationStatus,
    [property: JsonPropertyName("evidence")] EvidenceDto Evidence
);

public record ClinicalFactGraphDto(
    [property: JsonPropertyName("graphVersion")] string GraphVersion,
    [property: JsonPropertyName("medicationFacts")] List<MedicationFactNodeDto> MedicationFacts,
    [property: JsonPropertyName("investigationFacts")] List<InvestigationFactNodeDto> InvestigationFacts,
    [property: JsonPropertyName("crossEntityLinks")] List<ClinicalRelationshipLinkDto> CrossEntityLinks
);

public record ValidationAuditSummaryDto(
    [property: JsonPropertyName("validatorVersion")] string ValidatorVersion,
    [property: JsonPropertyName("validationMode")] string ValidationMode,
    [property: JsonPropertyName("strictValidationPassed")] bool StrictValidationPassed,
    [property: JsonPropertyName("detectedCandidates")] int DetectedCandidates,
    [property: JsonPropertyName("acceptedEntities")] int AcceptedEntities,
    [property: JsonPropertyName("partiallyAcceptedEntities")] int PartiallyAcceptedEntities,
    [property: JsonPropertyName("ruleCorrectedEntities")] int RuleCorrectedEntities,
    [property: JsonPropertyName("removedAttributesCount")] int RemovedAttributesCount,
    [property: JsonPropertyName("quarantinedEntitiesCount")] int QuarantinedEntitiesCount,
    [property: JsonPropertyName("rejectedEntitiesCount")] int RejectedEntitiesCount,
    [property: JsonPropertyName("unresolvedTerminologyCount")] int UnresolvedTerminologyCount,
    [property: JsonPropertyName("completenessWarningsCount")] int CompletenessWarningsCount,
    [property: JsonPropertyName("quarantinedFacts")] List<QuarantinedFactRecordDto> QuarantinedFacts,
    [property: JsonPropertyName("completeness")] ClinicalCompletenessReportDto? Completeness = null,
    [property: JsonPropertyName("factGraph")] ClinicalFactGraphDto? FactGraph = null
);

public record ValidationSummaryDto(
    [property: JsonPropertyName("hasErrors")] bool HasErrors,
    [property: JsonPropertyName("errorCount")] int ErrorCount,
    [property: JsonPropertyName("warningCount")] int WarningCount,
    [property: JsonPropertyName("dimensions")] List<ValidationDimensionDto>? Dimensions = null,
    [property: JsonPropertyName("audit")] ValidationAuditSummaryDto? Audit = null
);

public record ClinicalSafetyAlertDto(
    [property: JsonPropertyName("alertId")] string AlertId,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("involvedEntities")] List<string> InvolvedEntities,
    [property: JsonPropertyName("recommendation")] string Recommendation,
    [property: JsonPropertyName("alertType")] string AlertType = "DERIVED_CLINICAL_INFERENCE",
    [property: JsonPropertyName("temporality")] string Temporality = "CURRENT_ACTIVE",
    [property: JsonPropertyName("thresholdCriterion")] string? ThresholdCriterion = null,
    [property: JsonPropertyName("observedFact")] string? ObservedFact = null,
    [property: JsonPropertyName("evidenceQuote")] string? EvidenceQuote = null,
    [property: JsonPropertyName("startChar")] int? StartChar = null,
    [property: JsonPropertyName("endChar")] int? EndChar = null
);

// Top-level clinical extraction response envelope and five-category recommendation coverage records.
public record ClinicalExtractionResponse(
    [property: JsonPropertyName("schemaVersion")] string SchemaVersion,
    [property: JsonPropertyName("extractionId")] string ExtractionId,
    [property: JsonPropertyName("correlationId")] string CorrelationId,
    [property: JsonPropertyName("extractedAt")] string ExtractedAt,
    [property: JsonPropertyName("executionDurationMs")] double ExecutionDurationMs,
    [property: JsonPropertyName("modelMetadata")] ModelMetadataDto ModelMetadata,
    [property: JsonPropertyName("preprocessed")] PreprocessedDto Preprocessed,
    [property: JsonPropertyName("medications")] List<ExtractedMedicationDto> Medications,
    [property: JsonPropertyName("investigations")] List<ExtractedInvestigationDto> Investigations,
    [property: JsonPropertyName("validationSummary")] ValidationSummaryDto ValidationSummary,
    [property: JsonPropertyName("safetyAlerts")] List<ClinicalSafetyAlertDto>? SafetyAlerts = null,
    [property: JsonPropertyName("embedding")] float[]? Embedding = null,
    [property: JsonPropertyName("noteText")] string? NoteText = null,
    [property: JsonPropertyName("inputType")] string InputType = "text",
    [property: JsonPropertyName("sourceFileName")] string? SourceFileName = null,
    [property: JsonPropertyName("saved")] bool Saved = false,
    [property: JsonPropertyName("entityReviews")] List<EntityReviewRecordDto>? EntityReviews = null,
    [property: JsonPropertyName("followUps")] List<FollowUpRecommendationDto>? FollowUps = null,
    [property: JsonPropertyName("careAdvice")] List<CareAdviceRecommendationDto>? CareAdvice = null,
    [property: JsonPropertyName("otherRecommendations")] List<OtherRecommendationDto>? OtherRecommendations = null,
    [property: JsonPropertyName("recommendationCoverage")] RecommendationCoverageDto? RecommendationCoverage = null
);

public record FollowUpRecommendationDto(string Instruction, string? Timing, string? Reason, List<string> DocumentsToBring,
    string? Specialty, bool Conditional, string? Condition, EvidenceDto Evidence, string VerificationStatus,
    string AssertionStatus, List<string> ReviewReasons, List<EvidenceDto> AdditionalEvidence);
public record CareAdviceRecommendationDto(string Category, string Instruction, string? Frequency, string? Duration,
    string? Goal, string? Condition, EvidenceDto Evidence, string VerificationStatus, string AssertionStatus,
    List<string> ReviewReasons, List<EvidenceDto> AdditionalEvidence);
public record OtherRecommendationDto(string Instruction, string Subcategory, string? Timing, string? Condition,
    EvidenceDto Evidence, string VerificationStatus, string AssertionStatus, List<string> ReviewReasons, List<EvidenceDto> AdditionalEvidence);
public record RecommendationCoverageItemDto(EvidenceDto Evidence, string? Category, string Disposition, string? Reason);
public record RecommendationRejectionDto(string Category, string Rule, EvidenceDto? Evidence, string VerificationStatus = "Rejected");
public record RecommendationCoverageDto(string Version, int DetectedActions, int RepresentedActions,
    int RequiresReviewCount, bool Complete, List<RecommendationCoverageItemDto> Items,
    List<RecommendationRejectionDto> RejectedCandidates);
public record RecommendationBundleDto(List<FollowUpRecommendationDto> FollowUps,
    List<CareAdviceRecommendationDto> CareAdvice, List<OtherRecommendationDto> OtherRecommendations);

// ============================================================================
// Entity-Level Clinical Review & Audit Trail Contracts (Stage 5)
// ============================================================================

public record EntityReviewSubmissionRequest(
    [property: JsonPropertyName("entityType")] string EntityType,
    [property: JsonPropertyName("entityIndex")] int EntityIndex,
    [property: JsonPropertyName("reviewStatus")] string ReviewStatus,
    [property: JsonPropertyName("correctedEntity")] Dictionary<string, object?>? CorrectedEntity = null,
    [property: JsonPropertyName("reviewComment")] string? ReviewComment = null,
    [property: JsonPropertyName("expectedVersion")] int? ExpectedVersion = null
);

public record EntityReviewRecordDto(
    [property: JsonPropertyName("reviewId")] string ReviewId,
    [property: JsonPropertyName("extractionId")] string ExtractionId,
    [property: JsonPropertyName("entityType")] string EntityType,
    [property: JsonPropertyName("entityIndex")] int EntityIndex,
    [property: JsonPropertyName("reviewStatus")] string ReviewStatus,
    [property: JsonPropertyName("originalEntity")] Dictionary<string, object?> OriginalEntity,
    [property: JsonPropertyName("correctedEntity")] Dictionary<string, object?>? CorrectedEntity,
    [property: JsonPropertyName("originalEvidence")] EvidenceDto OriginalEvidence,
    [property: JsonPropertyName("reviewAction")] string ReviewAction,
    [property: JsonPropertyName("reviewerIdentity")] string ReviewerIdentity,
    [property: JsonPropertyName("authMode")] string AuthMode,
    [property: JsonPropertyName("reviewComment")] string? ReviewComment,
    [property: JsonPropertyName("reviewedAt")] string ReviewedAt,
    [property: JsonPropertyName("versionNumber")] int VersionNumber
);

// ============================================================================
// Apollo Bento Studio REST Contracts (/v1/ner/predict)
// ============================================================================

public record ClinicalNERRequest(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("apply_assertion")] bool ApplyAssertion = true,
    [property: JsonPropertyName("enable_grounding")] bool EnableGrounding = true,
    [property: JsonPropertyName("include_fhir")] bool IncludeFhir = true,
    [property: JsonPropertyName("include_text")] bool IncludeText = true
);

public record ClinicalEntityResponse(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("start_char")] int StartChar,
    [property: JsonPropertyName("end_char")] int EndChar,
    [property: JsonPropertyName("confidence")] double? Confidence,
    [property: JsonPropertyName("assertion")] string Assertion = "PRESENT",
    [property: JsonPropertyName("certainty")] string? Certainty = null,
    [property: JsonPropertyName("temporality")] string? Temporality = null,
    [property: JsonPropertyName("experiencer")] string? Experiencer = null,
    [property: JsonPropertyName("section")] string? Section = null,
    [property: JsonPropertyName("concept_code")] string? ConceptCode = null,
    [property: JsonPropertyName("canonical_name")] string? CanonicalName = null
);

public record StructuredMedicationResponse(
    [property: JsonPropertyName("drug")] string Drug,
    [property: JsonPropertyName("drug_span")] List<int> DrugSpan,
    [property: JsonPropertyName("dosage")] string? Dosage = null,
    [property: JsonPropertyName("dose")] string? Dose = null,
    [property: JsonPropertyName("frequency")] string? Frequency = null,
    [property: JsonPropertyName("route")] string? Route = null,
    [property: JsonPropertyName("duration")] string? Duration = null,
    [property: JsonPropertyName("certainty")] string? Certainty = null,
    [property: JsonPropertyName("experiencer")] string? Experiencer = null,
    [property: JsonPropertyName("concept_code")] string? ConceptCode = null,
    [property: JsonPropertyName("attribute_spans")] Dictionary<string, List<int>>? AttributeSpans = null
)
{
    [JsonIgnore]
    public string Medication => Drug;
}

public record ClinicalNERResponse(
    [property: JsonPropertyName("entities")] List<ClinicalEntityResponse> Entities,
    [property: JsonPropertyName("structured_medications")] List<StructuredMedicationResponse> StructuredMedications,
    [property: JsonPropertyName("micro_card")] string? MicroCard,
    [property: JsonPropertyName("fhir_bundle")] Dictionary<string, object?>? FhirBundle,
    [property: JsonPropertyName("latency_ms")] double LatencyMs,
    [property: JsonPropertyName("model_version")] string? ModelVersion = null,
    [property: JsonPropertyName("text")] string? Text = null
);

// ============================================================================
// PII & Privacy Models
// ============================================================================

public record FlaggedPiiItem(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("matched")] string Matched,
    [property: JsonPropertyName("count")] int Count
);

public record PiiErrorResponse(
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("flagged")] List<FlaggedPiiItem> Flagged,
    [property: JsonPropertyName("error_code")] string ErrorCode = "PII_LEAKAGE_DETECTED"
);

// ============================================================================
// Background Job & Asynchronous Outbox Event Models
// ============================================================================

public record NoteVersionCommittedEvent(
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("schemaVersion")] string SchemaVersion,
    [property: JsonPropertyName("occurredAt")] string OccurredAt,
    [property: JsonPropertyName("correlationId")] string CorrelationId,
    [property: JsonPropertyName("sourceSystem")] string SourceSystem,
    [property: JsonPropertyName("patientId")] string PatientId,
    [property: JsonPropertyName("encounterId")] string EncounterId,
    [property: JsonPropertyName("noteId")] string NoteId,
    [property: JsonPropertyName("noteVersion")] int NoteVersion,
    [property: JsonPropertyName("contentSha256")] string ContentSha256,
    [property: JsonPropertyName("charLength")] int CharLength,
    [property: JsonPropertyName("noteType")] string NoteType,
    [property: JsonPropertyName("facilityId")] string FacilityId,
    [property: JsonPropertyName("committedAt")] string CommittedAt,
    [property: JsonPropertyName("trigger")] string Trigger = "realtime"
);

// ============================================================================
// Active Learning & OOV Quarantine Contracts
// ============================================================================

public record QuarantineItemDto(
    [property: JsonPropertyName("quarantineId")] string QuarantineId,
    [property: JsonPropertyName("extractionId")] string? ExtractionId,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("mention")] string Mention,
    [property: JsonPropertyName("normalizedMention")] string NormalizedMention,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("startChar")] int? StartChar,
    [property: JsonPropertyName("endChar")] int? EndChar,
    [property: JsonPropertyName("scrubbedContext")] string ScrubbedContext,
    [property: JsonPropertyName("reviewStatus")] string ReviewStatus,
    [property: JsonPropertyName("mappedCode")] string? MappedCode = null,
    [property: JsonPropertyName("mappedDisplay")] string? MappedDisplay = null,
    [property: JsonPropertyName("reviewerNotes")] string? ReviewerNotes = null,
    [property: JsonPropertyName("createdAt")] string CreatedAt = "",
    [property: JsonPropertyName("reviewedAt")] string? ReviewedAt = null
);

public record CreateQuarantineItemRequest(
    [property: JsonPropertyName("extractionId")] string? ExtractionId,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("mention")] string Mention,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("reason")] string Reason = "fail_closed_oov",
    [property: JsonPropertyName("startChar")] int? StartChar = null,
    [property: JsonPropertyName("endChar")] int? EndChar = null,
    [property: JsonPropertyName("context")] string Context = ""
);

public record QuarantineResolutionRequest(
    [property: JsonPropertyName("reviewStatus")] string ReviewStatus,
    [property: JsonPropertyName("mappedCode")] string? MappedCode = null,
    [property: JsonPropertyName("mappedDisplay")] string? MappedDisplay = null,
    [property: JsonPropertyName("reviewerNotes")] string? ReviewerNotes = null
);

// ============================================================================
// Semantic Vector Search & Active Learning Feedback Loop Contracts
// ============================================================================

public record SemanticSearchRequest(
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("limit")] int Limit = 10,
    [property: JsonPropertyName("minSimilarity")] double MinSimilarity = 0.05
);

public record SemanticSearchResultDto(
    [property: JsonPropertyName("extraction")] ClinicalExtractionResponse Extraction,
    [property: JsonPropertyName("similarityScore")] double SimilarityScore,
    [property: JsonPropertyName("matchedHighlights")] List<string> MatchedHighlights
);

public record ActiveLearningFeedbackDto(
    [property: JsonPropertyName("feedbackId")] string FeedbackId,
    [property: JsonPropertyName("quarantineId")] string QuarantineId,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("mention")] string Mention,
    [property: JsonPropertyName("normalizedMention")] string NormalizedMention,
    [property: JsonPropertyName("mappedCode")] string MappedCode,
    [property: JsonPropertyName("mappedDisplay")] string MappedDisplay,
    [property: JsonPropertyName("scrubbedContext")] string ScrubbedContext,
    [property: JsonPropertyName("promptExemplar")] string PromptExemplar,
    [property: JsonPropertyName("createdAt")] string CreatedAt
);

public record ActiveLearningStateDto(
    [property: JsonPropertyName("learnedMedicationCount")] int LearnedMedicationCount,
    [property: JsonPropertyName("learnedInvestigationCount")] int LearnedInvestigationCount,
    [property: JsonPropertyName("datasetEntriesCount")] int DatasetEntriesCount,
    [property: JsonPropertyName("promptExemplars")] List<string> PromptExemplars,
    [property: JsonPropertyName("recentFeedback")] List<ActiveLearningFeedbackDto> RecentFeedback
);

// Review candidates and structured failure provenance attached to ClinicalExtractionException diagnostics.
public record SourceReviewCandidateDto(string Name, string Category, double Confidence, EvidenceDto Evidence, string Reason, bool ReviewRequired = true);

public record ClinicalValidationDiagnosticDto(string RuleId, string Category, string EntityType, int? EntityIndex, string Field);
public record ExtractionFailureProvenance(string RequestedPrimaryProvider, List<ProviderAttemptDto> Attempts, bool FallbackTriggered, string Reason, string ExtractionStatus,
    ClinicalValidationDiagnosticDto? ValidationDiagnostic = null);
