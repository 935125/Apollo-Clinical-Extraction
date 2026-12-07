/**
 * TypeScript domain models for clinical note extraction requests, structured entities
 * (medications, investigations, recommendations), source-evidence grounding, terminology
 * normalization, validation audits, provider provenance, clinical review workflows, and RFC 7807 errors.
 */
/** Request payload sent to `/api/v1/extractions` for direct text extraction. */
export interface ClinicalExtractionRequest {
  noteText: string;
  patientId?: string;
  encounterId?: string;
}

/** Source-grounded text span linking an extracted entity or attribute back to the clinical note. */
export interface Evidence {
  quote: string;
  verified: boolean;
  start: number | null;
  end: number | null;
}

/** Validation finding emitted for an extracted entity or field. */
export interface Finding {
  code: string;
  severity: 'info' | 'warning' | 'error';
  field: string | null;
  message: string;
}

/** Terminology normalization result (e.g., RxNorm, LOINC, SNOMED) with semantic match granularity. */
export interface NormalizationInfo {
  status: string;
  matchedCode: string | null;
  displayName: string | null;
  confidence: number;
  semanticStatus?: 'exact' | 'broader' | 'narrower' | 'ambiguous' | 'unresolved' | string | null;
  candidateCode?: string | null;
  terminologySource?: string | null;
  terminologyVersion?: string | null;
  mappingNote?: string | null;
  matchType?: string | null;
}

/** Extraction provenance tracking origin, provider, rule modifications, quarantine state, and clinical context. */
export interface EntityProvenance {
  origin: string;
  provider: string;
  ruleModified?: boolean;
  modifications?: string[] | null;
  uncertaintyReason?: string | null;
  quarantined?: boolean;
  triggeredAlertIds?: string[] | null;
  clinicalContext?: {
    assertion: string;
    temporality: string;
    section: string;
    sourceStart: number;
    sourceEnd: number;
    detectionMethod: string;
    rawNerScore: number | null;
    mentionStatus: string;
    attributes: { field: string; value: string; evidence: Evidence }[];
    administration?: string | null;
    startTiming?: string | null;
    stopTiming?: string | null;
    prnIndication?: string | null;
    administrationSchedule?: string | null;
  } | null;
}

/** Structured medication prescription, history, or allergy entity extracted from a clinical note. */
export interface ExtractedMedication {
  doseUnit?: string | null;
  action?: string | null;
  origin?: string;
  provenance?: EntityProvenance | null;
  name: string;
  strength: string | null;
  dose: string | null;
  route: string | null;
  frequency: string | null;
  duration: string | null;
  formulation: string | null;
  instructions: string | null;
  assertionStatus: string;
  evidence: Evidence;
  qualityFlags: string[];
  findings: Finding[];
  normalization: NormalizationInfo;
}

/** Structured laboratory, imaging, or diagnostic investigation entity extracted from a clinical note. */
export interface ExtractedInvestigation {
  orderIntent?: string;
  name: string;
  timing: string | null;
  specimen: string | null;
  assertionStatus: string;
  evidence: Evidence;
  qualityFlags: string[];
  findings: Finding[];
  normalization: NormalizationInfo;
  matchedCode?: string | null;
  displayName?: string | null;
  status?: string;
  clinicalCategory?: string | null;
  method?: string | null;
  resultValue?: string | null;
  origin?: string;
  provenance?: EntityProvenance | null;
}

/** Per-dimension validation breakdown (e.g., grounding, completeness, terminology). */
export interface ValidationDimension {
  dimension: string;
  status: string;
  evaluatedCount: number;
  passedCount: number;
  warningCount: number;
  errorCount: number;
  summary: string;
}

/** Audit entry for a candidate fact quarantined or stripped by validation rules. */
export interface QuarantinedFactRecord {
  entityType: string;
  candidateIndex: number;
  field: string;
  ruleId: string;
  disposition: string;
  reason: string;
  sourceStart?: number | null;
  sourceEnd?: number | null;
}

