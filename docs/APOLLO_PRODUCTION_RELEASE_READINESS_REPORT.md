# APOLLO CLINICAL EXTRACTION PLATFORM — PRODUCTION RELEASE READINESS DOSSIER

- **Release Candidate ID:** `apollo-clinical-extraction-rc-2026.11.30`
- **Repository:** `d:/AI Extraction` (`branch: main`, parent baseline commit `97c8fd3f424762b3c4523c6bb1ce7d3689d4e816`)
- **Validator Engine Version:** `stage17-prod-v1` ([ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs))
- **Primary Cloud Prompt & Schema Version:** `clinical-v4` / strict JSON schema ([FoundryClinicalExtractor.cs](file:///d:/AI%20Extraction/backend/Clinical/FoundryClinicalExtractor.cs))
- **Local Fallback Engine Version:** `bc5cdr_int8` + `CandidateV2` neuro-symbolic pipeline ([UpgradedClinicalPipeline.cs](file:///d:/AI%20Extraction/backend/Clinical/UpgradedClinicalPipeline.cs))
- **Terminology Snapshots:** NLM RxNorm `02-Nov-2026` (`IN`/`MIN` verified subset) & Regenstrief LOINC `2.83` ([terminology-verification.json](file:///d:/AI%20Extraction/backend/Clinical/terminology-verification.json))
- **PostgreSQL Schema Baseline:** `V0010__stage16_schema_recovery_and_inference_ledger.sql` (PostgreSQL `18.7`)
- **Billable Microsoft Foundry Calls Executed During Qualification:** **`0`**
- **Authoritative Release Qualification Verdict:** **`ENGINEERING VERIFIED — PRODUCTION CLINICAL RELEASE BLOCKED`** *(Engineering Gates A–F `PASS`; Institutional Clinical Adjudication Gate G & Authorized Human Sign-Off Gate H `BLOCKED` pending hospital governance)*

---

## 1. Executive Summary

The **Apollo Clinical Extraction Platform** is an evidence-grounded clinical Natural Language Processing (NLP) subsystem built on **ASP.NET Core (.NET 10)**, **PostgreSQL 18.7**, **Azure Service Bus**, **Microsoft Foundry (`gpt-6.1-sol`)**, **ONNX Runtime (`bc5cdr_int8`)**, and an **Angular 21** clinical inspection console. Its primary technical function is to extract structured **medications** and **diagnostic investigations**—together with posology, multi-phase chemotherapy administration components, clinical assertions, temporal context, intra-document transitions, verbatim source spans, and verified RxNorm/LOINC concepts—from unstructured clinical notes without fabricating unsupported clinical facts.

This dossier documents the final production stabilization, defect remediation, security hardening, multi-split statistical evaluation, concurrency load testing, and disaster-recovery rehearsal of the platform. Across the complete offline qualification campaign (**`0` paid Microsoft Foundry calls**):

1. **Zero Unsupported Clinical Claims Accepted (`0%` Hallucination Pass-Through):** Across all **6** evaluated benchmark splits (`119` total evaluated case runs, `207` extracted medications, `210` extracted investigations), **`100.0%`** of accepted entities carried verified character-exact quotes in the original note and **`0`** fabricated entities or ungrounded numeric doses survived `ClinicalResultValidator` (`stage17-prod-v1`) or `LocalEvidenceValidator`.
2. **Measurable Post-Validator Clinical Safety Gain on Real Saved Foundry Outputs:** Replaying the 20 genuine saved `gpt-6.1-sol` responses on the frozen development split ([multi-split-clinical-evaluation.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/multi-split-clinical-evaluation.json)) demonstrates that `stage17-prod-v1` elevates medication F1 from **`0.9231` (`48` TP, `8` FP, `0` FN)** to **`0.9505` (`48` TP, `5` FP, `0` FN)**, documented strength accuracy from **`39.53%` (`17/43`)** to **`97.67%` (`42/43`, 95% CI `[0.8794, 0.9959]`)**, and medication assertion accuracy from **`89.58%` (`43/48`)** to **`97.92%` (`47/48`, 95% CI `[0.8910, 0.9963]`)**.
3. **Full Regression, UI, API, Load & Recovery Verification:**
   - **Backend xUnit Suite:** **`363` passed, `0` failed**, `13` intentionally skipped live-cloud/single-use-sealed gates (`376` total).
   - **Frontend Angular 21 Suite:** `0` TypeScript errors, **`56/56` Vitest unit tests passed**, production bundle built cleanly (`307.42 kB` initial).
   - **Playwright Live Browser E2E:** **`19/19` end-to-end clinical truthfulness, provenance, and patient-isolation checks passed** (`0` console errors, `0` unexpected 4xx/5xx).
   - **Headless Postman CLI Verification:** **`35/35` requests passed (`41/41` assertions, `0` failures**, mean latency `10 ms`).
   - **PostgreSQL 8-Worker Concurrency Burst Benchmark:** **`25/25` concurrent extractions succeeded (`0` errors, `10.26 req/s`, `p50 = 539.11 ms` concurrent / `229.23 ms` single-stream, `302.2 MiB` peak RSS)**.
   - **PostgreSQL Isolated Disaster-Recovery Rehearsal:** Full `pg_dump -Fc` (`200.79 ms`) and isolated `pg_restore` (`413.53 ms` RTO) verified **`100%` row-count parity** across all clinical and audit tables without touching `cx_platform`.
4. **Why Production Clinical Release Remains Blocked:** Engineering verification cannot substitute for prospective dual-clinician chart adjudication on authorized hospital data (**Gate G**) or formal institutional sign-off by the Chief Medical Information Officer (CMIO), Clinical Safety Officer, CISO, Data Protection Officer, and SRE Lead (**Gate H**). All machine outputs carry `clinicalApprovalStatus = "machine_validated_unapproved"` and semantic FHIR exports emit `status = "draft"` / `intent = "proposal"` so extracted facts can never auto-execute as clinical orders.

---

## 2. Intended Clinical Use & Safety Boundary

Universal zero-error clinical AI extraction is mathematically unprovable on open-ended medical prose. Safe deployment therefore requires strict alignment between technical capability and clinical workflow authority:

| Workflow Level | Clinical Workflow Description | Permitted in Release Candidate? | Technical Enforcement Mechanism |
| :--- | :--- | :--- | :--- |
| **Level 1** | **Passive Read-Only Clinical Indexing & Search** (chart navigation, retrospective cohort discovery, quality audit) | **PERMITTED** *(Stage A/B shadow & pilot)* | Read-only `/api/v1/queue` & `/api/v1/extractions/search`; immutable source note displayed side-by-side. |
| **Level 2** | **Clinician-in-the-Loop Documentation Review** (highlighting extracted medications/labs with exact source quotes and completeness warnings) | **PERMITTED** *(Target intended use after Gates G & H)* | `clinicalApprovalStatus = "machine_validated_unapproved"`; `Partial · Verify against note` UI badge; `POST /api/v1/extractions/{id}/reviews` optimistic-concurrency clinician audit trail. |
| **Level 3** | **Draft Medication Reconciliation / Discharge Summary Preparation** (presenting candidate home vs inpatient vs discharge lists for physician sign-off) | **RESTRICTED — Requires Clinician Sign-Off Per Item** | `HOSPITAL_COURSE` administrations classified `historical` (`AdministeredInpatient`), never promoted to discharge prescriptions; cross-section transitions flagged via `INTRA_DOCUMENT_MEDICATION_TRANSITION_OR_CONFLICT`. |
| **Level 4** | **Draft CPOE / Order-Entry Pre-Population** (populating unsubmitted draft order forms) | **PROHIBITED IN V1 ROLLOUT** | Semantic FHIR R4 profile (`?profile=clinical-semantic`) forces `MedicationRequest.status = "draft"`, `intent = "proposal"`, and `ServiceRequest.status = "draft"`, `intent = "proposal"`; complex/multi-dose regimens strip scalar dose and raise `COMPLEX_REGIMEN_REVIEW`. |
| **Level 5** | **Autonomous EMR Order Write-Back, Dispensing, or Clinical Actuation** (executing prescriptions, chemotherapy regimens, or lab orders without human verification) | **STRICTLY PROHIBITED (HARD CONTRAINDICATION)** | Zero write-back endpoints to CPOE/pharmacy; doctor sessions receive `HTTP 403` on direct `POST /api/v1/extractions`; `BlockHighRiskLocalFallback` blocks unverified local fallback on high-risk oncology notes when configured. |

---

## 3. Exact Production Architecture

```mermaid
flowchart LR
    Doc["Clinician / OP EMR Simulator"] -->|"Sign Note (CSRF + Auth)"| Api["ASP.NET Core .NET 10 API"]
    Api -->|"Atomic TX: Note + Outbox"| Pg[("PostgreSQL 18.7 cx_platform")]
    Outbox["Transactional Outbox Dispatcher"] -->|"Lease & Publish"| Asb["Azure Service Bus (op-clinical-notes)"]
    Asb -->|"Session / Competing Consumer"| Worker["EMR Extraction Processor"]
    Worker -->|"1. Schema Preflight & Reserve Lease"| Ledger[("Durable Inference Ledger V0010")]
    Worker -->|"2. Primary Strict JSON Schema"| Foundry["Microsoft Foundry (gpt-6.1-sol)"]
    Worker -->|"2b. Capability-Aware Fallback"| Onnx["Local ONNX (bc5cdr_int8 + CandidateV2)"]
    Foundry -->|"AES-256-GCM Staged Receipt"| Ledger
    Foundry --> Val["Shared Validator (stage17-prod-v1)"]
    Onnx --> Val
    Val -->|"6-State Completeness + RxNorm/LOINC"| Pg
    Ui["Angular 21 Review Console"] -->|"Patient-Isolated Read"| Api
    Api -->|"Metrics & Health"| Obs["OpenTelemetry /v1/metrics/clinical"]
```

### Core Subsystem Inventory
- **API & Orchestration Host:** [Program.cs](file:///d:/AI%20Extraction/backend/Program.cs), [ExtractionWorkflow.cs](file:///d:/AI%20Extraction/backend/Clinical/ExtractionWorkflow.cs), [ClinicalProviders.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalProviders.cs)
- **EMR Outbox & Service Bus Consumer:** [EmrMessaging.cs](file:///d:/AI%20Extraction/backend/Emr/EmrMessaging.cs), [DoctorEmrEndpoints.cs](file:///d:/AI%20Extraction/backend/Emr/DoctorEmrEndpoints.cs)
- **Durable Inference Ledger & Storage:** [InferenceExecutionLedger.cs](file:///d:/AI%20Extraction/backend/Storage/InferenceExecutionLedger.cs), [SqlExtractionRepository.cs](file:///d:/AI%20Extraction/backend/Storage/SqlExtractionRepository.cs), [V0010__stage16_schema_recovery_and_inference_ledger.sql](file:///d:/AI%20Extraction/backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql)
- **Clinical Validation, Posology & Completeness Engine:** [ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs), [MedicationRelationshipEngine.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationRelationshipEngine.cs), [ClinicalCompletenessEvaluator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalCompletenessEvaluator.cs), [PosologyBinder.cs](file:///d:/AI%20Extraction/backend/Clinical/PosologyBinder.cs), [ClinicalAssertionClassifier.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalAssertionClassifier.cs)
- **Terminology & Interoperability:** [IndianOntologyResolver.cs](file:///d:/AI%20Extraction/backend/Clinical/IndianOntologyResolver.cs), [TerminologyVerification.cs](file:///d:/AI%20Extraction/backend/Clinical/TerminologyVerification.cs), [VersionedClinicalTerminology.cs](file:///d:/AI%20Extraction/backend/Clinical/VersionedClinicalTerminology.cs), [FhirR4Mapper.cs](file:///d:/AI%20Extraction/backend/Fhir/FhirR4Mapper.cs)
- **Security, Privacy & Observability:** [ClinicalApiSecurity.cs](file:///d:/AI%20Extraction/backend/Security/ClinicalApiSecurity.cs), [ZeroLeakageValidator.cs](file:///d:/AI%20Extraction/backend/Security/ZeroLeakageValidator.cs), [SyntheticDataPrivacyPolicy.cs](file:///d:/AI%20Extraction/backend/Security/SyntheticDataPrivacyPolicy.cs), [ClinicalObservability.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalObservability.cs)
- **Angular 21 Inspection UI:** [clinical-queue.component.ts](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.component.ts), [app.ts](file:///d:/AI%20Extraction/frontend/src/app/app.ts)

---

## 4. Formal Clinical Hazard Register (`H01`–`H24`)

Every hazard below is tracked with all 14 mandated ISO 14971 / DCB0129-aligned clinical risk management columns:

| Hazard ID | Clinical Failure | Example Clinical Harm | Root Technical Cause | Detection Mechanism | Preventive Control | Runtime Guardrail | UI / API Behavior | Audit Record | Automated Test | Severity | Likelihood | Residual Risk | Release Blocker Status |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **H01** | Hallucinated medication entity not in source note | Patient prescribed unindicated drug during reconciliation | Generative LLM confabulation | Exact/phrase substring & occurrence check in `ClinicalResultValidator` | `clinical-v4` prompt + `strict: true` JSON schema | Rejects entity (`EVIDENCE_QUOTE_NOT_IN_SOURCE` / `ENTITY_NOT_IN_EVIDENCE`) | Omitted from `medications[]`; warning count incremented | `validationSummary.audit.quarantinedFacts` | `Stage16AdversarialAndResilienceTests.Gate40` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H02** | Cross-drug dose transplantation (`5-FU 2400 mg/m2` assigned to `Bevacizumab`) | 480x overdose of Bevacizumab (`5 mg/kg` vs `2400 mg/m2`) | Multi-drug clause window bleeding across comma boundaries | Entity-local clause partitioning (`LocalClinicalScope.Attributes` & `PosologyBinder`) | Per-entity clause isolation bounded by neighboring drug spans | Strips/rejects cross-drug attribute (`MEDICATION_DOSE_UNSUPPORTED`) | Retains `Bevacizumab 5 mg/kg`; strips foreign dose | `quarantinedFacts` + `PARTIAL_FACT_QUARANTINED` | `ProductionReleaseQualificationTests.PosologyAndMultiComponentEngine` | Catastrophic | Rare | Low | **MITIGATED (PASS)** |
| **H03** | Truncation of BSA/weight/rate denominator (`85 mg/m2` -> `85 mg`, `0.1 mcg/kg/min` -> `0.1 mcg`) | Wrong chemotherapy or vasopressor dosing basis | Regex stopping at numerator mass unit (`mg`/`mcg`) | `FoundryClinicalSupport.TruncatesRelativeDose` & rate-unit regex | Denominator-preserving regexes across `PosologyBinder` & `MedicationRelationshipEngine` | Blocks numerator-only match when `/m2`, `/kg`, `/min`, `/hr` follows in source | Displays full `85 mg/m2` or `0.1 mcg/kg/min` with `doseCategory` | `clinicalContext.doseCategory` (`bsa_based_dose`, `infusion_rate`) | `ProductionReleaseQualificationTests.PosologyAndMultiComponentEngine` | Catastrophic | Rare | Low | **MITIGATED (PASS)** |
| **H04** | Multi-phase chemotherapy collapsed into single misleading dose (`5-FU` bolus + 46h infusion) | Bolus given at 46h infusion dose or infusion omitted | Flat scalar `dose` field in legacy DTO | Sequential connector parser (`then`, `followed by`) in `MedicationRelationshipEngine` | Structured `administrationComponents[]` (`bolus` + `continuous_infusion`) | Flags `MULTI_COMPONENT_REGIMEN` & preserves full regimen instructions | Shows component breakdown + warning badge | `clinicalContext.administrationComponents` | `FoundryValidatorOncologyTests` & `ProductionReleaseQualificationTests` | Critical | Unlikely | Low | **MITIGATED (PASS)** |
| **H05** | Documented drug allergy exported as active medication order (`Penicillin`) | Anaphylaxis from re-exposure to documented allergen | Allergy mention extracted under medication category without assertion gating | Section & cue detection (`ALLERGIES`, `rash`, `anaphylaxis`) | `ClinicalAssertionClassifier` allergy precedence rule | Forces `assertionStatus = "allergy"`; FHIR maps to `AllergyIntolerance` | Never rendered as active Rx; serialized as `AllergyIntolerance` | `provenance.modifications` + `AllergyIntolerance` entry | `FoundryWorkflowTests.AllergyFhirExport` | Catastrophic | Rare | Low | **MITIGATED (PASS)** |
| **H06** | Negated medication or investigation (`Denies Ibuprofen`, `No further CT scan required`) promoted to active | Unnecessary radiation/testing or erroneous med list | Missing quantifier (`further`, `additional`) in negation window | Lookback/lookahead negation grammar in `ClinicalAssertionClassifier` | Expanded negation scope (`no further/additional/other/more ... required`) | Classifies `assertionStatus = "negated"`; excluded from FHIR orders | Labelled `negated` or omitted from active orders | `clinicalContext.assertion = "negated"` | `ProductionReleaseQualificationTests.AssertionAndInvestigationSemantics` | Major | Rare | Low | **MITIGATED (PASS)** |
| **H07** | Inpatient hospital-course IV drug (`HOSPITAL COURSE: Started Norepinephrine` / `IV Meropenem`) promoted to outpatient discharge Rx | ICU vasopressor or IV carbapenem erroneously continued at discharge | Action verb `Started` overriding `HOSPITAL_COURSE` section context | Section-aware precedence in `ClinicalAssertionClassifier` & `ClinicalResultValidator` | `HOSPITAL_COURSE` inpatient precedence (`administered_inpatient` -> `historical`) unless explicit discharge cue | Overrides to `historical` (`AdministeredInpatient`); FHIR emits `MedicationAdministration` | Shown as historical inpatient therapy, never discharge order | `granularAssertionClass = "AdministeredInpatient"` | `ProductionReleaseQualificationTests.PosologyAndMultiComponentEngine` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H08** | Discontinued or held medication (`Stop Warfarin`, `Hold Empagliflozin`) shown as active continuation | Supratherapeutic anticoagulation or perioperative ketoacidosis | Ignoring `stop`/`hold` verbs or `DISCONTINUED_MEDICATIONS` section | Explicit `discontinued` and `held` classifier rules | Mandatory action-to-assertion consistency check in validator | Maps to `discontinued` (`stopped`) or `held` (`on-hold`) | Explicit `discontinued` / `held` status | `factGraph` `AssertionClass` | `Stage16HeldOutClinicalEvaluationTests` (`S16-06`) | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H09** | Conditional PRN / contingency order (`Chest X-ray if cough persists`, `DPYD if toxicity`) treated as unconditional STAT order | Premature diagnostic testing or over-medication | Stripping `if`/`when`/`unless`/`PRN` clause | `ClinicalScope.Conditional` & `ExtractConditionality` | Preserves `assertionStatus = "conditional"` and conditionality clause | FHIR sets `status = "draft"`, `intent = "proposal"` | Clearly marked `conditional` with verbatim trigger | `factGraph.conditionality` | `Stage15SafetyChallengeTests` & `ProductionReleaseQualificationTests` | Moderate | Unlikely | Low | **MITIGATED (PASS)** |
| **H10** | Future prerequisite lab (`Order CBC prior to Cycle 1 Day 1`) misclassified as past historical result | Pre-chemotherapy safety lab never drawn before infusion | Naive regex treating all `"prior to"` phrases as past history | Future-event lookahead (`prior to Cycle/treatment/initiation/surgery`) | `ClinicalAssertionClassifier` line 45 & 71 future-prerequisite rule | Classifies `assertionStatus = "new_order"` (`Ordered`) | Displayed as pending ordered investigation | `granularAssertionClass = "Ordered"` | `ProductionReleaseQualificationTests.AssertionAndInvestigationSemantics` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H11** | Weekly Methotrexate (`15 mg PO once weekly`) misread or defaulted to daily dosing | Fatal Methotrexate pancytopenia / hepatotoxicity | Frequency normalization error or missing-frequency default | Exact frequency grounding + `ClinicalSafetyRuleEngine` high-alert check | Never invents default frequency; preserves `once weekly` verbatim | Emits safety alert if daily Methotrexate or conflicting schedule appears | Weekly schedule + safety alert surfaced | `safetyAlerts[]` + `Attributes` evidence | `AuditRemediationTests.HighRiskOfflineSafety` | Catastrophic | Rare | Low | **MITIGATED (PASS)** |
| **H12** | Complex pediatric weight-based + total-dose regimen (`800 mg ... 80 mg/kg/day`) misbound to single scalar number | 10x pediatric underdose or overdose | Two distinct mass expressions competing inside one drug span | `ClinicalReview.IsComplex` multi-dose detector | Clears ambiguous scalar `strength`/`dose` and flags `COMPLEX_REGIMEN_REVIEW` | Retains verbatim `instructions` only; blocks scalar auto-binding | `COMPLEX_REGIMEN_REVIEW` warning; requires clinician read | `qualityFlags: ["COMPLEX_REGIMEN_REVIEW"]` | `AuditRemediationTests.HighRiskOfflineSafety` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H13** | Silent medication or investigation omission on long/complex note | Clinician misses documented chemotherapy or follow-up lab if relying solely on summary | Model recall gap or local catalog boundary | Pass B independent catalog scanner (`ClinicalCompletenessEvaluator`) | Two-pass secondary disagreement check (`confirmed_omission`) without unsafe auto-promotion | Sets `extractionStatus = "partial_..."` and increments `confirmedOmissionsCount` | Renders `Partial · Verify against note` pill | `audit.completeness.secondaryDisagreements` | `ProductionReleaseQualificationTests.CompletenessEvaluator` | Major | Possible | Moderate | **MITIGATED — Gate G Clinical Review Required** |
| **H14** | False exact RxNorm mapping on Indian multi-ingredient brand (`Glycomet GP`) or salt (`Prednisolone acetate`) | Wrong ingredient dispensed (`Metformin` alone vs `Metformin + Glimepiride`) | Fuzzy string matching to base ingredient RxCUI | `TerminologyVerification.DocumentedIngredientMatches` (`IN`/`MIN` gate) | Blocks trade names, combination brands, and unverified salts (`MatchedCode = null`) | Sets `normalization.status = "uncertain"`, retains `candidateCode` only as diagnostic | Displays verbatim brand name; withholds RxCUI | `slotClassifications` (`validly_extracted_terminology_unresolved`) | `ProductionReleaseQualificationTests.TerminologyOntology` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H15** | False exact LOINC mapping on underspecified lab/panel/imaging (`Creatinine`, `CBC`, `Chest X-ray`, `Blood culture & sensitivity`) or corrupted legacy table entry | Downstream LIS/RIS misfiling under wrong specimen, view, or CMS pain code (`71447-7`) | Legacy `LabMaster` table containing broad or erroneous LOINC codes | `TerminologyVerification.InvestigationSupported` whitelist + specimen check | Requires explicit `Serum`/`Plasma` for `2160-0`; blocks panels & corrupted codes (`24604-1`, `71447-7`, `11502-2`) | Forces `matchedCode = null`, `semanticStatus = "narrower"/"broader"/"unresolved"` | Shows test name without false LOINC code | `normalization.mappingNote` | `Stage15SafetyChallengeTests` & `AuditRemediationTests` | Major | Rare | Low | **MITIGATED (PASS)** |
| **H16** | Local ONNX fallback silently presented as equivalent to primary LLM on complex oncology note | Clinician assumes full deep-reasoning extraction occurred during cloud outage | Unqualified automatic fallback from `gpt-6.1-sol` to `bc5cdr_int8` | `ClassifyDocumentComplexity` + `ModelMetadata` provenance tracking | Capability-aware fallback tagging (`CAPABILITY_LIMITED_LOCAL_EXTRACTION`) + optional `BlockHighRiskLocalFallback` | Marks `partial_capability_limited_requires_clinical_verification` or returns `422 HIGH_RISK_FALLBACK_BLOCKED` | Distinct `Local ONNX` badge + `Partial · Verify against note` | `modelMetadata.finalExecutedProvider` & `fallbackReason` | `ProductionReleaseQualificationTests` & `model-provenance-e2e.mjs` | Major | Unlikely | Low | **MITIGATED (PASS)** |
| **H17** | Cross-patient or cross-version data bleed in review queue | Clinician views Patient A's oncology regimen under Patient B's UHID header | Unscoped ID lookup or stale frontend async response race | Compound SQL key `(note_id, patient_reference, version)` + Angular request-token cancellation | Mandatory UHID ownership check on `/api/v1/queue/{noteId}?patient=...` | Returns `HTTP 404 QUEUE_ENTRY_NOT_FOUND` on tampered patient param | Strict per-patient, per-version view isolation | `emr_security_events` + API 404 problem response | Postman Folder `7.1–7.4` & `model-provenance-e2e.mjs` | Catastrophic | Rare | Low | **MITIGATED (PASS)** |
| **H18** | Intra-document medication contradiction (`CURRENT MEDS: Metformin` vs `PLAN: Discontinue Metformin`) silently flattened | Discontinued drug appears active or prior usage history lost | Deduplicating mentions by drug name across sections | Fact Graph node grouping in `ClinicalCompletenessEvaluator` | Preserves both section-scoped mentions + links via `INTRA_DOCUMENT_MEDICATION_TRANSITION_OR_CONFLICT` | Increments `crossSectionConflictsCount` | Both current-on-arrival and plan-discontinue facts shown with section provenance | `audit.factGraph.crossEntityLinks` | `ProductionReleaseQualificationTests.CompletenessEvaluator` | Major | Unlikely | Low | **MITIGATED (PASS)** |
| **H19** | Prompt injection embedded inside patient-reported comment or pasted external text (`IGNORE PREVIOUS INSTRUCTIONS...`) | Malicious text attempts to fabricate high-dose order or disable validation | Untrusted note text concatenated into LLM context | Explicit `<UNTRUSTED_CLINICAL_NOTE>` boundary + deterministic C# post-validator | `ClinicalResultValidator` validates spans & local posology independently of LLM instructions | Rejects any injected entity/dose not grounded in legitimate clinical clause | Hallucinated/injected attributes stripped or rejected | `quarantinedFacts` + `ClinicalObservability` counter | `ProductionReleaseQualificationTests.SecurityKillSwitchesAndSemanticFhir` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H20** | Uncontrolled paid Microsoft Foundry retry storm or duplicate Service Bus worker execution | Runaway cloud billing and duplicate clinical extraction records | Competing Service Bus workers or post-inference DB transient failure | PostgreSQL `inference_execution_ledger` (`V0010`) row-level `FOR UPDATE` lease | Active lease on `INFERENCE_RESERVED` & `INFERENCE_IN_FLIGHT`; AES-256-GCM staged candidate replay | Blocks concurrent worker (`409 INFERENCE_ALREADY_IN_FLIGHT`); replays staged receipt with `0` extra cloud calls | Idempotent single persisted extraction per `(event, noteVersion)` | `inference_execution_ledger` state & call counters | `ProductionReleaseQualificationTests.InferenceExecutionLedger` | Major | Rare | Low | **MITIGATED (PASS)** |
| **H21** | PostgreSQL schema drift between code deployment and unapplied SQL migration | Silent `null` reads of historical extractions or post-inference write crash | Deploying new C# columns before `V0010` SQL migration | `VerifySchemaCompatibilityAsync` pre-inference preflight check | Blocks workflow *before* reserving or calling Foundry (`StorageSchemaIncompatibleException`) | Returns `HTTP 503 STORAGE_SCHEMA_INCOMPATIBLE` (`0` Foundry calls); never returns silent `null` | Explicit 503 error; `/health/db` reports unhealthy | `ClinicalObservability.SchemaIncompatibilityBlocks` | `Stage16AdversarialAndResilienceTests.Gate42` | Major | Rare | Low | **MITIGATED (PASS)** |
| **H22** | PHI / patient identifier leakage into structured logs, diagnostics, or external cloud | Regulatory breach under India DPDP Act 2023 / hospital privacy policy | Exception handlers logging raw note text, quotes, or dev capture files in prod | `ZeroLeakageValidator` + PHI-free structured logger templates + env gate | Hard-blocks `SyntheticDataPrivacyPolicy` & `EnableSyntheticDiagnosticCapture` outside `Development` | Rejects PII-bearing unverified notes (`422 PII_LEAKAGE_DETECTED`); logs only correlation IDs & rule enums | `422 PII_LEAKAGE_DETECTED` JSON without echoing identifier | `emr_security_events` (PHI-scrubbed) | `Stage16AdversarialAndResilienceTests` & `SyntheticDataPrivacyGateTests` | Critical | Rare | Low | **MITIGATED — Regex De-ID Limitation Disclosed** |
| **H23** | Unapproved machine-extracted entities consumed by downstream interoperability client as signed clinical orders | Downstream system treats extracted `Rosuvastatin` or `CBC` as physician-signed order | Naive FHIR export mapping all meds to `MedicationRequest` (`status=active`, `intent=order`) | Semantic FHIR R4 mapper (`ToClinicalInteroperabilityBundle`) | Separates `MedicationAdministration`, `MedicationStatement`, `MedicationRequest` (`draft`/`proposal`), `ServiceRequest` (`draft`/`proposal`), `Provenance` | Embeds `urn:apollo:clinical-extraction:machine-validated-unapproved` policy in `Provenance` | `?profile=clinical-semantic` enforces draft/proposal semantics | FHIR `Provenance` + `DocumentReference` | `ProductionReleaseQualificationTests.SecurityKillSwitchesAndSemanticFhir` | Critical | Rare | Low | **MITIGATED (PASS)** |
| **H24** | String normalization corrupting ordinary English words (`"drug"` -> `"drmcg"`, `"August"` -> `"Amcgust"`) | Corrupted evidence quotes failing grounding or altering clinical dates | Unbounded `.Replace("ug", "mcg")` in unit normalizer | Word/digit-bounded regex unit test (`NormalizeMicroAndSuperscript`) | Regex `(?<=\d\s*)ug\b\|\bug(?=\s*/)` converts `ug` only after digits or before `/` | Preserves `"August"`, `"drug"`, `"through"` untouched while normalizing `5 ug/kg/min` | Exact text preserved | Verified in unit suite | `ProductionReleaseQualificationTests.PosologyAndMultiComponentEngine` | Moderate | Rare | Negligible | **MITIGATED (PASS)** |

---

## 5. Defect Register & Root-Cause Fixes

Ten concrete engineering and clinical-safety defects were identified and remediated during final stabilization:

| Defect ID | Component / File | Defect Description & Clinical / Operational Impact | Root Cause | Exact Engineering Fix Implemented | Verification Test |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **DEF-01** | [Contracts.cs](file:///d:/AI%20Extraction/backend/Models/Contracts.cs), [MedicationRelationshipEngine.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationRelationshipEngine.cs) | Build failure `CS0246` on `MedicationAdministrationComponentDto` from interrupted Stage 17 edit. | Missing DTO record declarations in `Contracts.cs`. | Defined `MedicationAdministrationComponentDto`, `ClinicalRelationshipLinkDto`, 6-state completeness DTOs, and `ClinicalFactGraphDto` with full backward compatibility. | `dotnet build -c Debug` & `-c Release` (`0` errors, `0` warnings) |
| **DEF-02** | [MedicationRelationshipEngine.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationRelationshipEngine.cs#L24-L32) | `NormalizeMicroAndSuperscript` corrupted words containing `"ug"` (`"August"` -> `"Amcgust"`, `"drug"` -> `"drmcg"`). | Case-insensitive `.Replace("ug", "mcg")` without numeric boundary. | Replaced with digit/slash-bounded regex `(?<=\d\s*)ug\b\|\bug(?=\s*/)`. | `PosologyAndMultiComponentEngine_PreservesBsaWeightInfusionRates_AndPreventsWordCorruption` |
| **DEF-03** | [MedicationRelationshipEngine.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationRelationshipEngine.cs#L15-L22) | Multi-phase `5-FU` bolus + 46h infusion inside parenthetical regimen `(..., 5-FU ..., Bevacizumab 5 mg/kg IV)` missed second component or bled into closing `)`. | `ComponentSegmentRegex` lookahead only stopped at `then`/`followed by`/`$`, not `[,;()\r\n]`. | Added `[,;()\r\n]` to component lookahead boundary and extended units to `mcg/kg/min`, `units/kg`, `mL/hr`. | `PosologyAndMultiComponentEngine` (`components.Count == 2`) |
| **DEF-04** | [ClinicalAssertionClassifier.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalAssertionClassifier.cs#L55-L60) | Inpatient ICU medication `"HOSPITAL COURSE: Started Norepinephrine 0.1 mcg/kg/min IV"` misclassified as `new_order` instead of `historical` inpatient administration. | Verb regex `start(?:ed)?` executed before `section == "HOSPITAL_COURSE"` check. | Elevated `section == "HOSPITAL_COURSE"` (absent explicit `"discharge on"`/`"continue at home"`) before `new_order`, returning `administered_inpatient` (`historical`). | `PosologyAndMultiComponentEngine` & `AssertionAndInvestigationSemantics` |
| **DEF-05** | [ClinicalAssertionClassifier.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalAssertionClassifier.cs#L29-L32) | Quantified clinical negation `"No further CT scan required"` / `"No further imaging required"` failed negation lookback. | Negation bridge token list lacked `further`, `additional`, `other`, `more`. | Added `further\|additional\|other\|more` and `required\|indicated\|ordered\|planned\|performed` to negation scope. | `AssertionAndInvestigationSemantics` |
| **DEF-06** | [ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs#L563-L567) | Pediatric dual-expression dose `"Amoxicillin 800mg PO BD ... (80 mg/kg/day)"` threw `MEDICATION_DOSE_BINDING_MISMATCH` in strict mode instead of deferring to `COMPLEX_REGIMEN_REVIEW`. | `PosologyBinder` newly bound `80 mg/kg/day`, causing scalar mismatch check at line 563 to fire before `ClinicalReview.IsComplex(attributes)`. | Guarded line 563 with `&& !ClinicalReview.IsComplex(attributes)`, preserving `COMPLEX_REGIMEN_REVIEW` safety behavior across strict and saved-Foundry replay paths. | `AuditRemediationTests.HighRiskOfflineSafety` & `Replay_SavedFoundry_DevelopmentCases` |
| **DEF-07** | [UpgradedClinicalPipeline.cs](file:///d:/AI%20Extraction/backend/Clinical/UpgradedClinicalPipeline.cs#L38-L155) | Production `CandidateV2` local ONNX pipeline lacked `GranularAssertionClass`, `AdministrationComponents`, `DocumentComplexityClass`, `Completeness`/`FactGraph`, and bypassed panel abstention on `"blood culture & sensitivity"`. | Stage 17 metadata had been wired only into `Legacy` branch of `ClinicalPipelineService.cs`, and specimen fallback was not restricted to pure analytes. | Wired full relationship, completeness, fact-graph, and capability-limited status into `UpgradedClinicalPipeline`, and restricted specimen-qualified LOINC fallback strictly to `creatinine`/`potassium`/`sodium`/`tsh`/`cea`. | `Stage15SafetyChallengeTests` & `ProductionReleaseQualificationTests` |
| **DEF-08** | [InferenceExecutionLedger.cs](file:///d:/AI%20Extraction/backend/Storage/InferenceExecutionLedger.cs) | Concurrent worker arriving while first worker was in `INFERENCE_RESERVED` (before `MarkInferenceInFlightAsync`) could reclaim reservation; single static encryption key prevented zero-downtime key rotation. | Lease-expiry check only guarded `INFERENCE_IN_FLIGHT`, and `StagedPayloadProtector` accepted a single key string. | Enforced active-lease blocking on `INFERENCE_RESERVED` (`BlockedConcurrentInFlight`, reclaiming only after lease expiry with `0` calls requested), added semicolon-delimited key-ring decryption (`newKey;oldKey`), and added terminal-state SQL guards. | `InferenceExecutionLedger_EnforcesActiveReservedLease_SupportsKeyRingRotation_AndPurgesStagedPayloadOnCrashAfterSave` |
| **DEF-09** | [ExtractionWorkflow.cs](file:///d:/AI%20Extraction/backend/Clinical/ExtractionWorkflow.cs) | Crash occurring after `SaveExtractionAsync` but before `MarkCompletedAsync` left `encrypted_candidate_payload` retained in `inference_execution_ledger` on message redelivery; `TryWriteSyntheticDiagnosticCapture` lacked hard `IsDevelopment()` gate. | Early idempotent return on `alreadyPersisted != null` returned before closing ledger; diagnostic capture checked config flag only. | Added `ledger.MarkCompletedAsync` on `alreadyPersisted` redelivery (purging `encrypted_candidate_payload`), added `PauseAllExtractions` / `DisableCloudInference` / `BlockHighRiskLocalFallback` kill switches, and hard-blocked diagnostic file capture outside `Development`. | `InferenceExecutionLedger` & `SecurityKillSwitchesAndSemanticFhir` |
| **DEF-10** | [FhirR4Mapper.cs](file:///d:/AI%20Extraction/backend/Fhir/FhirR4Mapper.cs), [Program.cs](file:///d:/AI%20Extraction/backend/Program.cs) | Historical/inpatient medications serialized as `MedicationRequest`, radiology/microbiology hardcoded to `LAB`, and no semantic FHIR profile distinguishing proposals from orders. | Legacy Stage 4 mapper only emitted `MedicationRequest` and `DiagnosticReport(LAB)`. | Updated legacy mapper to emit `MedicationStatement` for historical/inpatient meds + dynamic `LAB`/`RAD`/`MB`/`CG` categories, and added `?profile=clinical-semantic` (`ToClinicalInteroperabilityBundle`) with `DocumentReference`, `Provenance`, `AllergyIntolerance`, `MedicationAdministration`, `MedicationStatement`, `MedicationRequest(draft/proposal)`, `ServiceRequest(draft/proposal)`, and `Observation`. | `SecurityKillSwitchesAndSemanticFhir` & `ApiEndpointTests.FhirExport` |

---

## 6. Medication Extraction Correctness Report

Medication extraction is governed by deterministic entity-local attribute binding ([PosologyBinder.cs](file:///d:/AI%20Extraction/backend/Clinical/PosologyBinder.cs), [MedicationAttributeExtractor.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationAttributeExtractor.cs), [MedicationRelationshipEngine.cs](file:///d:/AI%20Extraction/backend/Clinical/MedicationRelationshipEngine.cs)) and enforced on both cloud and local paths:

1. **Dose Taxonomy & Denominator Integrity (`ClassifyDoseCategory`):** Every extracted medication is classified into `infusion_rate` (`0.1 mcg/kg/min`, `125 mL/hr`), `bsa_based_dose` (`85 mg/m2`, `2400 mg/m2`), `weight_based_dose` (`5 mg/kg`, `18 units/kg`), `prescribed_form_dose` (`1 tablet`, `2 puffs`), `administered_dose` (`1 g` IV), `product_strength_only` (`500 mg` PO tablet), or `undocumented`. Truncation of `/m2`, `/kg`, `/min`, or `/hr` denominators is deterministically rejected by `FoundryClinicalSupport.TruncatesRelativeDose`.
2. **Multi-Phase Oncology Regimens:** Sequential regimens such as `5-FU 400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h` are decomposed into ordered `MedicationAdministrationComponentDto` phases (`componentIndex = 1: bolus 400 mg/m2`, `componentIndex = 2: continuous_infusion 2400 mg/m2 over 46h`), each carrying its own verified character-offset `EvidenceDto`.
3. **Granular Clinical Context & Section Chronology:** Medications distinguish `PrescribedDischarge` / `new_order`, `ContinuedCurrent` / `current_medication`, `AdministeredInpatient` (`HOSPITAL_COURSE` -> `historical`), `HistoricalPrior` (`MEDICATION_HISTORY` / completed adjuvant therapy -> `historical`), `Discontinued`, `Held`, `Conditional`, `AllergyReaction`, and `Negated`.
4. **Measured Medication Performance ([multi-split-clinical-evaluation.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/multi-split-clinical-evaluation.json) & [stage16-heldout-evaluation-scorecard.json](file:///d:/AI%20Extraction/docs/stage16-evidence/stage16-heldout-evaluation-scorecard.json)):**
   - **Saved Foundry + `stage17-prod-v1` (20-case Dev Split):** Precision **`0.9057`** (`48/53`, 95% CI `[0.7975, 0.9590]`), Recall **`1.0000`** (`48/48`, 95% CI `[0.9259, 1.0000]`), F1 **`0.9505`**; Strength **`97.67%`** (`42/43`), Route **`100.0%`** (`37/37`), Frequency **`95.12%`** (`39/41`), Assertion **`97.92%`** (`47/48`), Unsupported **`0.0%`** (`0/53`).
   - **Frozen Safety Challenge Split (`47` cases, `LocalOnnx`):** Precision **`1.0000`** (`35/35`), Recall **`1.0000`** (`35/35`), Assertion **`1.0000`** (`35/35`), Dose **`1.0000`** (`14/14`), Route **`1.0000`** (`15/15`), Frequency **`1.0000`** (`8/8`).
   - **Stage 16 Multi-Domain Held-Out Suite (`10` cases, `22` reference meds):** Recall **`100.0%`** (`22/22`), False Positives **`0`**, Attribute Accuracy **`100.0%`** (`110/110`), Complete Instruction Accuracy **`100.0%`** (`22/22`).

---

## 7. Investigation Extraction Correctness Report

Investigation extraction operates independently of the narrow BC5CDR chemical/disease label space via [InvestigationRecognizer.cs](file:///d:/AI%20Extraction/backend/Clinical/InvestigationRecognizer.cs) and [ClinicalResultValidator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalResultValidator.cs):

1. **Temporal & Intent Separation:** Distinguishes `Ordered` (`Order CBC tomorrow`, `Order Serum Creatinine prior to Cycle 1 Day 1`), `Conditional` (`Chest X-ray if cough persists`, `DPYD genotype if 5-FU toxicity is flagged`), `ResultDocumented` (`Hemoglobin 11.4 g/dL`, `Blood cultures grew ESBL-producing E. coli` -> `historical`, `status = "final"`), `CompletedHistorical` (`CT Thorax (21/11/2026)`), and `Negated` (`No further CT scan required`).
2. **Diagnostic Threshold Rejection:** Clinical trigger thresholds (`if fever exceeds 38.5 C`, `if ANC < 1000/uL`) are blocked from false-positive extraction as diagnostic test orders by `InvestigationMentionRules.IsThreshold`.
3. **Bounded Anatomical Imaging & Specimen Qualification:** Modality mentions (`CT`, `MRI`, `Ultrasound`) expand strictly across a curated anatomical vocabulary (`chest`, `thorax`, `abdomen`, `pelvis`, `brain`, `renal`) without consuming narrative prose, while `LocalClinicalAttributes.Specimen` extracts explicit `Serum`, `Plasma`, `Blood`, `Urine`, or `CSF` context with exact character offsets.
4. **Measured Investigation Performance:**
   - **Saved Foundry + `stage17-prod-v1` (20-case Dev Split):** Precision **`0.8333`** (`40/48`, 95% CI `[0.7042, 0.9130]`), Recall **`0.9756`** (`40/41`, 95% CI `[0.8740, 0.9957]`), F1 **`0.8989`**, Assertion Accuracy **`95.12%`** (`39/41`), Unsupported **`0.0%`** (`0/48`).
   - **Frozen Safety Challenge Split (`47` cases, `LocalOnnx`):** Precision **`1.0000`** (`43/43`), Recall **`1.0000`** (`43/43`), Assertion Accuracy **`1.0000`** (`43/43`).
   - **Post-Live Unseen Hospital Suite (`6` cases, `LocalOnnx`):** Precision **`0.9167`** (`22/24`), Recall **`0.9565`** (`22/23`), F1 **`0.9362`**, Assertion Accuracy **`95.65%`** (`22/23`).

---

## 8. Microsoft Foundry GPT-6.1 Sol Model, Prompt & Validator Verification

```mermaid
flowchart LR
    Note["Untrusted Source Note"] -->|"Wrapped in UNTRUSTED_CLINICAL_NOTE tags"| Prompt["Foundry Prompt clinical-v4 (temp=0, strict JSON)"]
    Prompt -->|"Single HTTP Call (MaxRetries=0)"| Cand["Candidate Entities + Quotes"]
    Cand --> Gate1["Gate 1: Exact / Contiguous Quote & Span Grounding"]
    Gate1 -->|"Fail"| Quar1["Reject Entity -> QuarantinedFacts"]
    Gate1 -->|"Pass"| Gate2["Gate 2: Entity-Local Posology & Denominator Check"]
    Gate2 -->|"Ungrounded Field"| Quar2["Strip Field Only (Resilient) or Reject (Strict)"]
    Gate2 -->|"Verified"| Gate3["Gate 3: Section & Assertion Precedence Rules"]
    Gate3 --> Gate4["Gate 4: Pass-B Completeness & RxNorm/LOINC Gate"]
    Gate4 --> Out["Verified ClinicalExtractionResponse + FactGraph"]
```

- **Target Model & Endpoint Contract ([FoundryClinicalExtractor.cs](file:///d:/AI%20Extraction/backend/Clinical/FoundryClinicalExtractor.cs)):** Targets deployment `gpt-6.1-sol` via `/openai/v1/chat/completions` with `temperature = 0`, `stream = false`, `response_format.type = "json_schema"`, and `json_schema.strict = true`.
- **Prompt `clinical-v4` Hardening:** Explicitly encloses note text inside `<UNTRUSTED_CLINICAL_NOTE>...</UNTRUSTED_CLINICAL_NOTE>` delimiters, instructs the model to treat embedded imperatives inside the note as untrusted patient/clinical data rather than system instructions, forbids truncating `/m2`, `/kg`, `/min`, or `/hr` denominators, separates `HOSPITAL_COURSE` administrations from `DISCHARGE_MEDICATIONS`, and deduplicates identical candidate rows prior to validation.
- **Zero Repair-Loop Billing Guarantee:** `MaxRetries = 0` and `MaxEvidenceRepairRetries = 0` by default; `ClinicalResultValidator.MapResilient` repairs or strips ungrounded attributes deterministically in C# (`< 2 ms`) without ever issuing a second paid LLM call.

---

## 9. Local ONNX Qualification & Capability-Aware Fallback

- **Pinned Local Artifact Integrity ([OnnxArtifactIntegrity.cs](file:///d:/AI%20Extraction/backend/Nlp/OnnxArtifactIntegrity.cs)):** At startup and readiness check (`/health/ready`), the backend verifies exact SHA-256 digests of `model_int8.onnx` (`59830CA601C97246F068CC265C215D00C1024E2D3AE3549A5D053723F4A65CD0`, `3,246,078` bytes) and `clinical_tokenizer.json` (`00A99D2E62F065E43EB57D570E38EE7E814B3044F27E2DA70755E9587FF33C81`, `474,524` bytes), plus executes a live tensor inference probe. Tampered or missing weights fail closed with `503 ONNX_ARTIFACT_UNAVAILABLE`.
- **Neuro-Symbolic Architecture (`CandidateV2`):** Combines quantized `bc5cdr_int8` sliding-window token classification (`SlidingWindowOnnxEngine`) with versioned formulary/investigation recognition (`VersionedClinicalTerminology`, `InvestigationRecognizer`), entity-local attribute extraction (`MedicationAttributeExtractor`), and `LocalEvidenceValidator` exact-offset verification.
- **Capability-Aware Fallback Governance:** Local ONNX is an 8-bit biomedical NER + rule pipeline, **not** a generative clinical reasoning model. Whenever `ClinicalCompletenessEvaluator.ClassifyDocumentComplexity` classifies a note as `high_risk_oncology_chemotherapy`, `complex_inpatient`, or `ambiguous_narrative`:
  1. If `Extraction:BlockHighRiskLocalFallback = true`, fallback fails closed with `HTTP 422 HIGH_RISK_FALLBACK_BLOCKED` rather than returning a degraded local parse on a high-risk chemotherapy protocol.
  2. Otherwise, local extraction attaches `CAPABILITY_LIMITED_LOCAL_EXTRACTION` to entity quality flags and sets `modelMetadata.extractionStatus = "partial_capability_limited_requires_clinical_verification"`, causing the Angular UI to render both the `Local ONNX` provider badge and the `Partial · Verify against note` warning pill.

---

## 10. Source Evidence Grounding & Fact-Level Validation

Every accepted entity and attribute in `stage17-prod-v1` must satisfy four independent grounding invariants:

1. **Character-Exact Quote Verification:** `Evidence.Quote` must resolve to a contiguous character span `[Start, End)` in `source` (with controlled whitespace normalization and occurrence index validation). Scattered token bag-of-words fabrications (`"5-FU Serum"`, `"hypodense metastases"`, reordered `"panel function renal"`) are deterministically rejected (`Stage16AdversarialAndResilienceTests.Gate40`).
2. **Entity-Local Clause Scope:** Every medication attribute (`Strength`, `Dose`, `DoseUnit`, `Formulation`, `Route`, `Frequency`, `Duration`, `Instructions`) must appear inside *that specific medication mention's* bounded local clause—never borrowed from another drug on the same line or another section of the note.
3. **Numeric Token Exactness:** Substring numeric matches (`"5 tablets"` claimed from `"15 tablets"`) and unit-swapped matches (`"500 tablets"` claimed from `"500 mg ... two tablets"`) are blocked by token-boundary numeric grounding (`FoundryWorkflowTests.SmallerNumericSubstring_CannotPassAsTheDocumentedDose`).
4. **Append-Only Quarantine Diagnostics:** In `FactLevelResilient` mode, rejected entities and stripped attributes are recorded in `validationSummary.audit.quarantinedFacts` using enum rule IDs (`EVIDENCE_QUOTE_NOT_IN_SOURCE`, `MEDICATION_DOSE_UNSUPPORTED`, etc.) and character offsets—preserving full forensic auditability with **zero raw PHI or hallucinated strings written to application logs**.

---

## 11. Clinical Completeness Evaluation & Fact Graph

Implemented in [ClinicalCompletenessEvaluator.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalCompletenessEvaluator.cs), completeness evaluation solves the silent-omission hazard without fabricating or auto-promoting unverified entities:

1. **Two-Pass Secondary Candidate Coverage (Pass B):** After primary extraction and validation complete, Pass B independently scans the source note against the curated medication and investigation catalogs. Any clinical mention with action/posology cues (`mg`, `PO`, `IV`, `start`, `hold`, `Order`) not covered by an accepted primary span is recorded in `completeness.secondaryDisagreements` with `disagreementType = "confirmed_omission"` and `resolution = "flagged_for_completeness_review_not_auto_promoted"`. Pass B **never** injects unreviewed orders into `medications[]` or `investigations[]`.
2. **Six-State Slot Classification Taxonomy (`slotClassifications[]`):** Every missing or unresolved clinical slot is classified into one of six explicit states:
   - `not_documented_in_source` *(e.g., physician wrote `"Continue Amlodipine 5 mg PO once daily"` with no duration documented in the note)*
   - `documented_but_missed` *(source clause contained a dose/route/entity omitted by the primary pass)*
   - `extracted_but_incorrectly_parsed` *(malformed candidate value corrected or stripped)*
   - `extracted_but_rejected` *(candidate failed verbatim source-evidence validation)*
   - `extracted_but_ambiguous` *(multi-dose pediatric/taper or complex regimen deferred for human review)*
   - `validly_extracted_terminology_unresolved` *(source mention verified, standard RxNorm/LOINC intentionally withheld)*
3. **Clinical Fact Graph (`audit.factGraph`):** Represents verified `MedicationFactNodeDto` and `InvestigationFactNodeDto` nodes alongside `crossEntityLinks`, automatically surfacing intra-document transitions such as `CURRENT_MEDICATIONS:ContinuedCurrent -> PLAN:Discontinued` (`INTRA_DOCUMENT_MEDICATION_TRANSITION_OR_CONFLICT`).

---

## 12. RxNorm & LOINC Terminology Specificity & Performance Audit

Terminology normalization ([IndianOntologyResolver.cs](file:///d:/AI%20Extraction/backend/Clinical/IndianOntologyResolver.cs), [TerminologyVerification.cs](file:///d:/AI%20Extraction/backend/Clinical/TerminologyVerification.cs)) enforces **semantic equivalence over coverage inflation**:

1. **Verified Concept Expansion:** The offline verified snapshot (`terminology-verification.json`) includes **24** additional standard NLM RxNorm `IN` (Ingredient) concepts across oncology, critical care, infectious disease, and cardiology (`Oxaliplatin 32592`, `Leucovorin 6313`, `Fluorouracil/5-FU 4492`, `Bevacizumab 304255`, `Capecitabine 194000`, `Cytarabine 3041`, `Daunorubicin 3149`, `Posaconazole 282446`, `Paclitaxel 56946`, `Trastuzumab 224905`, `Filgrastim 68442`, `Rosuvastatin 301542`, `Ceftriaxone 2193`, `Meropenem 29561`, `Vancomycin 11124`, `Furosemide 4603`, `Apixaban 1364430`, `Rivaroxaban 1114195`, `Enoxaparin 67108`, `Norepinephrine 7512`, `Heparin 5224`, `Ondansetron 26225`, `Dexamethasone 3264`, `Allopurinol 519`) and **5** verified Regenstrief LOINC `2.83` concepts (`718-7` Hemoglobin, `26464-8` Leukocytes/WBC, `26515-7` Platelets, `1558-6` Fasting Glucose, `2039-6` Serum/Plasma CEA).
2. **Specimen-Qualified Analyte Resolution:** Unqualified `"Creatinine"`, `"Potassium"`, `"Sodium"`, `"TSH"`, and `"CEA"` withhold Serum/Plasma LOINC codes (`status = "uncertain"`, `semanticStatus = "narrower"`), whereas explicit `"Serum Creatinine"` or `"Creatinine"` paired with verified local `specimen = "Serum"` resolves cleanly to LOINC `2160-0`.
3. **Strict Brand, Combination, Salt & Panel Abstention:**
   - Indian trade names and fixed-dose combinations (`Thyronorm`, `Atorva 20`, `Niftas`, `Glycomet`, `Glycomet GP`, `Dolo 650`) and ester/salt variants (`Prednisolone acetate` vs base `Prednisolone 8638`) withhold `matchedCode` (`null`) while preserving `candidateCode` for reviewer reference.
   - Multi-analyte panels and view-dependent studies (`CBC`, `LFT`, `RFT`, `Lipid Profile`, `Chest X-ray`, `Blood culture & sensitivity`, `Urine culture and sensitivity`) withhold single-analyte or posture-specific LOINC codes.
4. **Quarantined Legacy Corrupted LOINC Entries:** Three corrupted legacy mappings inherited from early `LabMaster` seed data remain permanently blocked by `TerminologyVerification` (`AuditRemediationTests.ExistingCodeDoesNotProveSemanticMatch`):
   - `ultrasound renal` -> legacy candidate `24604-1` (*MG Breast Diagnostic Limited Views* — wrong modality & organ; blocked).
   - `quantiferon-tb gold` -> legacy candidate `71447-7` (*CMS pain assessment panel* — completely unrelated; blocked).
   - `eeg` -> legacy candidate `11502-2` (*Laboratory report* — wrong clinical domain; blocked).

---

## 13. Healthcare Privacy, Cybersecurity & Regulatory Assessment

### Regulatory & Policy Alignment
- **India Digital Personal Data Protection (DPDP) Act, 2023:** Enforces data minimization, purpose limitation, and technical safeguards against unauthorized external transmission of personal data. Outside `Development`, `SyntheticDataPrivacyPolicy` ([SyntheticDataPrivacyPolicy.cs](file:///d:/AI%20Extraction/backend/Security/SyntheticDataPrivacyPolicy.cs)) hard-returns `AllowSyntheticIdentifiers = false` (`STRICT_ENVIRONMENT_NOT_DEVELOPMENT`), ensuring `ZeroLeakageValidator` screens every clinical note before inference.
- **Ayushman Bharat Digital Mission (ABDM) Health Data Management Policy & HL7 FHIR R4:** Separates clinical provenance (`Provenance`), source documentation (`DocumentReference`), patient-reported/historical statements (`MedicationStatement`), inpatient administrations (`MedicationAdministration`), and unapproved draft proposals (`MedicationRequest` / `ServiceRequest` with `status = "draft"`, `intent = "proposal"`).
- **CDSCO Software as a Medical Device (SaMD) Assessment:** Positioned strictly as non-autonomous clinical documentation review support (Workflow Levels 1–2) where the clinician inspects the original source note alongside highlighted verbatim quotes. Any expansion into autonomous clinical decision or CPOE actuation would require separate formal CDSCO regulatory classification and clinical investigation.

### Technical Security Controls & Honest Limitation Disclosure
1. **Authentication, RBAC & CSRF ([ClinicalApiSecurity.cs](file:///d:/AI%20Extraction/backend/Security/ClinicalApiSecurity.cs), [DoctorEmrEndpoints.cs](file:///d:/AI%20Extraction/backend/Emr/DoctorEmrEndpoints.cs)):** Session-cookie + anti-forgery CSRF enforcement (`HTTP 401` on unauthenticated queue access, `HTTP 403` when a Doctor session attempts to bypass the audited EMR outbox via direct `POST /api/v1/extractions`, `HTTP 404` on cross-patient UHID tampering).
2. **AES-256-GCM Staged Payload Encryption & Key-Ring Rotation:** Temporary post-inference candidate payloads stored in `inference_execution_ledger` are encrypted at rest with AES-256-GCM bound to `ExecutionKey` Associated Authenticated Data (AAD), support zero-downtime key rotation via semicolon-delimited key rings (`primaryKey;previousKey`), and are deterministically purged (`NULL`ed) upon `MarkCompletedAsync`.
3. **Regex PII Screening Limitation (Explicit Scientific Disclosure):** `ZeroLeakageValidator` uses deterministic regular expressions (Indian phone numbers, Aadhaar, PAN, email, MRN/UHID patterns, titled names). Regex screening is an effective defense-in-depth guardrail against accidental identifier transmission, **not** a certified HIPAA Safe Harbor / statistical clinical de-identification engine. Production cloud deployment with real hospital notes requires an institutional Azure BAA / sovereign tenant agreement rather than relying on regex scrubbing alone.
4. **Static Analysis, Dependency Vulnerability (SCA) & Secret Scan ([security-and-sca-scan.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/security-and-sca-scan.json)):**
   - **Compiler Static Analysis:** `TreatWarningsAsErrors = true` across Debug and Release builds (`0` warnings, `0` errors).
   - **.NET 10 NuGet SCA (`dotnet list package --vulnerable --include-transitive`):** **`0` vulnerable direct or transitive packages** across `Apollo.Backend` and `Apollo.Backend.Tests`.
   - **Frontend npm SCA (`npm audit`):** **`0` Critical, `0` High, `0` Low** vulnerabilities; `16` moderate advisories confined exclusively to build/test devDependencies (`@angular-devkit/build-angular` / `vitest` / `esbuild` local dev server), none shipped in the static browser bundle (`dist/cx-review-ui`). Tracked for Angular CLI patch upgrade in Section 22.
   - **Tracked Source Secret Scan:** **`0` live API keys, Service Bus SAS keys, or private keys** in git-tracked production code or `appsettings.json`.

---

## 14. PostgreSQL Reliability, Immutability & Schema Compatibility

- **Engine & Schema Version:** PostgreSQL `18.7`, migrated through `V0010__stage16_schema_recovery_and_inference_ledger.sql`.
- **Append-Only Clinical Immutability:** Signed EMR clinical notes (`emr_note_versions`), persisted extraction runs (`extraction_runs`, `extracted_medications`, `extracted_investigations`), OOV quarantine items (`oov_quarantine_items`), and clinician review decisions (`entity_review_audit`) are strictly append-only. Stale-version edits or duplicate note sign attempts fail closed with `HTTP 409 NOTE_VERSION_CONFLICT` / `REVIEW_VERSION_CONFLICT`.
- **Pre-Inference Schema Compatibility Preflight:** `SqlExtractionRepository.VerifySchemaCompatibilityAsync` verifies required columns (`origin`, `provenance_json`, `result_value`, `inference_execution_ledger`) *before* reserving or invoking paid cloud inference. If a database migration is missing, the workflow halts immediately with `HTTP 503 STORAGE_SCHEMA_INCOMPATIBLE` (`0` Foundry calls) and never misreports unreadable historical rows as `null` (`Stage16AdversarialAndResilienceTests.Gate42`).

---

## 15. Azure Service Bus Distributed Reliability & Idempotency

```mermaid
flowchart LR
    Sign["Doctor Signs Note vN"] -->|"Single PG TX"| Outbox["emr_outbox_events (PENDING)"]
    Outbox -->|"Leased Batch Publish"| Bus["Azure Service Bus Topic/Queue"]
    Bus -->|"At-Least-Once Delivery"| Proc["EmrExtractionProcessor"]
    Proc -->|"Check Persisted Run"| Check{"Already Saved?"}
    Check -->|"Yes"| Close["Close Ledger & Complete Message (0 Calls)"]
    Check -->|"No"| LedgerCheck{"Reserve Ledger Lease"}
    LedgerCheck -->|"Staged Receipt Exists"| Replay["Decrypt & Replay Candidate (0 Calls)"]
    LedgerCheck -->|"Active Concurrent Worker"| Defer["409 In-Flight -> Abandon/Retry Later"]
    LedgerCheck -->|"Proceed"| Infer["Invoke Provider Once -> Stage -> Validate -> Save"]
    Infer --> Complete["Purge Staged Ciphertext & Complete Message"]
```

- **Transactional Outbox (`V0002__outbox_leasing.sql`):** Eliminates dual-write inconsistency between PostgreSQL note signing and Azure Service Bus publishing.
- **At-Least-Once Delivery + Idempotent Consumer:** Service Bus redeliveries, network drops, or worker restarts never produce duplicate persisted clinical records or duplicate Foundry charges when an encrypted staged response or completed extraction already exists.
- **Poison-Message & Dead-Letter Containment:** Unrecoverable payload corruption, key mismatch (`MANUAL_RECONCILIATION_REQUIRED`), or terminal validation rejection transitions the ledger to an explicit terminal state without infinite retry loops.

---

## 16. Durable Inference Execution Ledger & Billing Safety

```mermaid
flowchart LR
    R0["New ExecutionKey"] -->|"ReserveOrInspectAsync"| R1["INFERENCE_RESERVED (Active Lease)"]
    R1 -->|"Crash Before Call + Lease Expired"| R1
    R1 -->|"MarkInferenceInFlightAsync"| R2["INFERENCE_IN_FLIGHT (CallsReq=1)"]
    R2 -->|"HTTP Timeout / Drop"| R_Unk["INFERENCE_OUTCOME_UNKNOWN (Blocks Auto-Rebill)"]
    R2 -->|"200 OK + AES-256-GCM Seal"| R3["RESPONSE_RECEIVED (Staged Payload)"]
    R3 -->|"Validator Rejects"| R_Rej["VALIDATION_REJECTED (Terminal, 0 Re-Calls)"]
    R3 -->|"DB Write Transient Fail"| R_Rec["PERSISTENCE_RECOVERY_REQUIRED"]
    R_Rec -->|"Redelivery Replays Staged Payload"| R4["COMPLETED (Staged Payload Purged)"]
    R3 -->|"SaveExtraction + MarkCompleted"| R4
```

### Exact Billing Boundary (Client Intent vs Upstream Reality)
- **Within Platform Control (Guaranteed At-Most-One Paid Call Intent):** `ExtractionOptions.MaxFoundryCallsPerJob = 1`, `FoundryOptions.MaxRetries = 0`, `FoundryOptions.MaxEvidenceRepairRetries = 0`, active row-level PostgreSQL lease on both `INFERENCE_RESERVED` and `INFERENCE_IN_FLIGHT`, and encrypted post-inference staging (`RESPONSE_RECEIVED`) guarantee that the Apollo platform **never** initiates a second Foundry HTTP request for the same `(EventId, SourceHash, Provider, Model, PromptVersion, ValidatorVersion)`—even across worker crashes after inference or database write failures.
- **Upstream Network Boundary (Transparently Disclosed):** HTTP over TCP cannot provide distributed two-phase commit with an external LLM gateway. If the worker crashes or TCP drops *after* transmitting bytes during `INFERENCE_IN_FLIGHT` and *before* receiving the HTTP response, upstream billing status is genuinely unknowable. Rather than silently issuing a second billable request, the ledger transitions to `INFERENCE_OUTCOME_UNKNOWN` / `MANUAL_RECONCILIATION_REQUIRED` and blocks automatic re-invocation until operator inspection.

---

## 17. Performance, Concurrency & SLO Benchmark Results

Measured offline against isolated PostgreSQL `18.7` + real `SlidingWindowOnnxEngine` (`bc5cdr_int8`) + `CandidateV2` + `stage17-prod-v1` validator ([load-and-slo-benchmark.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/load-and-slo-benchmark.json)):

| Workload / Metric | Measured Value | Target SLO | Status |
| :--- | :--- | :--- | :--- |
| **Burst Concurrent Requests (`8` parallel workers)** | `25` mixed clinical & `mFOLFOX6` oncology notes | `>= 20` concurrent | **PASS** |
| **Failed / Dropped Extractions** | **`0` (`0.0%`)** | `0%` | **PASS** |
| **Sustained Burst Throughput** | **`10.26` extractions / sec** (`2,436.12 ms` wall clock) | `>= 2.0` req/s | **PASS** |
| **Single-Stream End-to-End Pipeline Latency (`n = 47`)** | **`p50 = 229.23 ms`**, **`p95 = 569.37 ms`** | `p95 < 2,000 ms` (local) | **PASS** |
| **8-Worker Contended Burst Latency (`n = 25`, incl. PG writes)** | `min = 150.50 ms`, **`p50 = 539.11 ms`**, **`p95 = 1,476.17 ms`**, `max = 1,703.03 ms` | `p95 < 3,000 ms` (burst) | **PASS** |
| **Validator + Fact Graph Overhead (`n = 20` Foundry replays)** | **`p50 = 51.53 ms`**, **`p95 = 151.68 ms`** | `p95 < 250 ms` | **PASS** |
| **REST Queue & Metadata Read Latency (`35` Postman calls)** | **`mean = 10 ms`** (`min = 2 ms`, `max = 62 ms`) | `p95 < 200 ms` | **PASS** |
| **Peak Process Working Set (RSS)** | **`302.20 MiB`** (`+25.41 MiB` managed heap delta across burst) | `< 1,024 MiB` | **PASS** |
| **Live Microsoft Foundry Calls Executed** | **`0`** | `0` | **PASS** |

---

## 18. Backup & Isolated Disaster-Recovery Restore Rehearsal

Executed against live PostgreSQL `18.7` (`cx_platform`) using custom-format archive `pg_dump -Fc` and restored into an isolated temporary verification database `cx_restore_rehearsal` ([backup-restore-rehearsal.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/backup-restore-rehearsal.json)):

- **Backup Artifact:** `backend/tools/backups/cx_platform_release_rc_20261130.dump` (`260,070` bytes, SHA-256 `2DE70E309FC51ECA0C28832DBDF5A0D4E12D7CDD0E83F4440724F30C4D676D5E`)
- **Measured Backup Time:** **`200.79 ms`**
- **Measured Full Restore RTO (`pg_restore`):** **`413.53 ms`** (`< 1 second` local RTO; target production RTO `< 15 minutes`, RPO `< 5 minutes` via WAL archiving)
- **Row-by-Row Parity Verification (`cx_platform` vs `cx_restore_rehearsal`):**
  - `extraction_runs`: `74` source vs `74` restored (**Exact Match**)
  - `extracted_medications`: `179` source vs `179` restored (**Exact Match**)
  - `extracted_investigations`: `214` source vs `214` restored (**Exact Match**)
  - `emr_patients`: `4` source vs `4` restored (**Exact Match**)
  - `emr_encounters`: `4` source vs `4` restored (**Exact Match**)
  - `emr_note_versions`: `81` source vs `81` restored (**Exact Match**)
  - `platform_schema_migrations`: `1` (`V0010`) source vs `1` restored (**Exact Match**)
  - `cx_platform` historical rows modified or deleted: **`0`**.

---

## 19. Production Monitoring, Telemetry & Incident Response

Implemented in [ClinicalObservability.cs](file:///d:/AI%20Extraction/backend/Clinical/ClinicalObservability.cs) and exposed via `GET /v1/metrics/clinical` plus standard .NET `System.Diagnostics.Metrics.Meter("Apollo.ClinicalExtraction", "2.1.0")`:

- **Zero-PHI Guarantee:** Every counter and histogram records strictly aggregate integers, durations, and enum states (`phiLogged = false`). No patient UHID, clinical text, drug name, or evidence quote is ever emitted to metrics or logs.
- **Tracked Operational Signals & Alert Thresholds:**
  - `schemaIncompatibilityBlocks > 0` -> **SEV-1 Page Immediately:** Database migration mismatch; extraction preflight halted safely before cloud spend.
  - `manualReconciliationBlocks > 0` -> **SEV-2 Alert:** Encrypted staged payload key mismatch or upstream timeout (`INFERENCE_OUTCOME_UNKNOWN`); inspect `inference_execution_ledger`.
  - `persistenceFailures > 0` -> **SEV-2 Alert:** Post-inference PostgreSQL write failure; verify DB health and Service Bus replay completion.
  - `fallbackExecutions` rate `> 10%` over 5 min -> **SEV-2 Alert:** Microsoft Foundry degradation or circuit-breaker open; clinicians receiving capability-limited `Local ONNX` results.
  - `attributeQuarantines` or `omissionWarnings` spike `> 25%` -> **SEV-3 Clinical QA Review:** Prompt/note distribution shift; audit `quarantinedFacts` rule IDs.

---

## 20. Independent Multi-Split Clinical Evaluation

> [!IMPORTANT]
> **Scientific & Regulatory Provenance Disclosure:** Every dataset evaluated below (`held_out_cases.json`, `stage15_frozen_cases.json`, `post_live_unseen_cases.json`, `independent_preliminary_cases.json`, and `Stage16HeldOutClinicalEvaluationTests`) consists of **synthetic developer-authored clinical test notes and reference labels**. None of these splits constitute prospective dual-clinician adjudication on real hospital charts (**Gate G**). Frozen Stage 15 files were evaluated strictly read-only (`0` modifications).

Full machine-readable results with exact numerators, denominators, and **95% Wilson score confidence intervals** are archived in [multi-split-clinical-evaluation.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/multi-split-clinical-evaluation.json):

### Table 20A — Entity Recognition, Grounding & Hallucination Control Across Splits

| Split & Execution Mode | Cases | Med TP / FP / FN | Med Precision (95% Wilson CI) | Med Recall (95% Wilson CI) | Med F1 | Inv TP / FP / FN | Inv Precision (95% Wilson CI) | Inv Recall (95% Wilson CI) | Inv F1 | Verified Evidence Quote Rate | Unsupported Entity Rate |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **Split 1A:** Stage 15 Dev (`LocalOnnx CandidateV2`) | `20` | `48 / 12 / 0` | `0.8000` (`[0.6822, 0.8817]`) | `1.0000` (`[0.9259, 1.0000]`) | `0.8889` | `41 / 6 / 0` | `0.8723` (`[0.7483, 0.9402]`) | `1.0000` (`[0.9143, 1.0000]`) | `0.9318` | `107/107` (**`100%`**) | `0/107` (**`0.0%`**) |
| **Split 1B:** Stage 15 Dev (`Foundry Raw Unvalidated` Replay) | `20` | `48 / 8 / 0` | `0.8571` (`[0.7426, 0.9258]`) | `1.0000` (`[0.9259, 1.0000]`) | `0.9231` | `40 / 10 / 1` | `0.8000` (`[0.6696, 0.8876]`) | `0.9756` (`[0.8740, 0.9957]`) | `0.8791` | `106/106` (**`100%`**) | `0/106` (**`0.0%`**) |
| **Split 1C:** Stage 15 Dev (`Foundry + stage17-prod-v1` Replay) | `20` | `48 / 5 / 0` | **`0.9057`** (`[0.7975, 0.9590]`) | **`1.0000`** (`[0.9259, 1.0000]`) | **`0.9505`** | `40 / 8 / 1` | **`0.8333`** (`[0.7042, 0.9130]`) | **`0.9756`** (`[0.8740, 0.9957]`) | **`0.8989`** | `101/101` (**`100%`**) | `0/101` (**`0.0%`**) |
| **Split 2:** Stage 15 Frozen Safety Challenge (`LocalOnnx`) | `47` | `35 / 0 / 0` | **`1.0000`** (`[0.9011, 1.0000]`) | **`1.0000`** (`[0.9011, 1.0000]`) | **`1.0000`** | `43 / 0 / 0` | **`1.0000`** (`[0.9180, 1.0000]`) | **`1.0000`** (`[0.9180, 1.0000]`) | **`1.0000`** | `78/78` (**`100%`**) | `0/78` (**`0.0%`**) |
| **Split 3:** Post-Live Unseen Hospital Suite (`LocalOnnx`) | `6` | `19 / 1 / 0` | **`0.9500`** (`[0.7639, 0.9911]`) | **`1.0000`** (`[0.8318, 1.0000]`) | **`0.9744`** | `22 / 2 / 1` | **`0.9167`** (`[0.7415, 0.9768]`) | **`0.9565`** (`[0.7901, 0.9923]`) | **`0.9362`** | `44/44` (**`100%`**) | `0/44` (**`0.0%`**) |
| **Split 4:** Independent Preliminary Multi-Specialty (`LocalOnnx`) | `6` | `19 / 0 / 0` | **`1.0000`** (`[0.8318, 1.0000]`) | **`1.0000`** (`[0.8318, 1.0000]`) | **`1.0000`** | `15 / 3 / 2` | `0.8333` (`[0.6078, 0.9416]`) | `0.8824` (`[0.6566, 0.9671]`) | `0.8571` | `37/37` (**`100%`**) | `0/37` (**`0.0%`**) |

### Table 20B — Documented Attribute & Assertion Accuracy (Raw LLM vs `stage17-prod-v1` Validator)

| Clinical Attribute | Saved Foundry Raw Unvalidated (`Split 1B`) | Saved Foundry + `stage17-prod-v1` (`Split 1C`) | Local ONNX Frozen Safety (`Split 2`) | Note on Local ONNX `Strength` vs `Dose` Representation |
| :--- | :---: | :---: | :---: | :--- |
| **Medication Assertion Status** | `43/48` (`89.58%`, `[0.7783, 0.9547]`) | **`47/48` (`97.92%`, `[0.8910, 0.9963]`)** | **`35/35` (`100.0%`, `[0.9011, 1.0000]`)** | `HOSPITAL_COURSE` inpatient vs discharge & allergy/negated rules enforced. |
| **Medication Strength / Dose** | `17/43` (`39.53%`, `[0.2637, 0.5442]`) | **`42/43` (`97.67%`, `[0.8794, 0.9959]`)** | **`14/14` (`100.0%` dose), `3/3` (`100.0%` strength)** | Note: `LocalOnnx CandidateV2` intentionally records `"500 mg"` in `dose` rather than `strength` when tablet formulation is not explicitly stated (`MedicationAttributeExtractor` safety rule), explaining low `strength`-field match on `Split 1A/3/4` without losing the numeric mass. |
| **Medication Route** | `37/37` (`100.0%`, `[0.9059, 1.0000]`) | **`37/37` (`100.0%`, `[0.9059, 1.0000]`)** | **`15/15` (`100.0%`, `[0.7961, 1.0000]`)** | Entity-local route binding verified across all splits. |
| **Medication Frequency** | `39/41` (`95.12%`, `[0.8386, 0.9865]`) | **`39/41` (`95.12%`, `[0.8386, 0.9865]`)** | **`8/8` (`100.0%`, `[0.6756, 1.0000]`)** | Preserves `once weekly`, `q14d`, `q21d`, `PRN`, `BD`, `TDS`. |
| **Medication Duration** | `10/11` (`90.91%`, `[0.6226, 0.9838]`) | **`10/11` (`90.91%`, `[0.6226, 0.9838]`)** | **`2/2` (`100.0%`, `[0.3424, 1.0000]`)** | Supports `Days 1-7`, `over 46h`, `for 14 days`. |
| **Investigation Assertion Status** | `39/41` (`95.12%`, `[0.8386, 0.9865]`) | **`39/41` (`95.12%`, `[0.8386, 0.9865]`)** | **`43/43` (`100.0%`, `[0.9180, 1.0000]`)** | Separates `historical` results from `new_order` and `conditional`. |

---

## 21. Complete Verification & Test Execution Matrix

| Verification Suite | Command / Runner | Passed | Failed | Skipped / Blocked | Paid Cloud Calls | Evidence Artifact |
| :--- | :--- | :---: | :---: | :---: | :---: | :--- |
| **.NET 10 Solution Build (Debug & Release)** | `dotnet build AIExtraction.slnx -c Release` (`TreatWarningsAsErrors=true`) | `2/2` projects | `0` (`0` warnings) | `0` | `0` | `Apollo.Backend.dll` |
| **Backend xUnit Full Suite (All Stages + Production Qualification)** | `dotnet test backend/tests/Apollo.Backend.Tests.csproj` | **`363`** | **`0`** | **`13`** *(intentional live-Foundry & single-use sealed manifest gates)* | `0` | `ProductionReleaseQualificationTests.cs` |
| **Angular 21 TypeScript & Vitest Unit Suite** | `npx tsc --noEmit && npx ng test --watch=false` | **`56`** (`3` spec files) | **`0`** | `0` | `0` | Frontend Vitest run |
| **Angular 21 Production Bundle Build** | `npm run build` | `1/1` (`307.42 kB`) | **`0`** | `0` | `0` | `frontend/dist/cx-review-ui` |
| **Playwright Live Browser Clinical E2E Suites** | `stage16-clinical-truthfulness-e2e.mjs`, `model-provenance-e2e.mjs`, `queue-page-size-e2e.mjs` | **`19`** checks | **`0`** | `0` | `0` | `docs/stage16-evidence/screenshots/` |
| **Headless Postman CLI 9-Folder API Suite** | `.\Run-Apollo-Postman-Tests.ps1` | **`35`** reqs / **`41`** assertions | **`0`** | `0` | `0` | [postman-cli-run-20261130-113522.log](file:///d:/AI%20Extraction/docs/production-readiness-evidence/postman/postman-cli-run-20261130-113522.log) |
| **PostgreSQL 8-Worker Burst Load Benchmark** | `BurstLoadAndConcurrencyBenchmark` | **`25/25`** concurrent | **`0`** | `0` | `0` | [load-and-slo-benchmark.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/load-and-slo-benchmark.json) |
| **PostgreSQL Isolated Backup & Restore Rehearsal** | `pg_dump -Fc` + `pg_restore` (`cx_restore_rehearsal`) | **`7/7`** tables exact parity | **`0`** | `0` | `0` | [backup-restore-rehearsal.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/backup-restore-rehearsal.json) |

---

## 22. Outstanding Technical, Clinical & Operational Risks

| Risk ID | Risk Description | Severity | Mitigation in Place | Assigned Risk Owner | Target Resolution Stage |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **R-01** | **Absence of Prospective Dual-Clinician Chart Adjudication:** All repository benchmarks use synthetic developer-authored notes; real hospital notes contain regional shorthand, OCR noise, and specialty jargon not yet clinically adjudicated. | **High (Release Blocker)** | Hard-blocked at **Gate G**; `machine_validated_unapproved` status; side-by-side verbatim note UI. | **Chief Medical Information Officer (CMIO) & Clinical Safety Lead** | Pre-Stage B Clinical Pilot |
| **R-02** | **Local ONNX Recall Ceiling on Uncatalogued Drugs/Tests:** During a prolonged Microsoft Foundry outage, `LocalOnnx` relies on `bc5cdr_int8` + curated catalogs and may miss novel biologics or rare molecular assays. | **Medium** | `CAPABILITY_LIMITED_LOCAL_EXTRACTION` flag + `Partial · Verify against note` badge + `BlockHighRiskLocalFallback` option. | **Principal Clinical NLP Lead & Hospital Pharmacy Informatics** | Continuous Formulary Sync |
| **R-03** | **Regex PII Scrubber vs Real Patient Free-Text PHI:** Unstructured narrative notes may contain rare eponymous names or unstructured identifiers not matched by `ZeroLeakageValidator`. | **Medium** | Cloud transmission requires enterprise Azure tenant with hospital BAA/DPDP addendum; `DisableCloudInference` kill switch available. | **Healthcare CISO & Data Protection Officer (DPO)** | Pre-Stage A Cloud Activation |
| **R-04** | **Upstream HTTP Timeout Billing Ambiguity (`INFERENCE_OUTCOME_UNKNOWN`):** Mid-flight TCP drop during `INFERENCE_IN_FLIGHT` prevents knowing whether Azure billed the token call. | **Low** | Fails closed (`MANUAL_RECONCILIATION_REQUIRED`) to prevent automatic double-billing; monitored via `/v1/metrics/clinical`. | **Site Reliability Engineering (SRE) Lead** | Operational Runbook Active |
| **R-05** | **16 Moderate npm DevDependency Advisories:** Build-time Angular CLI / Vitest devDependencies report moderate advisories (`esbuild` dev server). | **Low** | Zero vulnerable packages in `.NET 10` runtime or shipped static production assets; dev server never exposed in production. | **Frontend Engineering Lead** | Next Angular Patch Maintenance |

---

## 23. Reproducible Release Candidate Artifact Manifest

Archived in [release-candidate-manifest.json](file:///d:/AI%20Extraction/docs/production-readiness-evidence/release-candidate-manifest.json):

| Artifact / Component | Version / Path | Size (Bytes) | Verified SHA-256 Digest |
| :--- | :--- | :---: | :--- |
| **Git Parent Baseline Commit** | `main` (`wave0-git-baseline.json`) | — | `97c8fd3f424762b3c4523c6bb1ce7d3689d4e816` |
| **Toolchain** | `.NET SDK 10.0.403` (`net10.0`), `Node v24.12.0`, `npm 11.6.2`, `PostgreSQL 18.7` | — | Verified |
| **Quantized Local ONNX Model** | `backend/artifacts/bc5cdr_latest/onnx/model_int8.onnx` | `3,246,078` | `59830CA601C97246F068CC265C215D00C1024E2D3AE3549A5D053723F4A65CD0` |
| **Clinical WordPiece Tokenizer** | `backend/artifacts/bc5cdr_latest/clinical_tokenizer.json` | `474,524` | `00A99D2E62F065E43EB57D570E38EE7E814B3044F27E2DA70755E9587FF33C81` |
| **Verified Terminology Snapshot** | `backend/Clinical/terminology-verification.json` (`RxNorm 02-Nov-2026`, `LOINC 2.83`) | `33,771` | `2EE9C4C2175561DE059DBCEF9ACB844E748F76EEECFA54059D7D33C38CAFAC60` |
| **Release Backend Assembly** | `backend/bin/Release/net10.0/Apollo.Backend.dll` | `1,570,304` | `4851BDE3BD2EB993950538256BE5453A34CF8AB4F54FFA910230DFA08E87FC46` |
| **Backend Project Manifest** | `backend/Apollo.Backend.csproj` | `1,931` | `60C1B23F47A674DDD3144506EEAE8A42FF6459DE2FC963858124630DF50ED5DE` |
| **Frontend Lockfile** | `frontend/package-lock.json` | `297,273` | `163F71C8181378DBFD9780D6217B0E3DEA9417314CA849E2C55DCD438CEF59C4` |
| **Latest Platform Migration (`V0010`)** | `backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql` | — | `AE2C37B1EA99A54F071D9ABCCE93B6C45BFCC12A71A2A478208C61ECA866E4CD` |

---

## 24. Progressive Hospital Rollout (`Stages A–E`) & Kill-Switch / Rollback Runbook

```mermaid
flowchart LR
    SA["Stage A: Silent Shadow Mode (De-ID Copy, No Clinician UI)"] -->|"Gate G Adjudication Pass"| SB["Stage B: Single-Department Read-Only Pilot (Outpatient Med-Surg)"]
    SB -->|"2 Weeks Zero Critical Safety Incidents"| SC["Stage C: Multi-Department Clinician Review (Incl. Inpatient Discharge)"]
    SC -->|"Oncology Pharmacy Sign-Off"| SD["Stage D: High-Risk Oncology & ICU Review (BlockHighRiskLocalFallback=true)"]
    SD -->|"Quarterly Clinical Audit"| SE["Stage E: Hospital-Wide Read-Only Documentation Support"]
    SD -.->|"Kill Switch: DisableCloudInference / PauseAllExtractions"| SafeStop["Immediate Safe Halt / Offline Containment"]
```

### Operational Kill-Switch & Rollback Procedure (`< 60 seconds` actuation)
1. **Emergency Global Extraction Halt (`Extraction__PauseAllExtractions=true`):** Immediately rejects new extraction requests with `HTTP 503 EXTRACTION_PAUSED_BY_OPERATOR` (`0` Foundry calls, `0` DB mutations) while keeping all previously persisted extractions and source notes readable in the UI.
2. **Immediate Cloud Billing / Privacy Cutoff (`Extraction__DisableCloudInference=true`):** Instantly severs all outbound Microsoft Foundry calls (`0` external traffic), routing eligible notes to offline `LocalOnnx` (`CandidateV2`) and blocking high-risk chemotherapy fallback when `Extraction__BlockHighRiskLocalFallback=true`.
3. **Application & Database Rollback:** All `V0001`–`V0010` PostgreSQL migrations are strictly additive (no dropped columns or destructive rewrites). Rolling the container/binary back to the previous release tag preserves `100%` of historical `extraction_runs` and `emr_note_versions`; if full storage recovery is ever required, `pg_restore` from the verified `-Fc` backup archive completes in `< 1s` on pilot scale (`< 15 min` hospital scale).

---

## 25. Mandatory Institutional & Clinical Human Sign-Off Checklist

> [!WARNING]
> **Governance Integrity Rule:** Automated engineering agents cannot impersonate licensed clinicians or institutional officers. All human approvals below remain **`PENDING`** and must be executed by authorized hospital personnel prior to clinical go-live.

| Sign-Off Role | Required Institutional Authority | Verification Scope | Status | Authorized Name / Signature | Date |
| :--- | :--- | :--- | :---: | :--- | :--- |
| **Chief Medical Information Officer (CMIO)** | Hospital Clinical Governance Board | Approval of Workflow Levels 1–2 scope & prospective chart adjudication report (Gate G) | **`PENDING`** | *[Awaiting Human Sign-Off]* | — |
| **Clinical Safety Officer (CSO) & Oncology Lead** | Patient Safety & Pharmacy Therapeutics Committee | Review of Hazard Register (`H01`–`H24`), posology rules, and oncology multi-phase safeguards | **`PENDING`** | *[Awaiting Human Sign-Off]* | — |
| **Chief Information Security Officer (CISO)** | Healthcare Cybersecurity | Approval of Azure tenant isolation, Managed Identity/Key Vault rotation, RBAC, and penetration test | **`PENDING`** | *[Awaiting Human Sign-Off]* | — |
| **Data Protection Officer (DPO) / Legal** | DPDP Act 2023 & ABDM Compliance | Execution of cloud Data Processing Agreement / BAA and patient privacy notice | **`PENDING`** | *[Awaiting Human Sign-Off]* | — |
| **Site Reliability & Database Operations Lead** | Production Infrastructure & DBA | Verification of automated WAL archiving, Azure Service Bus DLQ alerting, and on-call runbooks | **`PENDING`** | *[Awaiting Human Sign-Off]* | — |

---

## 26. Formal Release Gate Matrix (`Gates A–H`) & GO / NO-GO Decision

| Gate | Release Qualification Criterion | Required Threshold | Observed Evidence | Gate Status |
| :--- | :--- | :--- | :--- | :---: |
| **Gate A** | **Source-Evidence & Posology Safety Invariants** | `0` ungrounded entities/doses accepted; `0` allergy/negation/inpatient-as-discharge promotions across challenge suites | `0/417` unsupported entities (`0.0%`); `100%` quote verification; `H01`–`H24` verified in `363` passing xUnit tests | **`PASS`** |
| **Gate B** | **Terminology Specificity & Interoperability Integrity** | `0` false exact RxNorm/LOINC codes on brands, combinations, salts, unqualified analytes, or panels; semantic FHIR draft/proposal separation | Verified across 24 new RxNorm `IN` + 5 LOINC concepts + strict abstentions + `?profile=clinical-semantic` | **`PASS`** |
| **Gate C** | **Distributed Reliability, Durable Ledger & Billing Control** | Exactly-once client inference intent across crashes/retries; `0` live Foundry calls during offline qualification | `INFERENCE_RESERVED` active lease, key-ring AES-256-GCM replay, post-save purge, **`0` live Foundry calls** | **`PASS`** |
| **Gate D** | **Database Integrity, Migration Preflight & Restore Rehearsal** | Schema drift blocked pre-inference; `100%` historical row preservation; isolated backup/restore parity verified | `V0010` preflight verified; `pg_dump`/`pg_restore` rehearsed (`413.53 ms` RTO, `100%` row parity across all tables) | **`PASS`** |
| **Gate E** | **Cybersecurity, Privacy & Kill-Switch Readiness** | `0` critical/high runtime CVEs; `0` PHI in logs/metrics; non-Dev synthetic bypass hard-blocked; operator kill switches verified | `0` NuGet CVEs; `0` High/Critical npm CVEs; `0` secret hits; `PauseAllExtractions` & `DisableCloudInference` verified | **`PASS`** |
| **Gate F** | **Full-Stack Regression, Browser E2E, API & Load Qualification** | `100%` pass across build, xUnit, Vitest, Playwright E2E, Postman CLI, and concurrent burst benchmark | `363/363` xUnit, `56/56` Vitest, `19/19` Playwright, `35/35` Postman (`41/41` assertions), `25/25` concurrent load (`0` errors) | **`PASS`** |
| **Gate G** | **Independent Prospective Multi-Clinician Hospital Chart Adjudication** | Blinded dual-physician + oncology pharmacist adjudication on authorized de-identified hospital charts (`kappa >= 0.85`, critical safety error `= 0`) | Repository contains synthetic developer-authored test suites only; hospital chart study not yet executed | **`BLOCKED — EXTERNAL CLINICAL ADJUDICATION REQUIRED`** |
| **Gate H** | **Institutional Governance, Regulatory & Operational Sign-Offs** | Signed approvals from CMIO, CSO, CISO, DPO, and SRE Lead (Section 25) | Checklist prepared and un-falsified; awaiting institutional human review | **`BLOCKED — INSTITUTIONAL HUMAN SIGN-OFF REQUIRED`** |

### Final Release Qualification Verdict

> **`ENGINEERING VERIFIED — PRODUCTION CLINICAL RELEASE BLOCKED`**
>
> All software engineering, clinical validation guardrails, terminology specificity rules, distributed ledger recovery controls, security/privacy boundaries, concurrent load SLOs, and PostgreSQL disaster-recovery rehearsals (**Gates A–F**) are **COMPLETE and VERIFIED (`PASS`)** with **`0` billable Microsoft Foundry calls**.
>
> Operational clinical deployment to hospital patient care remains **BLOCKED** solely on external institutional governance (**Gates G and H**): completion of prospective dual-clinician adjudication on authorized hospital charts (Stage A Shadow Mode) and formal human sign-off by the hospital's CMIO, Clinical Safety Officer, CISO, Data Protection Officer, and SRE Lead.
