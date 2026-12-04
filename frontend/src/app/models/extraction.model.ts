export interface ClinicalExtractionRequest {
  noteText: string;
  patientId?: string;
  encounterId?: string;
}

export interface Evidence {
  quote: string;
  verified: boolean;
  start: number | null;
  end: number | null;
}

export interface Finding {
  code: string;
  severity: 'info' | 'warning' | 'error';
  field: string | null;
  message: string;
}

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

export interface ValidationDimension {
  dimension: string;
  status: string;
  evaluatedCount: number;
  passedCount: number;
  warningCount: number;
  errorCount: number;
  summary: string;
}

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

export interface ValidationSummary {
  hasErrors: boolean;
  errorCount: number;
  warningCount: number;
  dimensions?: ValidationDimension[] | null;
  audit?: ValidationAuditSummary | null;
}

export interface SectionSpan {
  code: string;
  heading: string;
  start: number;
  end: number;
}

export interface PreprocessedNote {
  charLength: number;
  sections: SectionSpan[];
}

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

export interface RecommendationBase {
  instruction: string; evidence: Evidence; verificationStatus: string; assertionStatus: string;
  reviewReasons: string[]; additionalEvidence: Evidence[]; condition: string | null;
}
export interface FollowUpRecommendation extends RecommendationBase {
  timing: string | null; reason: string | null; documentsToBring: string[]; specialty: string | null; conditional: boolean;
}
export interface CareAdviceRecommendation extends RecommendationBase {
  category: string; frequency: string | null; duration: string | null; goal: string | null;
}
export interface OtherRecommendation extends RecommendationBase { subcategory: string; timing: string | null; }
export interface RecommendationCoverage {
  version: string; detectedActions: number; representedActions: number; requiresReviewCount: number; complete: boolean;
  items: { evidence: Evidence; category: string | null; disposition: string; reason: string | null }[];
  rejectedCandidates: { category: string; rule: string; evidence: Evidence | null }[];
}

export type EntityReviewStatus =
  | 'PENDING_REVIEW'
  | 'ACCEPTED'
  | 'CORRECTED'
  | 'REJECTED'
  | 'NEEDS_CLARIFICATION';

export interface EntityReviewSubmissionRequest {
  expectedVersion?: number;
  entityType: 'MEDICATION' | 'INVESTIGATION';
  entityIndex: number;
  reviewStatus: EntityReviewStatus;
  correctedEntity?: Record<string, any> | null;
  reviewComment?: string | null;
}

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

export interface SemanticSearchResult {
  extraction: ClinicalExtractionResponse;
  similarityScore: number;
  matchedHighlights: string[];
}

export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  code?: string;
  correlationId?: string;
}
