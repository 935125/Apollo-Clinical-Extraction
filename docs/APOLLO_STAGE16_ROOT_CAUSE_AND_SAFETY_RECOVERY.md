# APOLLO STAGE 16 — ROOT CAUSE ANALYSIS & SAFETY RECOVERY

## 1. Executive Summary

Prior to Stage 16, an independent clinical safety and integration audit of `ClinicalResultValidator.MapResilient(...)` in [ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs) reproduced **eight critical clinical integrity, persistence, retry-billing, and frontend truthfulness regressions (Failures A–H)** along the production EMR execution path (`EmrConsumer` -> `ExtractionWorkflow.ExtractEmrNoteAsync`), despite a passing unit test suite on strict `Map(...)`.

Stage 16 reconstructed the validation, persistence, execution-ledger, and UI presentation layers directly on the production EMR path without triggering **any** billable Microsoft Foundry calls (`0` live calls), replaying Service Bus messages, or altering historical clinical records.

> [!IMPORTANT]
> **Forensic Provenance Discipline:** Throughout Stage 16, every test artifact is labeled by its exact provenance class recorded in [wave0-baseline-reproduction.json](file:///d:/AI%20Extraction/docs/stage16-evidence/wave0-baseline-reproduction.json):
> - `v39` clinical source note (`note_id = 7b83e7bc-c817-4284-9306-8318b107adbb`, `version = 39`): **`genuine_persisted_source_note`** in PostgreSQL `cx_platform.emr_note_versions`.
> - `v39` 22-entity candidate payload: **`reconstructed_historical_candidate`** (historically, `EnableSyntheticDiagnosticCapture` was `false`, so only 3 rejection rule IDs were logged in `task-4462.log`).
> - Adversarial test payloads (Scenarios B–E, Gates #36–#41): **`synthetic_adversarial_modification`**.
> - `v41` repeated billing & PostgreSQL `42703` incident (`event_id = d05e0f2d-9a6f-478a-a0a4-c7441df46c38`): **`genuine_persisted_database_state_and_log`**.

---

## 2. Architecture of the Pre-Stage-16 Regression vs Stage 16 Recovery

```mermaid
flowchart LR
    subgraph PreStage16["Pre-Stage-16 Defective EMR Path"]
        A1["Foundry GPT-6.1 Sol JSON"] --> B1["Separate Permissive MapResilient()"]
        B1 --> C1["Unchecked Posology & Assertions"]
        C1 --> D1["ClinicalReview.Apply() Erases Warnings"]
        D1 --> E1["SqlExtractionRepository (42703 Schema Drift)"]
        E1 --> F1["Service Bus Redelivery -> 4x Paid Foundry Calls"]
    end

    subgraph Stage16["Stage 16 Unified Fact-Level & Ledger Path"]
        A2["Schema Preflight Check"] --> B2["Durable Ledger Claim + Encrypted Stage"]
        B2 --> C2["Unified ValidateAndMapCore(stage16-fact-v1)"]
        C2 --> D2["Append-Only ClinicalReview.Apply()"]
        D2 --> E2["V0010 Compatible PostgreSQL Write"]
        E2 --> F2["Canonical Angular Assertion & Partial Pill"]
    end
```

---

## 3. Root Cause Matrix (Failures A–H) & Verified Remediations

| Failure ID | Clinical / Engineering Defect | Root Cause in Pre-Stage-16 Code | Stage 16 Engineering Fix | Verification Gate |
| :--- | :--- | :--- | :--- | :--- |
| **Failure A** | **Cross-drug dose contamination** (`5-FU` bolus/infusion dose & `PO` route accepted on `Bevacizumab`; sibling `Oxaliplatin`/`Leucovorin` doses wiped) | Old `MapResilient` passed candidate fields straight through without entity-local `AttributeBounds` checks; `ClinicalReview.Apply` ran `IsComplex(m.Evidence.Quote)` on the whole multi-drug sentence instead of the entity-local clause. | Unified `ValidateAndMapCore` enforces `FoundryClinicalSupport.AttributeBounds` per medication; `ClinicalReview.Apply` scopes complexity to `entityLocalClause` and preserves verified single relative IV doses (`5 mg/kg`). | `Gate36_CrossDrugContamination` (`PASS`) |
| **Failure B** | **Fabricated attributes on verbatim drug** (`Capecitabine` accepted with `999 mg`, `500 mg`, `IV`, `every 4 hours`, `12 months`, `injection`, `grapefruit juice`) | Old `MapResilient` verified only `med.Name` + `med.Evidence.Quote` and skipped per-field lexical grounding while `BuildValidationDimensions` checked only missing-dose flags. | Every attribute (`strength`, `dose`, `doseUnit`, `route`, `frequency`, `duration`, `formulation`, `instructions`) is verified against the medication's own local span; unsupported fields are stripped to `null`, flagged `PARTIAL_FACT_QUARANTINED`, and recorded in `QuarantinedFacts`. | `Gate37_FabricatedAttributesOnVerbatimCapecitabine` (`PASS`) |
| **Failure C** | **Inactive / conditional / allergy medication promoted to active** + section mis-segmentation | Old `MapResilient` used `context.SegmentSections` instead of `ClinicalSectionDetector.Detect` (mis-segmenting `DISCONTINUED MEDICATIONS:` under `ALLERGIES`) and accepted raw `m.AssertionStatus` when `sourceAssertion` was `historical` or `conditional`. | Both `Map` and `MapResilient` use `ClinicalSectionDetector.Detect`; authoritative assertion overrides reconcile `allergy`, `negated`, `discontinued`, `held`, `historical`, and `conditional` mentions deterministically. | `Gate38_InactiveAndConditionalMedications` (`PASS`) |
| **Failure D** | **Investigation integrity & `"prior to"` bug** (`CBC` accepted with `Specimen="CSF"`, CT's `Timing="23/11/2026"`, `Status="final"`; `"Serum Creatinine prior to Cycle 1 Day 1"` marked `historical`) | Old `MapResilient` skipped `Supported(specimen)`, `SupportedInvestigationTiming`, and `HasResult` checks on `status="final"`; `ClinicalAssertionClassifier` matched bare `\bprior\b` on future `"prior to Cycle 1"`. | Enforced `SupportedInvestigationSpecimen`, same-section non-diagnostic `SupportedInvestigationTiming`, `HasResult` verification for `status="final"`, and `\bprior(?!\s+to\b)` vs future prerequisite cues in [ClinicalAssertionClassifier.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalAssertionClassifier.cs). | `Gate39_InvestigationIntegrity` (`PASS`) |
| **Failure E** | **Quarantine & completeness warnings erased** + unordered token-scatter anchoring | `ClinicalReview.Apply` called `BuildValidationDimensions(..., [], [])`, overwriting `ValidationSummary` and discarding `quarantinedWarnings`; `TryAnchorEntity` matched scattered tokens anywhere in a quote. | Replaced `TryAnchorEntity` with contiguous/bounded coordinated `VerifyOrAnchorPhrase`; made `ClinicalReview.Apply` append-only over `ValidationSummary.Audit` and `QuarantinedFacts`. | `Gate40_And_Gate41_QuarantinePreservation` (`PASS`) |
| **Failure F** | **PostgreSQL `cx_platform` `42703` schema drift & silent `null` reads** on `v27`/`v33` | `Persistence:AutoMigrate=false` left `cx_platform` missing columns added in `SqlExtractionRepository`; `GetExtractionAsync` caught `PostgresException 42703` and returned `null`. | Added idempotent migration [V0010__stage16_schema_recovery_and_inference_ledger.sql](file:///d:/AI%20Extraction/backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql), applied to `cx_platform` after `pg_dump` backup, added `VerifySchemaCompatibilityAsync`, and threw `StorageSchemaIncompatibleException` (`503`) on `42703`/`42P01`. | `Gate42_DatabaseSchemaIncompatibility` (`PASS`) |
| **Failure G** | **4x repeated paid Foundry inference on `v41`** after `503 PERSISTENCE_FAILED` | `ExtractionWorkflow` called Foundry before checking DB schema compatibility and discarded the valid Foundry response when PostgreSQL write threw `42703`, causing Service Bus redelivery to re-bill Foundry 4 times. | Added pre-inference schema gate (`0` calls on drift) and AES-256-GCM encrypted staging in `inference_execution_ledger` ([InferenceExecutionLedger.cs](file:///d:/AI%20Extraction/backend/Storage/InferenceExecutionLedger.cs)) so post-inference persistence retries replay the staged candidate with `0` Foundry calls. | `Gate43_And_Gate44_PostInferencePersistenceFailure` (`PASS`) |
| **Failure H** | **Angular UI assertion contradiction** (`Capecitabine` shown as `Current medication`, `Serum Creatinine` shown as `Historical`) | [clinical-queue.html](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.html) bound to regex `clinicalContext.assertion` before canonical `med.assertionStatus`, and [clinical-queue.ts](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.ts) checked `ctxAssertion` before `inv.assertionStatus`. | Reconciled backend `Context(...)` with validated `assertionStatus`, made `medicationAssertionDisplay(med)` and `investigationOrderIntent(inv)` canonical-first in Angular, and added compact `Partial · Verify against note` pill. | Angular Vitest (`56/56 PASS`) |

---

## 4. Non-Negotiable Rule Compliance Summary

- **Billable Microsoft Foundry API calls executed during Stage 16:** `0`
- **Historical Azure Service Bus messages replayed:** `0`
- **Historical PostgreSQL rows deleted or overwritten:** `0` (`72` runs, `173` medications, `206` investigations, `121` quarantine items, `26` EMR links preserved identically before and after `V0010`)
- **Stage 15 frozen benchmark files modified:** `0`
- **Raw clinical text, PHI/PII, or model payloads written to logs:** `0`
