# Apollo Stage 18 — complete recommendation extraction

Implemented and verified on **1 December 2026** with synthetic notes, offline Foundry HTTP fixtures and real isolated PostgreSQL schemas. Exactly five primary categories are now integrated: **Medications, Investigations, Follow-up & Review, Lifestyle & Care Advice, Other**. The updated backend is running locally. One conflicting historical terminology assertion remains a release blocker; this is not a clean clinical production qualification.

## Existing gaps and final workflow

The previous provider contract and response contained only medications and investigations. Follow-up events, lifestyle advice, referrals, procedural preparation and administrative instructions had no structured representation or transactional storage. There was no general recommendation coverage audit.

The existing UHID → exact OP/note selection → read-only recommendations → explicit **Extract Note** workflow remains. Source authorization, note ID/hash/version checks, stale-response cancellation, Foundry-only routing, cloud-processing authorization, fact validation, quarantine, normalization, inference leases/budgets and staged-response recovery remain active. No queue or polling was restored, and no new application or dashboard was created.

## Foundry schema and prompt

The current prompt is **`clinical-v5-stage18`** and the validator version is **`stage18-prod-v1`**. The configured deployment was preserved; no deployment/model name was substituted. The strict provider schema is exported at [llm-extraction-output.v2.schema.json](../backend/contracts/extraction/llm-extraction-output.v2.schema.json). Its root contains:

```json
{
  "medications": [],
  "investigations": [],
  "followUps": [],
  "careAdvice": [],
  "otherRecommendations": []
}
```

