# APOLLO STAGE 16 — QUARANTINE PRESERVATION, IMMUTABLE AUDIT & ZERO-PHI LOGGING

## 1. Pre-Stage-16 Audit Loss Defect

In the pre-Stage-16 pipeline, `ClinicalResultValidator.MapResilient` appended `ENTITY_QUARANTINED_FOR_REVIEW` warnings into a local list when rejecting ungrounded entities (such as `HallucinatedDrug` or `HallucinatedScan`), constructed `ValidationSummary`, and then passed the response to `ClinicalReview.Apply(...)`.

Inside `ClinicalReview.Apply(...)`, `ValidationSummary` was **rebuilt from scratch** using `BuildValidationDimensions(medications, investigations, [], [], ...)` — passing empty `[]` lists for `quarantinedWarnings` and `completenessFindings`! As a result:
- Rejected hallucinated entities vanished without a trace from `ValidationSummary.Dimensions` and `WarningCount`.
- Strip/quarantine actions on unsupported attributes had no structured audit record.

---

## 2. Stage 16 Structured Validation Audit (`ValidationAuditSummaryDto`)

Stage 16 introduces `QuarantinedFactRecordDto` and `ValidationAuditSummaryDto` in [Contracts.cs](file:///d:/AI%20Extraction/backend/Models/Contracts.cs), persisted in `extraction_runs.validation_audit_json` ([SqlExtractionRepository.cs](file:///d:/AI%20Extraction/backend/Storage/SqlExtractionRepository.cs)):

```json
{
  "validatorVersion": "stage16-fact-v1",
  "validationMode": "FactLevelResilient",
  "strictValidationPassed": false,
  "detectedCandidates": 6,
  "acceptedEntities": 4,
  "partiallyAcceptedEntities": 1,
  "ruleCorrectedEntities": 1,
  "removedAttributesCount": 3,
  "quarantinedEntitiesCount": 5,
  "rejectedEntitiesCount": 2,
  "unresolvedTerminologyCount": 2,
  "completenessWarningsCount": 1,
  "quarantinedFacts": [
    {
      "entityType": "medication",
      "candidateIndex": 1,
      "field": "evidence",
      "ruleId": "EVIDENCE_QUOTE_NOT_IN_SOURCE",
      "disposition": "entity_rejected_ungrounded",
      "reason": "Rejected medication candidate[1] failing verbatim/phrase source grounding (EVIDENCE_QUOTE_NOT_IN_SOURCE).",
      "sourceStart": null,
      "sourceEnd": null
    },
    {
      "entityType": "investigation",
      "candidateIndex": 0,
      "field": "specimen",
      "ruleId": "INVESTIGATION_SPECIMEN_UNSUPPORTED",
      "disposition": "attribute_removed_quarantined",
      "reason": "Withheld unsupported specimen on investigation[0] (INVESTIGATION_SPECIMEN_UNSUPPORTED).",
      "sourceStart": 1989,
      "sourceEnd": 2036
    }
  ]
}
```

### Append-Only Reconciliation in `ClinicalReview.Apply`
Updated [ClinicalReview.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalReview.cs#L91-L135):
- Preserves `existingAudit = result.ValidationSummary.Audit` intact.
- Reconstructs dimension counts incorporating `existingAudit.QuarantinedFacts.Count`, `existingAudit.CompletenessWarningsCount`, and `existingAudit.RemovedAttributesCount`.
- Guarantees `WarningCount = Math.Max(result.ValidationSummary.WarningCount, entityWarnings + preservedQuarantineCount + preservedCompletenessCount)` — warnings and quarantined-fact counts can **only** stay constant or increase, never decrease.

---

## 3. Terminology Abstention vs Evidence Quarantine Separation

Stage 16 strictly separates **source-evidence failure** from **terminology-catalog coverage limits**:
- **Ungrounded entity / unsupported attribute:** Rejected (`entity_rejected_ungrounded`) or stripped (`attribute_removed_quarantined`), flagged `PARTIAL_FACT_QUARANTINED` + `HUMAN_REVIEW_REQUIRED`, and recorded in `ValidationSummary.Audit.QuarantinedFacts`.
- **Verified source entity outside local RxNorm/LOINC snapshot (e.g., `Oxaliplatin`, `Capecitabine`, `CEA`, `NGS Panel`, or salt/ester `Prednisolone acetate` vs base `Prednisolone` `8638`):** Accepted with verified source quote and posology, `MatchedCode = null`, `Status = "unmatched"` or `"uncertain"`, flagged `TERMINOLOGY_UNMATCHED` / `TERMINOLOGY_UNCERTAIN`, and routed to `oov_quarantine_items` for terminology curation without claiming an false exact RxNorm/LOINC code.

---

## 4. Zero-PHI Logging Guarantee

- `ClinicalResultValidator` logs only numeric counts, validation mode, rule IDs, entity types, candidate array indices, and field names (`mode={ValidationMode}; candidates={DetectedCandidates}; accepted={AcceptedEntities}...`).
- **Never logged:** Patient names, UHIDs, clinical source text, evidence quotes, rejected candidate strings, drug/lab names, or API keys.
- Verified programmatically in `Gate40_And_Gate41_QuarantinePreservation_ZeroPhiLogs_AndTokenScatterRejection` and `FoundryValidatorSafetyTests.DiagnosticsUseOriginalEntityIndex_AndContainNoSourceOrModelData`, which inject synthetic sentinel strings (`SecretPatientName`, `HallucinatedMiracleCure`, `SecretSyntheticMarker`) and assert `Assert.DoesNotContain` across all emitted log messages and exception diagnostics.