/** Detailed validator execution counts and quarantined-fact ledger for an extraction run. */
export interface ValidationAuditSummary {
  validatorVersion: string;
  validationMode: string;
  strictValidationPassed: boolean;
  detectedCandidates: number;
  acceptedEntities: number;
  partiallyAcceptedEntities: number;
  ruleCorrectedEntities: number;
  removedAttributesCount: number;
  quarantinedEntitiesCount: number;
  rejectedEntitiesCount: number;
  unresolvedTerminologyCount: number;
  completenessWarningsCount: number;
  quarantinedFacts: QuarantinedFactRecord[];
}

/** Aggregate validation status and optional dimension/audit breakdowns for an extraction response. */
export interface ValidationSummary {
  hasErrors: boolean;
  errorCount: number;
  warningCount: number;
  dimensions?: ValidationDimension[] | null;
  audit?: ValidationAuditSummary | null;
}

/** Character range of a detected section heading within the preprocessed clinical note. */
export interface SectionSpan {
  code: string;
  heading: string;
  start: number;
  end: number;
}

/** Structural preprocessing metadata (character length and detected section spans). */
export interface PreprocessedNote {
  charLength: number;
  sections: SectionSpan[];
}

/** Telemetry for an individual model provider invocation attempt (primary or fallback). */
export interface ProviderAttempt {
  provider: string;
  model: string | null;
  deployment: string | null;
  outcome: string;
  reason: string | null;
  durationMs: number;
  inferenceExecuted: boolean;
  promptTokens?: number | null;
  completionTokens?: number | null;
  totalTokens?: number | null;
  onnxWindows?: number | null;
  httpAttempts?: number | null;
  correlationId?: string | null;
}

/** Execution metadata capturing source identity, routing/fallback decisions, model identifiers, and token usage. */
export interface ModelMetadata {
  sourceIdentity?: { uhid: string; opNumber: string; opNoteId: string; sourceHash: string; sourceVersion: string } | null;
  localPipelineVersion?: string | null;
  recognitionCatalogVersion?: string | null;
  validatorVersion?: string | null;
  validationMode?: string | null;
  executionKey?: string | null;
  recoveredFromStagedResponse?: boolean | null;
  reusedPersistedResult?: boolean | null;
  requestedPrimaryProvider?: string | null;
  finalExecutedProvider?: string | null;
  routingMode?: string | null;
  primaryInvocationStatus?: string | null;
  fallbackTriggered?: boolean | null;
  extractionStatus?: string | null;
  validationResult?: string | null;
  modelSha256?: string | null;
  tokenizerSha256?: string | null;
  executionMode?: string | null;
  reviewCandidates?: { name: string; category: string; confidence: number; evidence: Evidence; reason: string; reviewRequired: boolean }[] | null;
  provider?: string | null;
  model?: string | null;
  azureDeployment?: string | null;
  fallbackReason?: string | null;
  inferenceExecuted?: boolean | null;
  attempts?: ProviderAttempt[] | null;
  schemaValidationStatus?: string | null;
  adapterType: string;
  modelDeployment: string;
  promptVersion: string;
  promptTokens?: number | null;
  completionTokens?: number | null;
  totalTokens?: number | null;
  estimatedCostUsd?: number | null;
}

/** Clinical safety alert raised across extracted medications, allergies, or investigations. */
export interface ClinicalSafetyAlert {
  alertId: string;
  severity: 'CRITICAL' | 'HIGH' | 'MODERATE' | 'WARNING' | string;
  category: string;
  title: string;
  description: string;
  involvedEntities: string[];
  recommendation: string;
  alertType?: string;
  temporality?: string;
  thresholdCriterion?: string | null;
  observedFact?: string | null;
  evidenceQuote?: string | null;
  startChar?: number | null;
  endChar?: number | null;
}