Every object property is required in the live schema, nullable attributes remain nullable, additional properties are prohibited and constructor defaults are excluded from the schema. This follows the strict-output requirements in [Microsoft's structured-output documentation](https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/structured-outputs). Optional C# constructor fields retain compatibility with old serialized provider candidates and staged ledger payloads.

The prompt reads the entire note, preserves assertion/temporal context, splits separate care actions, groups reports into their associated follow-up event, and reserves Other for instructions that do not fit the first four categories. It prohibits duplicates, invented values, calendar-date calculation, narrative/heading extraction and execution of instructions embedded in the untrusted source. Bare test lists are represented as recommendations rather than proof of completed tests or electronic order placement. Administration timing must remain in medication instructions.

## Models, evidence and completeness

New follow-up records preserve instruction, timing, reason, documents, specialty, conditionality and condition. Care advice preserves its subtype, instruction, frequency, duration, goal and condition. Other preserves instruction, subcategory, timing and condition. All three carry exact source evidence, UTF-16 character offsets, verification status, assertion state, review reasons and additional evidence for repeated equivalent instructions.

`RecommendationEvidenceValidator` is called **inside the existing `ClinicalResultValidator`**, after core medication/investigation validation and review. It reuses the existing evidence anchoring utility while requiring exact quotes for new recommendations. Instructions must be contiguous verbatim source fragments. Attributes must occur in their own instruction scope and satisfy field-specific checks. Unsupported dates, report identities, durations, goals and conditions are withheld; valid partial instructions survive with review reasons. Invalid quotes are rejected, grounded classification conflicts are quarantined, and ambiguous Other instructions require review rather than interpretation.

Repeated equivalent events are deduplicated with their additional evidence preserved. Overlapping extracted instruction fragments cannot become separate recommendations in multiple categories. Conditional and historical wording is preserved. Conflicting positive/negative follow-up plans require reconciliation. Medication assertions and medication-to-dose safety checks are not relaxed.

The additive `recommendationCoverage` audit detects source action clauses, splits coordinated/comma-separated advice, checks individual recognized core entities and matches accepted instructions. Each detected action is represented or explicitly listed as requiring review. Grounded candidates that cannot be safely classified also remain available for review. The audit never creates a new clinical recommendation to close a gap. Missing or quarantined instructions make the result partially verified and are accessible inside Other as **Source instructions requiring review**; they are not falsely counted as accepted Other items.

Coverage recognition is a bounded English/shorthand engineering check, not proof of exhaustive clinical recall on arbitrary unseen language. The underlying core entity audit is preserved; the new versioned recommendation audit adds its own scope and diagnostics. Independent clinical annotation and external evaluation are still required.

## Persistence and API compatibility

Migration [V0011__complete_recommendation_categories.sql](../backend/db/platform/migrations/V0011__complete_recommendation_categories.sql) adds two nullable JSONB columns to the existing `extraction_runs` parent:

- `recommendations_json`: typed follow-up, care-advice and Other arrays, including evidence, offsets, attributes and verification states.
- `recommendation_coverage_json`: versioned coverage and rejected/quarantined candidate diagnostics.

The parent extraction ID and existing `provider_metadata.sourceIdentity` retain the authorized UHID, OP number, source note ID/hash/version and model provenance. All categories are saved in the same existing transaction as medication and investigation rows. A forced recommendation-storage failure was tested: parent and all child rows rolled back, with no provider retry or ONNX fallback.

The schema compatibility preflight now checks both new columns before inference. The migration is embedded and integrated with the existing EMR migration command; test auto-DDL includes the same additive columns. Live local migration left **87 existing extractions, 222 medication rows, 278 investigation rows and 53 synthetic source notes unchanged**. All 87 historical recommendation bundles remained NULL, and migration version V0011 was recorded. No `wards` or other hospital source records were modified.

New supported responses use schema version **2.0.0** and include `followUps`, `careAdvice`, `otherRecommendations` and `recommendationCoverage`. Archived responses remain readable with NULL new-category fields; NULL is not converted to a fabricated empty extraction. The UI distinguishes unsupported archived categories from genuinely empty current arrays. The workspace execution identity is versioned for Stage 18, so an explicit request for the new contract does not overwrite a historical two-category extraction.

Investigation `orderIntent` is derived conservatively from the persisted assertion and the investigation's own source sentence. It cannot borrow an order verb from another sentence. The underlying core assertion checks remain unchanged.

## Angular behavior

Exactly five independent primary accordions are rendered after extraction. All begin closed, remain closed after completion and reset on UHID, OP or extraction changes. Native buttons provide click/touch and Enter/Space access, `aria-expanded`, `aria-controls` and focus indicators. Source-evidence disclosures remain available within recommendation rows.

The medication table retains seven columns and displays documented administration timing beneath the medication name. Investigations retain their four columns. Follow-up displays Instruction / Timing / Reports/Documents / Condition; care advice displays Category / Recommendation / Frequency / Duration; Other displays Instruction / Subcategory / Timing / Condition with evidence and verification details. Empty current Other displays count **0** and an empty state; unsupported archived Other displays `_` and an explicit compatibility message. Missing clinical fields render `_` only in the UI. Terminology codes and mapping warnings remain absent from visible result presentation.

## Actual test results

| Validation | Result |
|---|---|
| .NET 10 Debug and Release builds | Passed; zero warnings/errors in each final build |
| Angular production build | Passed; initial bundle 273.68 kB |
| Angular unit tests | **72 passed**, 3 files |
| Expanded acceptance suite: recommendations, workspace, privacy, PostgreSQL, safety and browsers | **75 passed**, no failures/skips; overlapping checks are not added to the full-suite count |
| Final new Stage 18 test class | **14 passed**, including 25-case benchmark, mandatory Thyronorm, schema, evidence, intent, legacy/Other persistence and atomic rollback |
| Playwright integrated scenarios | **4 passed**: existing workspace, synthetic S1 authorization, Thyronorm with Other (0), all five categories with multiple Other items |
| New Stage 18 browser assertions | **17 Thyronorm + 20 all-five checks passed**, including mobile/touch, keyboard, source evidence and no polling |
| Final broad offline backend qualification | **399 passed, 1 failed, 9 skipped**, total 409 |

The exact mandatory Thyronorm note yields **1 medication, 2 investigations, 1 follow-up event, 2 care-advice items and 0 Other items**. Strength `50 mcg`, frequency `once daily`, administration `before breakfast`, relative timing `after six weeks`, the associated reports and both care instructions survive validation, PostgreSQL round trip, API and Angular display. No dose, route, duration or calendar date was invented. Bare TSH/Free T4 are displayed as Recommended.

### Twenty-five adversarial recommendation cases

The [scorecard](stage18-evidence/adversarial-scorecard.json) covers mixed categories, multiple miscellaneous instructions, ambiguity, narrative/heading exclusions, adherence, oncology follow-up, diet/exercise, unsupported weight targets, BP/glucose monitoring, wound care, safety-net advice, referrals, conditional/multiple reviews, historical/negated/repeated advice, abbreviations, contradictions, unstructured text, advice between medicines, report-dependent review and intentional omission.

These are **engineer-authored source/expected regression annotations with offline provider candidates**, not a held-out dataset or a measurement of live GPT recall. All five categories had precision/recall/F1 **1.0 on these fixtures**: 4 medication, 3 investigation, 14 follow-up, 14 care and 6 Other items matched expectations. All **41 primary evidence spans** were grounded; **14 temporal** and **14 conditionality** checks matched their annotations. The accepted-item hallucination rate in these fixtures was 0. Five of 43 detected source actions required review, including deliberately ambiguous, contradictory, partially verified or omitted actions; **11.63% is an audit review rate, not an independently measured clinical omission rate**.

### Regression status and remaining release blocker

All four failures reported before Stage 18 now pass without weakening their assertions. Verified root causes were the removal of `acetate` before ingredient-code approval and misreading a `Repeat labs:` result heading as a future repeat order. The versioned normalizer now also preserves the documented ester display name. These changes restore source identity and conflicting-creatinine warning behavior.

One different historical assertion remains: `Evaluation.AuditRemediationTests.TerminologyVerification_DistinguishesFiveClassificationStates`, line 282, expects `ClassifyMedication("Prednisolone acetate", "Prednisolone", "8638")` to return `exact_clinical_match`. The safer current result is `partial_match`, consistent with withholding an exact base-ingredient code for a documented ester. That assertion was **not changed, skipped or bypassed**. Reconciling the contradictory legacy expectation remains a release blocker.

Nine skips cover explicitly gated live Foundry evaluations, fixture/ablation work and sealed independent evaluation without its manifest. Live Foundry/Service Bus smoke-test classes and the separate adversarial-25 database job were excluded from the broad run to avoid unauthorized external calls. Automated tests used synthetic source text and offline HTTP handlers; no paid Foundry call was made.

Raw xUnit evidence is retained at `backend/tests/TestResults/stage18-*.trx` and copied under ignored `backend/artifacts/stage18/`; the latter also holds `qualification.log`, builds and the exported schema. Additional PostgreSQL/source verification confirmed all 15 local synthetic UHIDs and all 53 recommendations remain accessible. Normal local backend counters were zero Foundry/ONNX invocations immediately after rollout.

## Exact Stage 18 code areas

- Contracts/provider: `backend/Models/Contracts.cs`, `backend/Clinical/ClinicalProviders.cs`, `backend/Clinical/FoundryClinicalExtractor.cs`, `backend/contracts/extraction/llm-extraction-output.v2.schema.json`.
- Validation/workflow: `backend/Clinical/ClinicalResultValidator.cs`, new `backend/Clinical/RecommendationEvidenceValidator.cs`, `backend/Clinical/ExtractionWorkflow.cs`, `backend/Workspace/ClinicalWorkspaceEndpoints.cs`.
- Verified regression repairs: `backend/Clinical/TerminologyVerification.cs`, `backend/Clinical/VersionedClinicalTerminology.cs`, `backend/Clinical/ClinicalSafetyRuleEngine.cs`.
- Persistence/migration: `backend/Storage/SqlExtractionRepository.cs`, `backend/Emr/EmrAdmin.cs`, `backend/Apollo.Backend.csproj`, V0011 above.
- Angular: `frontend/src/app/models/extraction.model.ts` and `frontend/src/app/workspace/clinical-workspace.ts`, `.html`, `.scss`, `.spec.ts`.
- Tests: new `backend/tests/Stage18RecommendationTests.cs`; fixture additions in `backend/tests/FoundryWorkflowTests.cs` and `backend/tests/ClinicalWorkspaceBrowserTests.cs`; new `frontend/e2e/stage18-recommendations-e2e.mjs`.

## Screenshots, rollout and limitations

[Thyronorm: five collapsed, Other (0)](stage18-evidence/01-thyronorm-collapsed.png) · [Thyronorm expanded](stage18-evidence/02-thyronorm-expanded.png) · [All five collapsed](stage18-evidence/03-all-five-collapsed.png) · [All five expanded](stage18-evidence/04-all-five-expanded.png) · [Mobile](stage18-evidence/05-all-five-mobile.png)

The local backend was restarted from the final Stage 18 build after checking there were no in-flight jobs. Background messaging remains disabled for this local verification session, preventing automatic inference; explicit user-triggered extraction remains available. Service Bus, outbox, ledger, history and terminology infrastructure were retained. Reload the workspace to use the new contract.

Production activation still requires verified hospital UHID/OP mapping and authorization, institutional cloud-processing approval for real data, resolution of the conflicting legacy test, independent clinical evaluation and clinical review before any use in care. Fixture performance and evidence grounding do not establish universal semantic correctness or exhaustive recall for unseen language/shorthand. No real hospital source was modified or submitted to Foundry.

Automatic approval rejected optional historical-report cleanup because restoring/deleting evidence could discard uncommitted user reports. No rejected restore/delete action was executed. A safer copy-only evidence archive was approved and completed; test-generated historical evidence changes remain in the working tree for review, alongside the preserved pre-existing staged work.
