# APOLLO STAGE 16 — FACT-LEVEL EVIDENCE GROUNDING ENGINE

## 1. Architectural Unification (`stage16-fact-v1`)

Pre-Stage-16 maintained two divergent code paths inside [ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs):
1. `Map(...)` — strict all-or-nothing validation used by unit tests and synchronous API endpoints.
2. `MapResilient(...)` — a separate, permissive mapper added for EMR queue resilience that bypassed entity-local attribute grounding, section detection, and investigation result checks.

In Stage 16, **both entry points execute a single unified clinical validation engine**: `ValidateAndMapCore(..., validatorVersion: "stage16-fact-v1")`.

- **`Map(...)` (`Strict` mode):** Runs `ValidateAndMapCore` with `resilientMode: false`. Any unsupported entity, ungrounded attribute, or assertion contradiction throws `InvalidClinicalEvidenceException` with sanitized `(RuleId, Category, EntityType, EntityIndex, Field)` diagnostics.
- **`MapResilient(...)` (`FactLevelResilient` mode):** Attempts strict `ValidateAndMapCore(resilientMode: false)` first. Only if strict validation rejects an optional attribute, temporality label, or single ungrounded candidate among valid siblings does it invoke `ValidateAndMapCore(resilientMode: true, strictValidationPassed: false)` — executing the **exact same fact-level rules**, but **withholding and quarantining** the unsupported attribute or entity rather than accepting unverified data or discarding verified sibling entities.

---

## 2. Elimination of Token-Scatter Entity Anchoring

### Pre-Stage-16 Vulnerability
The legacy `TryAnchorEntity` fallback tokenized a proposed entity name into individual words and accepted the entity if every word appeared *anywhere* inside `evidence.Quote`, regardless of word order, intervening clauses, or clinical meaning. For example, `"oral contrast renal scan"` could anchor across `"Hold oral Metformin; contrast CT chest performed; baseline renal function stable"` — fabricating a non-existent investigation.

### Stage 16 Phrase-Level Grounding (`VerifyOrAnchorPhrase`)
Implemented in [ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs#L1080-L1130):
1. **Primary Exact Contiguous Span (`Verify` + `FindName`):** Requires the entity name to match as a contiguous, word-boundary-aligned phrase inside the verified verbatim `evidence.Quote`, resolving exact UTF-16 `[Start..End]` coordinates in `source`.
2. **Posology/Value-Aware Multi-Mention Disambiguation (`FindName`):** When a drug or analyte appears twice inside the same `evidence.Quote` — e.g., `"mFOLFOX6 + Bevacizumab q14d (..., Bevacizumab 5 mg/kg IV)"` or table header `"Serum Potassium & Creatinine\n\n... | Creatinine 1.9 mg/dL"` — `FindName` anchors to the occurrence immediately followed by its posology or laboratory measurement so local attribute bounds align with the clinical value rather than the header title.
3. **Bounded Coordinated Ellipsis Only (Resilient Mode):** If contiguous matching fails with `ENTITY_NAME_NOT_IN_EVIDENCE`, `VerifyOrAnchorPhrase` permits *only* strictly increasing-order tokens (`2..6` tokens) within `<= 48` characters where every inter-token gap is `<= 24` characters and consists exclusively of coordination connectors (`/`, `,`, `+`, `and`, `or`) plus a single coordinated head word (e.g., `"renal function panel"` inside `"renal/liver function panel"`). Any sentence break, verb, or scattered token throws `ENTITY_NAME_NOT_IN_EVIDENCE` and quarantines the candidate.
4. **Complete Hallucination Fail-Closed Guard:** If `totalCandidates > 0` and zero candidates pass phrase-level source grounding (`medications.Count == 0 && investigations.Count == 0`), `MapResilient` throws `InvalidClinicalEvidenceException(EVIDENCE_QUOTE_NOT_IN_SOURCE)` (`422 AZURE_INVALID_EVIDENCE`) rather than persisting a misleading empty `"Ready"` extraction.

---

## 3. Fact-Level Attribute Verification Rules

Every accepted entity has its attributes verified independently against `FoundryClinicalSupport.AttributeBounds(source, entity, boundaries, evidence)` ([FoundryClinicalSupport.cs](file:///d:/AI%20Extraction/backend/Clinical/FoundryClinicalSupport.cs#L17-L40)), which bounds the local span at sentence breaks and adjacent recognized/extracted entity spans:

| Entity Type | Field | Verification Rule | Resilient Disposition When Unsupported |
| :--- | :--- | :--- | :--- |
| Medication | `strength` | Must be lexically supported in `attributes`, agree with `PosologyBinder`, and never truncate `mg/m2` or `mg/kg` (`TruncatesRelativeDose`). | Stripped to `null`; `MEDICATION_ATTRIBUTE_UNSUPPORTED` / `MEDICATION_RELATIVE_DOSE_TRUNCATED` logged in `QuarantinedFacts`. |
| Medication | `dose` & `doseUnit` | Must be lexically supported in `attributes` (never borrowed from an adjacent drug in a regimen list) and agree with deterministic entity-local binding. | Stripped to `null`; `MEDICATION_ATTRIBUTE_UNSUPPORTED` / `MEDICATION_DOSE_BINDING_MISMATCH` logged in `QuarantinedFacts`. |
| Medication | `route` | Checked via `SupportedRoute`, `FoundryClinicalSupport.SupportsRoute` (`IV bolus`, `IV push`, `continuous IV infusion`), and `CanonicalRoute(bound.Route)`. | Stripped to `null`; `MEDICATION_ROUTE_UNSUPPORTED` logged in `QuarantinedFacts`. |
| Medication | `frequency` | Checked via `ClinicalAttributeGrounding.SupportsFrequency`, `SupportsContinuousFrequency`, or `EnclosingRegimenCycleFrequency` (parenthetical regimen cycle header only). | Stripped to `null`; `MEDICATION_FREQUENCY_UNSUPPORTED` logged in `QuarantinedFacts`. |
| Medication | `duration` | Checked via `Supported(candDuration, attributes)` and `SupportsInfusionDuration` (`over 46h` -> `46h`). | Stripped to `null`; `MEDICATION_DURATION_UNSUPPORTED` logged in `QuarantinedFacts`. |
| Medication | `formulation` & `instructions` | Must be lexically supported in `attributes`; `ClinicalReview.Apply` never auto-populates `Instructions` on `PARTIAL_FACT_QUARANTINED` entities. | Stripped to `null`; `MEDICATION_ATTRIBUTE_UNSUPPORTED` / `MEDICATION_INSTRUCTIONS_UNSUPPORTED` logged in `QuarantinedFacts`. |
| Investigation | `status="final"` | Requires `FoundryClinicalSupport.HasResult(source, entity, boundaries) == true` and non-order/non-negated assertion. | Downgraded to `"preliminary"` (or `"unknown"`); `INVESTIGATION_FINAL_RESULT_UNSUPPORTED` logged in `QuarantinedFacts`. |
| Investigation | `timing` | Checked via `SupportedInvestigationTiming`: entity clause, coordinated order sentence, or same-section non-diagnostic plan header `<= 220` chars prior — never borrowed from another test or section. | Stripped to `null`; `INVESTIGATION_TIMING_UNSUPPORTED` logged in `QuarantinedFacts`. |
| Investigation | `specimen` | Checked via `SupportedInvestigationSpecimen`: entity local clause or verbatim table column header qualifying that analyte inside `evidence.Quote` — never borrowed from another test. | Stripped to `null`; `INVESTIGATION_SPECIMEN_UNSUPPORTED` logged in `QuarantinedFacts`. |