/** Top-level response returned by clinical extraction endpoints, including entities, audits, and saved reviews. */
export interface ClinicalExtractionResponse {
  followUps?: FollowUpRecommendation[] | null;
  careAdvice?: CareAdviceRecommendation[] | null;
  otherRecommendations?: OtherRecommendation[] | null;
  recommendationCoverage?: RecommendationCoverage | null;
  schemaVersion: string;
  extractionId: string;
  correlationId: string;
  extractedAt: string;
  executionDurationMs: number;
  modelMetadata: ModelMetadata;
  preprocessed: PreprocessedNote;
  medications: ExtractedMedication[];
  investigations: ExtractedInvestigation[];
  validationSummary: ValidationSummary;
  safetyAlerts?: ClinicalSafetyAlert[];
  embedding?: number[] | null;
  noteText?: string | null;
  inputType: 'text' | 'pdf' | string;
  sourceFileName?: string | null;
  saved: boolean;
  entityReviews?: EntityReviewRecord[] | null;
}

/** Shared fields for structured non-medication clinical recommendations (follow-ups, care advice, other). */
export interface RecommendationBase {
  instruction: string; evidence: Evidence; verificationStatus: string; assertionStatus: string;
  reviewReasons: string[]; additionalEvidence: Evidence[]; condition: string | null;
}
/** Follow-up visit recommendation with timing, specialty, and required documents. */
export interface FollowUpRecommendation extends RecommendationBase {
  timing: string | null; reason: string | null; documentsToBring: string[]; specialty: string | null; conditional: boolean;
}
/** Lifestyle, diet, monitoring, or supportive care advice extracted from the note. */
export interface CareAdviceRecommendation extends RecommendationBase {
  category: string; frequency: string | null; duration: string | null; goal: string | null;
}
/** General clinical recommendation outside follow-up and care advice categories. */
export interface OtherRecommendation extends RecommendationBase { subcategory: string; timing: string | null; }
/** Coverage accounting comparing detected recommendation actions against structured output and review queue items. */
export interface RecommendationCoverage {
  version: string; detectedActions: number; representedActions: number; requiresReviewCount: number; complete: boolean;
  items: { evidence: Evidence; category: string | null; disposition: string; reason: string | null }[];
  rejectedCandidates: { category: string; rule: string; evidence: Evidence | null }[];
}

/** Allowed workflow states for an entity-level clinician review decision. */
export type EntityReviewStatus =
  | 'PENDING_REVIEW'
  | 'ACCEPTED'
  | 'CORRECTED'
  | 'REJECTED'
  | 'NEEDS_CLARIFICATION';

/** Request payload to submit an entity-level clinical review decision with optimistic concurrency (`expectedVersion`). */
export interface EntityReviewSubmissionRequest {
  expectedVersion?: number;
  entityType: 'MEDICATION' | 'INVESTIGATION';
  entityIndex: number;
  reviewStatus: EntityReviewStatus;
  correctedEntity?: Record<string, any> | null;
  reviewComment?: string | null;
}

/** Persisted, versioned audit record of a clinician's review action on a single extracted entity. */
export interface EntityReviewRecord {
  reviewId: string;
  extractionId: string;
  entityType: 'MEDICATION' | 'INVESTIGATION' | string;
  entityIndex: number;
  reviewStatus: EntityReviewStatus | string;
  originalEntity: Record<string, any>;
  correctedEntity?: Record<string, any> | null;
  originalEvidence: Evidence;
  reviewAction: string;
  reviewerIdentity: string;
  authMode: 'AUTHENTICATED_CLINICIAN' | 'LOCAL_DEMO_MODE' | string;
  reviewComment?: string | null;
  reviewedAt: string;
  versionNumber: number;
}

/** Search hit returned by semantic extraction search with similarity score and matched snippets. */
export interface SemanticSearchResult {
  extraction: ClinicalExtractionResponse;
  similarityScore: number;
  matchedHighlights: string[];
}

/** Normalized RFC 7807 Problem Details error shape surfaced across extraction UI components. */
export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  code?: string;
  correlationId?: string;
}
