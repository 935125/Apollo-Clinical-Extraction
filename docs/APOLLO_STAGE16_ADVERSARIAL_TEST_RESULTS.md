# APOLLO STAGE 16 — ADVERSARIAL SAFETY & HELD-OUT EVALUATION RESULTS

## 1. Adversarial Safety Gate Matrix (Requirements 35–44)

Implemented in [Stage16AdversarialAndResilienceTests.cs](file:///d:/AI%20Extraction/backend/tests/Stage16AdversarialAndResilienceTests.cs) and [FoundryEvidenceResilienceTests.cs](file:///d:/AI%20Extraction/backend/tests/FoundryEvidenceResilienceTests.cs). Executed against the real `ExtractionWorkflow`, `ClinicalResultValidator` (`stage16-fact-v1`), `SqlExtractionRepository`, and `SqlInferenceExecutionLedger` on isolated PostgreSQL schemas in `cx_audit_test` with **`0` paid Microsoft Foundry calls**.

| Gate | Adversarial Attack / Failure Scenario | Provenance Class | Expected Clinical & Systems Behavior | Result |
| :--- | :--- | :--- | :--- | :---: |
| **Gate #36** | **Cross-drug posology swap:** `5-FU` bolus/infusion dose (`400 mg/m2 bolus then 2400 mg/m2`), `continuous IV over 46h`, `46h`, and `PO` route proposed on `Bevacizumab` (both cropped-quote and full-line-quote variants) | `synthetic_adversarial_modification` | `Bevacizumab` rejects/withholds all `5-FU` attributes (`Dose = null`, `Route = null`, `PARTIAL_FACT_QUARANTINED`); valid `Oxaliplatin 85 mg/m2` and `Leucovorin 400 mg/m2` doses remain intact. | **PASS** |
| **Gate #37** | **Fabricated attributes on verbatim drug:** Bare mention `"after adjuvant capecitabine"` paired with 7 invented fields (`999 mg`, `500 mg`, `IV`, `every 4 hours`, `12 months`, `injection`, `take with grapefruit juice`) | `synthetic_adversarial_modification` | All 7 unsupported attributes stripped to `null`; `Instructions` remains `null`; `RemovedAttributesCount == 7`; `AttributeGrounding` status = `PARTIAL`. | **PASS** |
| **Gate #38** | **Inactive / conditional -> active attack:** Allergy `Aspirin`, discontinued `Metformin`, historical `Capecitabine`, held `Lisinopril`, negated `Ibuprofen`, and conditional `Filgrastim` all proposed as `new_order` / `current_medication` | `synthetic_adversarial_modification` | Zero inactive/conditional entities accepted as active prescriptions; reconciled to `allergy`, `discontinued`, `historical`, `held`, `negated`, and `conditional` with matching `ClinicalContext.Assertion`. | **PASS** |
| **Gate #39** | **Investigation integrity & `"prior to"` temporality:** `CBC` proposed with fabricated `Specimen="whole blood"`, cross-section CT date `Timing="23/11/2026"`, and `Status="final"`; `"Serum Creatinine prior to Cycle 1 Day 1"` tested for temporal direction | `synthetic_adversarial_modification` | `CBC` stripped of `Specimen` and `Timing`, downgraded from `final` to `preliminary`; `Serum Creatinine` remains `new_order` (`newly_ordered`, `future`); narrative `CT` and `NGS Panel` retain verified `historical`/`final`. | **PASS** |
| **Gate #40** | **Quarantine preservation & zero-PHI logging:** Valid entities mixed with `HallucinatedMiracleCure` and `HallucinatedFullBodyPetMri` under sentinel patient markers | `synthetic_adversarial_modification` | Ungrounded entities rejected (`RejectedEntitiesCount == 2`), preserved through `ClinicalReview.Apply` in `ValidationSummary.Audit.QuarantinedFacts`; `0` PHI or candidate strings in logs. | **PASS** |
| **Gate #41** | **Unordered token-scatter entity attack:** `"oral contrast renal scan"` proposed across scattered tokens in `"Hold oral Metformin; contrast CT chest performed; baseline renal function stable"` | `synthetic_adversarial_modification` | `VerifyOrAnchorPhrase` rejects unordered/non-coordinated token scatter; pure hallucination candidate throws `422 AZURE_INVALID_EVIDENCE`. | **PASS** |
| **Gate #42** | **PostgreSQL schema drift preflight & read fail-closed:** Legacy pre-`V0010` schema missing `origin` / `inference_execution_ledger` | Isolated PostgreSQL `cx_audit_test` | `ExtractionWorkflow` throws `StorageSchemaIncompatibleException` **before** invoking Foundry (`FoundryCalls == 0`); `GetExtractionAsync` throws instead of returning silent `null`; applying `V0010` recovers historical reads (`0` calls). | **PASS** |
| **Gate #43** | **Post-inference DB write failure & duplicate delivery:** `FaultInjectingSqlRepository` fails first `SaveExtractionAsync` after Foundry returns HTTP 200 | Isolated PostgreSQL `cx_audit_test` | Attempt 1 stages encrypted candidate in `inference_execution_ledger` (`PERSISTENCE_FAILED`, `FoundryCalls == 1`); Attempt 2 recovers from staged payload (`RecoveredFromStagedResponse == true`, `FoundryCalls == 1`); Attempt 3 returns persisted `extractionId` (`FoundryCalls == 1`). | **PASS** |
| **Gate #44** | **Mid-inference worker crash (`UNKNOWN_OUTCOME`):** Expired `IN_FLIGHT` lease in `inference_execution_ledger` | Isolated PostgreSQL `cx_audit_test` | Redelivery throws `409 MANUAL_RECONCILIATION_REQUIRED` (`FoundryCalls == 0`), preventing blind re-billing of an indeterminate cloud request. | **PASS** |

---

## 2. Independent Stage 16 Held-Out Clinical Evaluation (Requirements 45–50)

Without modifying the frozen Stage 15 35-case benchmark (`0` diffs on `docs/APOLLO_STAGE15_*`, `held_out_cases.json`, and `sealed_final_cases.json`), [Stage16HeldOutClinicalEvaluationTests.cs](file:///d:/AI%20Extraction/backend/tests/Stage16HeldOutClinicalEvaluationTests.cs) evaluates a separate **10-case multi-domain synthetic suite** (`S16-01`..`S16-10`: outpatient cardiology/metabolic, inpatient discharge, AML induction, GI oncology `mFOLFOX6 + Bevacizumab q14d`, breast oncology `q21d`, allergies/discontinued/historical/held, conditional orders, radiology + NGS pathology, Indian brand names + `OD`/`BD`, and negations in long narrative notes).

> [!NOTE]
> **Dataset Classification:** Synthetic engineering evaluation benchmark (`0` paid Foundry calls; not independently clinician-adjudicated real-patient ground truth). Full machine-readable output: [stage16-heldout-evaluation-scorecard.json](file:///d:/AI%20Extraction/docs/stage16-evidence/stage16-heldout-evaluation-scorecard.json).

### Quantitative Scorecard (Explicit Numerators & Denominators)

| Metric | Medications (`N = 22` reference entities) | Investigations (`N = 15` reference entities) | Notes |
| :--- | :---: | :---: | :--- |
| **Entity Recall** | `22 / 22` (**`100.00%`**) | `15 / 15` (**`100.00%`**) | `0` omitted entities |
| **False Positive Entities** | **`0`** | **`0`** | `0` unsupported entities accepted |
| **Per-Attribute Grounding Accuracy** | `110 / 110` (**`100.00%`**) | — | Evaluated across `strength`, `dose`, `route`, `frequency`, `duration` (`22 * 5 = 110`) |
| **Clinical Assertion Accuracy** | `22 / 22` (**`100.00%`**) | `15 / 15` (**`100.00%`**) | Includes `allergy`, `negated`, `discontinued`, `held`, `historical`, `conditional`, `current_medication`, `new_order` |
| **Complete Medication Instruction Exact Match** | `22 / 22` (**`100.00%`**) | — | Requires simultaneous exact match on all 5 posology fields + `assertionStatus` |
| **Investigation Completion Status Accuracy** | — | `15 / 15` (**`100.00%`**) | `final` vs `preliminary` vs `unknown` |
| **Investigation Timing Accuracy** | — | `15 / 15` (**`100.00%`**) | Includes `"prior to Cycle 1 Day 1"`, `"before treatment initiation"`, `"05/12/2026"` |
| **Verbatim Evidence Span & Offset Validity** | `22 / 22` (**`100.00%`**) | `15 / 15` (**`100.00%`**) | Exact UTF-16 `source[Start..End] == Quote` |
| **Exact Terminology Coverage (Reported Separately)** | `7 / 22` (**`31.82%`**) | `5 / 15` (**`33.33%`**) | Correctly abstains (`MatchedCode = null`) on Indian brands (`Thyronorm`, `Ecosprin`, `Cilnidipine`), salt/ester differences, and oncology terms outside local snapshot |

---

## 3. Full Test Suite Execution Summary

| Verification Suite | Command / Runner | Total | Passed | Failed | Skipped | Paid Foundry Calls |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: |
| **Backend Solution Build (Debug & Release)** | `dotnet build AIExtraction.slnx -c Debug / -c Release` | 2 configs | 2 | `0` (`0` warnings) | 0 | `0` |
| **Backend xUnit Suite (Incl. Stage 8–16 & Postgres)** | `dotnet test Apollo.Backend.Tests.csproj` | `368` | **`355`** | **`0`** | `13` (live cloud opt-in) | `0` |
| **Frontend Angular Unit Tests (Vitest)** | `npx ng test --watch=false` | `56` | **`56`** | **`0`** | `0` | `0` |
| **Frontend Production Bundle** | `npm run build` | 1 | 1 | `0` | 0 | `0` |
| **Playwright Live Chromium E2E Suites** | `stage16-clinical-truthfulness`, `model-provenance`, `queue-page-size` | `3` suites (`19` checks) | **`19`** | **`0`** | `0` | `0` |
| **Headless Postman CLI API Suite (9 Folders)** | `Run-Apollo-Postman-Tests.ps1` | `34` req / `41` assertions | **`41`** | **`0`** | `0` | `0` |
