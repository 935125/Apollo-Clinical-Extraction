# APOLLO STAGE 16 — ONCOLOGY & MULTI-DRUG REGIMEN POSOLOGY VALIDATION

## 1. Clinical Hazard Addressed

Oncology protocols combine multiple cytotoxic and targeted agents on a single sentence with BSA-normalized (`mg/m2`), weight-based (`mg/kg`), bolus-plus-continuous-infusion, and regimen-cycle (`q14d`, `q21d`) schedules. For example, in the persisted synthetic `v39` GI oncology note (`note_id = 7b83e7bc-c817-4284-9306-8318b107adbb`, `version = 39`):

> `2. Discontinue surveillance-only protocol; initiate first-line systemic chemotherapy with mFOLFOX6 + Bevacizumab q14d (Oxaliplatin 85 mg/m2 IV, Leucovorin 400 mg/m2 IV, 5-FU 400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h, Bevacizumab 5 mg/kg IV).`

Pre-Stage-16 exhibited two severe failure modes on this regimen:
1. **Cross-drug posology contamination (Adversarial Scenario B1):** When `5-FU`'s bolus/infusion dose (`"400 mg/m2 IV bolus then 2400 mg/m2"`) or route (`"PO"`) was proposed on `Bevacizumab`, old `MapResilient` accepted it without error (`HasErrors = false`).
2. **Sibling posology erasure (Scenario A / B2):** Because `"Bevacizumab 5 mg/kg IV"` appeared inside the shared sentence `m.Evidence.Quote`, `ClinicalReview.Apply` matched `\bmg\s*/\s*kg\b` across the entire quote and wiped valid `85 mg/m2` and `400 mg/m2` doses on `Oxaliplatin` and `Leucovorin`.

---

## 2. Stage 16 Oncology Validation Controls

