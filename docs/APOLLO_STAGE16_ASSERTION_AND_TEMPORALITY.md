# APOLLO STAGE 16 — CLINICAL ASSERTION, NEGATION & TEMPORALITY ENGINE

## 1. Clinical Safety Objective

A clinical extraction engine must never allow an **allergy, negated mention, discontinued medication, held medication, historical therapy, or conditional PRN/threshold order** to be persisted or displayed as an unconditional active prescription (`new_order` / `current_medication`). Equally, a **planned or pre-treatment investigation order** (`"prior to Cycle 1 Day 1"`, `"before treatment initiation"`) must never be misclassified as a completed historical test, and an ordered/conditional test without a documented result must never carry `status = "final"`.

---

## 2. Unified Section Segmentation ([ClinicalSectionDetector.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalSectionDetector.cs))

Pre-Stage-16 `MapResilient` called legacy `ContextEngine.SegmentSections`, which lacked oncology and medication-status headings (`DISCONTINUED MEDICATIONS`, `MEDICATION HISTORY`, `DIAGNOSTICS & IMAGING`, `ASSESSMENT & PLAN`, `ALLERGY HISTORY`), causing entities under `DISCONTINUED MEDICATIONS:` to inherit the preceding `ALLERGIES` section span.

Stage 16 routes all validation through `ClinicalSectionDetector.Detect(source)` with explicit line-anchored headings for:
- `ALLERGIES` (`allergy history`, `allergies`, `documented allergies`, `drug allergies`)
- `DISCONTINUED_MEDICATIONS` (`discontinued medications`, `stopped medications`, `medications discontinued`)
- `MEDICATION_HISTORY` (`drug history`, `medication history`, `past meds`, `prior medications`)
- `MEDICATIONS`, `CHEMOTHERAPY`, `CURRENT_TREATMENT`, `HOSPITAL_COURSE`, `PAST_MEDICAL_HISTORY`, `FAMILY_HISTORY`
- `INVESTIGATION_HISTORY`, `INVESTIGATIONS_PERFORMED` (`diagnostics & imaging`, `baseline labs`), `INVESTIGATIONS_PLANNED` (`outpatient follow-up investigations`), `FOLLOW_UP_PLAN`, `LABS`, `ASSESSMENT_PLAN`

---

## 3. Resolution of the `"prior"` vs `"prior to <Future Event>"` Temporal Bug

### Root Cause
In [ClinicalAssertionClassifier.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalAssertionClassifier.cs), the historical regex previously matched bare `\bprior\b`. Consequently:
- `"Order repeat CBC, LFTs, and Serum Creatinine prior to Cycle 1 Day 1"` matched `\bprior\b`, setting `old = true` and classifying `Serum Creatinine` as `historical` (`Temporality = "past"`) in `ClinicalContext`!

### Stage 16 Fix
1. Replaced bare `\bprior\b` with negative-lookahead `\bprior(?!\s+to\b)` plus explicit past-admission phrases `\bprior\s+to\s+(?:admission|hospitali[sz]ation|arrival|presentation)\b`.
2. Added explicit completed-oncology temporal cues: `(?:finished|finishing|completed)\s+in\s+(?:[A-Za-z]+\s+)?\d{4}`, `surveillance\s+after`, `after\s+adjuvant`.
3. Gave explicit investigation order verbs (`order`, `obtain`, `check`, `send`, `repeat`) and future pre-treatment cues (`(?:prior\s+to|before)\s+(?:cycle|treatment|initiat\w*|starting|chemo\w*|dose|surgery|procedure|discharge)`) strict precedence over historical cues.
4. Excluded follow-up time expressions (`at 1-week follow-up`, `in 48 hours`) from numeric lab-result matching in `FoundryClinicalSupport.HasResult`, while adding qualitative findings (`Positive rapid urease test`, `elevated CEA`) and narrative radiology/molecular pathology findings (`CT ...: Two new hypodense liver lesions...`, `NGS Panel ...: KRAS G12D mutant detected`).
5. Extended `LocalClinicalScope.AssertionScope` ([LocalClinicalScope.cs](file:///d:/AI%20Extraction/backend/Clinical/LocalClinicalScope.cs#L44-L55)) so coordinated items governed by a single verb (`"Order CBC and ESR if erythema spreads"`) share a trailing conditional clause without bleeding across separate action verbs.

---

## 4. Authoritative Assertion Reconciliation Matrix

When a candidate's proposed `assertionStatus` contradicts deterministic source evidence in `FactLevelResilient` mode, `ValidateAndMapCore` overrides the assertion, increments `RuleCorrectedEntities`, and records the exact rule ID in `Provenance.Modifications` (in `Strict` mode, it throws `InvalidClinicalEvidenceException`):

| Documented Source Context | Candidate Proposed Assertion | Stage 16 Validated `assertionStatus` | Stage 16 Validated `action` / `status` | Rule ID Recorded |
| :--- | :--- | :--- | :--- | :--- |
| `ALLERGY HISTORY: Aspirin (anaphylaxis)` | `new_order` (`start`) | **`allergy`** | `allergy` / `none` | `MEDICATION_INACTIVE_ASSERTION_MISMATCH` |
| `No Ibuprofen prescribed due to CKD` | `new_order` (`start`) | **`negated`** | `none` | `MEDICATION_NEGATION_ASSERTION_MISMATCH` |
| `DISCONTINUED MEDICATIONS: Metformin 500 mg` | `new_order` (`start`) | **`discontinued`** | `stop` / `none` | `MEDICATION_INACTIVE_ASSERTION_MISMATCH` |
| `Hold Lisinopril 10 mg daily` | `current_medication` (`continue`) | **`held`** | `hold` | `MEDICATION_INACTIVE_ASSERTION_MISMATCH` |
| `completed adjuvant Capecitabine in August 2024` | `current_medication` (`continue`) | **`historical`** | `none` | `MEDICATION_HISTORICAL_ASSERTION_MISMATCH` |
| `Start Filgrastim 300 mcg SC if ANC < 1000/uL` | `new_order` (`start`) | **`conditional`** | `start` | `MEDICATION_CONDITIONAL_ASSERTION_MISMATCH` |
| `DPD check if not previously performed` (`status="final"`) | `new_order` / `final` | **`conditional`** | `status = "preliminary"` | `INVESTIGATION_CONDITIONAL_ASSERTION_MISMATCH` + `INVESTIGATION_FINAL_RESULT_UNSUPPORTED` |
| `Order repeat CBC prior to Cycle 1 Day 1` (`status="final"`) | `new_order` / `final` | **`new_order`** | `status = "preliminary"` | `INVESTIGATION_FINAL_RESULT_UNSUPPORTED` |
| `FoundryClinicalSupport.Context(...)` reconciliation | Any reconciled entity | `ClinicalContext.Assertion` & `Temporality` synchronized with validated `assertionStatus` | Eliminates backend DTO internal contradictions | Verified in `Gate38` & `Gate39` |