### 2.1 Strict Entity-Local Clause Partitioning
- `FoundryClinicalSupport.Boundaries` ([FoundryClinicalSupport.cs](file:///d:/AI%20Extraction/backend/Clinical/FoundryClinicalSupport.cs#L10-L15)) combines extracted candidate spans with catalog-recognized medication spans so every agent in `(Oxaliplatin ..., Leucovorin ..., 5-FU ..., Bevacizumab ...)` acts as a hard boundary for `LocalClinicalScope.Attributes`.
- For `Bevacizumab` (anchored via `preferPosologyBearingOccurrence` to `, Bevacizumab 5 mg/kg IV)` at `[1964..1975]`), its local attribute span is strictly `", Bevacizumab 5 mg/kg IV)"` — `5-FU`'s `400 mg/m2` and `2400 mg/m2` are completely outside `Bevacizumab`'s attribute window and are rejected (`MEDICATION_ATTRIBUTE_UNSUPPORTED`).

### 2.2 Explicit Cycle-Header Frequency Inheritance Only (`EnclosingRegimenCycleFrequency`)
- Implemented in [FoundryClinicalSupport.cs](file:///d:/AI%20Extraction/backend/Clinical/FoundryClinicalSupport.cs#L92-L103) and [ClinicalAttributeGrounding.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalAttributeGrounding.cs).
- Recognizes oncology cycle intervals (`q7d`, `q14d`, `q21d`, `q28d`, `q1w`–`q4w`, `every 2/3/4 weeks`, `every 7/14/21/28 days`) in the regimen header immediately preceding an open parenthesis `(` containing the drug list.
- Permits component drugs (`Oxaliplatin`, `Leucovorin`, `Bevacizumab`) to bind **only** the cycle frequency (`q14d`), **never** borrowing doses, strengths, or routes from the header or sibling drugs.

### 2.3 Multi-Component Same-Drug Administration (`5-FU` Bolus + 46h Infusion)
- `FoundryClinicalSupport.HasMultiComponentDoses` ([FoundryClinicalSupport.cs](file:///d:/AI%20Extraction/backend/Clinical/FoundryClinicalSupport.cs#L105-L109)) and `MedicationAttributeExtractor.Extract` ([MedicationAttributeExtractor.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationAttributeExtractor.cs)) detect multi-step posology (`400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h`) belonging to a single medication (`5-FU`).
- Rather than collapsing two distinct administration phases into a misleading single `Dose` string or rejecting the entire note with `AZURE_INVALID_EVIDENCE`, Stage 16:
  1. Verifies that all component numbers belong to `5-FU`'s own local span (`AllDoseNumbersExistInEntitySpan`),
  2. Records structured `dose_component_1` (`400 mg/m2`) and `dose_component_2` (`2400 mg/m2`) in `Provenance.ClinicalContext.Attributes`,
  3. Abstains from a collapsed scalar `Dose` (`Dose = null`), preserves `Route = "IV"`, `Frequency = "continuous IV over 46h"`, `Duration = "46h"`, and verbatim `Instructions = "400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h"`, and flags `MULTI_COMPONENT_REGIMEN` + `COMPLEX_REGIMEN_REVIEW`.

### 2.4 Entity-Local Complexity Review Without Wiping Verified Sibling Doses
- Updated [ClinicalReview.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalReview.cs#L29-L57) to evaluate `IsComplex(entityLocalClause)` strictly on each medication's own local clause:
  - `Oxaliplatin` (`85 mg/m2 IV`) and `Leucovorin` (`400 mg/m2 IV`) retain their exact BSA doses without false `mg/kg` erasure.
  - Adult IV single-relative-dose agents (`Bevacizumab 5 mg/kg IV`, `Trastuzumab 6 mg/kg IV`) retain their verified `Dose` (`5 mg/kg`, `6 mg/kg`) while carrying `COMPLEX_REGIMEN_REVIEW` for patient-weight calculation verification.
  - Dual-stated pediatric weight-based oral regimens (`Amoxicillin 800mg PO BD ... (80 mg/kg/day)`) and bare per-kg formulas without an unambiguous single relative IV dose (`amoxicillin 20 mg/kg/dose`) continue to withhold scalar `Strength`/`Dose` so an unverified weight calculation cannot be acted on without clinician review.

---

## 3. Verified `v39` Oncology Regimen Output (`reconstructed_historical_candidate`)

| Medication | Validated Assertion | Validated Dose | Dose Unit | Route | Frequency | Duration | Instructions | Quality Flags |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `capecitabine` (CC) | `historical` | `null` | `null` | `null` | `null` | `null` | `null` | `TERMINOLOGY_UNMATCHED`, `DOSE_UNIT_MISSING`, `MULTIPLE_MENTIONS_REVIEW` |
| `Capecitabine` (HPI) | `historical` | `1250 mg/m2` | `mg/m2` | `PO` | `twice daily` | `6 months` | `Days 1-14 of a 21-day cycle x 8 cycles` | `TERMINOLOGY_UNMATCHED`, `COMPLEX_REGIMEN_REVIEW`, `MULTIPLE_MENTIONS_REVIEW` |
| `Oxaliplatin` | `new_order` | `85 mg/m2` | `mg/m2` | `IV` | `q14d` | `null` | `null` | `TERMINOLOGY_UNMATCHED` |
| `Leucovorin` | `new_order` | `400 mg/m2` | `mg/m2` | `IV` | `q14d` | `null` | `null` | `TERMINOLOGY_UNMATCHED` |
| `5-FU` | `new_order` | `null` (2 components verified) | `null` | `IV` | `continuous IV over 46h` | `46h` | `400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h` | `TERMINOLOGY_UNMATCHED`, `MULTI_COMPONENT_REGIMEN`, `COMPLEX_REGIMEN_REVIEW`, `INCOMPLETE_PRESCRIPTION` |
| `Bevacizumab` | `new_order` | `5 mg/kg` | `mg/kg` | `IV` | `q14d` | `null` | `Bevacizumab 5 mg/kg IV)` | `TERMINOLOGY_UNMATCHED`, `COMPLEX_REGIMEN_REVIEW` |
