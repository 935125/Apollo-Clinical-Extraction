# Apollo Clinical Extraction UI implementation

Verified 1 December 2026 using synthetic records and offline Foundry HTTP responses. The workspace is implemented and integrated; hospital production activation remains blocked by the items below.

## Delivered workflow

The landing route now opens the Apollo workspace. UHID search retrieves only the authenticated clinician's exact authorized patient. OP options preserve separate source-note IDs, including multiple notes for one OP. Selection loads unmodified, read-only recommendations; extraction starts only on **Extract Note**.

UHID edits and OP changes immediately clear source/results, cancel obsolete requests, and close both accordions. Results also verify the returned patient, OP, note ID, source hash and version. Both sections remain closed after completion and toggle independently using native buttons with `aria-expanded`, `aria-controls`, keyboard, mouse and touch support. Tables retain all clinical attributes through horizontal scrolling on small screens. Missing values render `_` without changing persisted nulls. No terminology fields, mapping warnings or detail tooltips are rendered.

The old queue component, template, styling, API service and tests were removed, together with the standalone legacy route. There is no queue, automatic extraction, frontend polling or timer-driven status traffic. Extraction is synchronous; failures and any incomplete response expose an explicit **Check extraction status** action that reads saved results without invoking inference. No progress percentages or completion claims are fabricated.

## Exact code files

| Area | Added or modified |
|---|---|
| Angular routing/contracts | `frontend/src/app/app.routes.ts`, `frontend/src/app/models/extraction.model.ts` |
| Angular workspace | `frontend/src/app/workspace/clinical-workspace.ts`, `clinical-workspace.html`, `clinical-workspace.scss`, `clinical-workspace.spec.ts`, `workspace-api.ts` (all in that directory) |
| Browser verification | `frontend/e2e/final-workspace-e2e.mjs` |
| Backend registration/configuration | `backend/Program.cs`, `backend/appsettings.json` |
| Backend extraction/provenance | `backend/Clinical/ExtractionWorkflow.cs`, `backend/Models/Contracts.cs` |
| Hospital source and API | `backend/Workspace/HospitalRecommendationSource.cs`, `backend/Workspace/ClinicalWorkspaceEndpoints.cs` |
| Backend tests | `backend/tests/ClinicalWorkspaceTests.cs`, `ClinicalWorkspacePostgresTests.cs`, `ClinicalWorkspaceBrowserTests.cs` (all in that directory) |

Deleted Angular files: `frontend/src/app/queue/clinical-queue.ts`, `clinical-queue.html`, `clinical-queue.scss`, `clinical-queue.spec.ts`, and `queue-api.ts`.

The existing untracked `backend/tests/Adversarial25BenchmarkTests.cs` required one compatibility correction: its fail-closed Foundry stub now implements the existing two-argument `ExtractAsync` interface. Its prohibition on live calls and all existing staged benchmark annotations were preserved. Historical reports overwritten by regression tests were restored after verification.

## Source authorization and hospital integration

Authenticated, CSRF-protected endpoints under `/api/v1/emr/clinical-workspace`:

| Endpoint | Behavior |
|---|---|
| `GET /patients?uhid=...` | Exact, parameterized UHID/subject lookup; not-found and unauthorized records return the same 404 |
| `GET /recommendations?uhid=...&opNumber=...&opNoteId=...` | Rechecks the complete source relationship and returns exact recommendations plus content hash/version |
| `POST /extract` | Accepts source identity/hash/version only, reloads the authorized source, rejects changed/empty records, checks cloud authorization and invokes the existing workflow |
| `GET /result` | Rechecks authorization and hash/version before reading the deterministic extraction ID; never invokes inference |

No authorized hospital connection or verified UHID-to-OP relationship was supplied. The adapter therefore **fails closed by default**; it does not equate UHID with `opnumber` or guess a patient join. Hospital activation requires:

- A server-side `ConnectionStrings:HospitalReadOnly` with SELECT-only hospital access.
- A hospital-reviewed view, by default `wards.apollo_clinical_access`, exposing `subject_id uuid`, `uhid text`, `opnumber text`, `opnote_id text`, and `visit_date timestamptz`. The view must resolve the actual hospital patient/visit relationship and current clinician entitlement. An authorized patient with no visits can have a row with NULL OP/note/date fields.
- `ClinicalWorkspace:HospitalMappingVerified=true` only after institutional verification of that view. `SourceSchema` and `AccessView` are validated SQL identifiers, not arbitrary SQL configuration.

The adapter inspects `information_schema` to select the actual `opnotesid` or `opnotestid`; absent or ambiguous ID columns fail closed. It joins the reviewed view to that exact `opnotes` ID **and** OP number and reads `recommendations`. Ambiguous source matches fail closed. Queries use parameter values inside repeatable-read, READ ONLY transactions. The version is content-addressed SHA-256, requiring no source schema changes or hospital writes. Both ID spellings and patient/OP/note isolation were verified in isolated synthetic PostgreSQL schemas, not in the hospital database.

## Foundry and clinical safety

The existing Development configuration targets `gpt-6.1-sol`; deployment selection remains in backend configuration. This workspace forces Microsoft Foundry independently of the legacy provider setting and prohibits local fallback on failures and the cloud kill switch. Archived provider metadata and other backend processing infrastructure remain intact.

The existing inference ledger, bounded call budget, concurrent lease, unknown-outcome reconciliation, staged-response recovery, clinical evidence validation, relationship checks, quarantine, normalization and transactional persistence remain active. OP recommendations use the configured Strict/FactLevelResilient validator. New tests verify that unsupported attributes are quarantined and partial verification is persisted without accepting a cross-medication strength.

The extraction ID is deterministic over the source identity and content version. Repeated submissions recover the persisted result or encounter the existing ledger protections. UHID, OP, note ID, hash and version persist in `provider_metadata.sourceIdentity`, alongside actual model provenance; no database migration removes or rewrites historical fields. The UI derives its badge exclusively from executed, persisted metadata.

Real or unverified hospital records default to blocked. Both `ClinicalWorkspace:CloudProcessingApproved=true` and a nonempty `ClinicalWorkspace:CloudApprovalReference` must represent actual institutional authorization before those records can be sent to Foundry. The separately verified, compiled 15-patient synthetic dataset has a Development-only exception described below. Existing PHI screening remains in force; **no paid Foundry requests or real hospital records were used for verification**.

## Actual verification results

| Check | Result |
|---|---|
| .NET 10 Debug and Release builds | Passed; zero warnings/errors in each final build |
| Angular production build | Passed; initial bundle 273.42 kB |
| Angular Vitest | **65 passed**, 3 files |
| Final workspace backend/API/routing/PostgreSQL/browser xUnit run | **16 passed**, no skips/failures |
| Playwright inside integrated xUnit harness | **30 passed browser checks**, no runtime errors; production Angular + real ASP.NET Core + real isolated PostgreSQL + offline Foundry |
| Broader offline backend/API/clinical safety/PostgreSQL regression run | **371 passed, 4 failed, 9 skipped** out of 384; not a clean production qualification |

The browser run verifies collapsed defaults, exact table headers, missing placeholders, hidden terminology, independent toggles, Enter/Space, touch, responsive scrolling, exact note selection, clearing stale content, empty/missing patients, actual returned provenance, and zero background API calls over two simulated idle minutes. One offline Foundry request served repeated same-source submissions; ONNX calls were zero.

Remaining failures in the broader suites:

1. `FoundryValidatorSafetyTests.UnresolvedTerminologyIsDistinctFromInvalidEvidence_AndSpecificIngredientsKeepTheirIdentity`: Prednisolone acetate receives ingredient code `8638` where the test expects an unresolved mapping.
2. `Evaluation.AuditRemediationTests.HighRiskOfflineSafety_MethotrexateInsulinAnticoagulantPediatricOphthalmic`: the same ophthalmic terminology expectation fails.
3. `Evaluation.ForensicPipelineAuditTests.CreatinineSafetyEngine_ConflictingMeasurements_SuppressDerivedAlertAndEmitDataQualityWarning`: expected conflicting-creatinine data-quality warning is absent.
4. `Evaluation.ForensicPipelineAuditTests.UnseenPostLiveIndependentEvaluation_ReportsMedicationsInvestigationsAttributesTerminologyAndSafety`: expected count 7, actual 6.

These checks were not relaxed or removed. The nine skips cover live Foundry evaluations, explicitly gated fixture/ablation jobs and sealed independent evaluation lacking a manifest. Live Foundry/Service Bus smoke-test classes and the pre-existing separately gated adversarial benchmark were excluded from the broad run. No claim is made that hospital integration or independent clinical qualification passed.

The first broad run used an unsuitable output-directory depth and produced fixture-path failures; its results were superseded by the correctly located regression run above. The running development backend locks its default output, so final builds used isolated output. Angular/.NET/browser execution required sandbox escalation. The existing running application's backend process was not replaced.

Reproduction from repository root (PowerShell, dedicated synthetic database only):

```powershell
dotnet build backend/Apollo.Backend.csproj --no-restore -o backend/artifacts/final-ui/debug -p:UseAppHost=false
dotnet build backend/Apollo.Backend.csproj --no-restore -c Release -o backend/artifacts/final-ui/release -p:UseAppHost=false
$env:TEST_POSTGRES_CONNECTION='Host=127.0.0.1;Port=5432;Database=cx_audit_test;Username=postgres'
$env:APOLLO_WORKSPACE_BROWSER='1'
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore -o backend/tests/bin/FinalUi/net10.0 -p:UseAppHost=false --filter 'FullyQualifiedName~ClinicalWorkspace'
# From frontend/: npm.cmd test -- --watch=false ; npm.cmd run build
```

Full local xUnit evidence is retained under ignored `backend/artifacts/final-ui/`: `final-ui-workspace.trx`, `final-ui-browser.trx`, `final-ui-regression.trx`, and `regression-test.log`. [Browser checks](final-ui-evidence/playwright-results.json) and [browser command output](final-ui-evidence/playwright-command.log) accompany this report.

## Screenshots and release blockers

[Empty desktop](final-ui-evidence/01-empty-desktop.png) · [Collapsed desktop](final-ui-evidence/02-collapsed-desktop.png) · [Expanded desktop](final-ui-evidence/03-expanded-desktop.png) · [Collapsed mobile](final-ui-evidence/04-collapsed-mobile.png) · [Expanded mobile](final-ui-evidence/05-expanded-mobile.png)

No reference screenshot files accompanied the pasted request; visual work follows the existing Apollo logo, green/ivory palette and card styling. Pixel-level comparison with the intended references remains unverified.

Hospital release still requires the verified access view/read-only connection, institutional cloud-processing and identity provisioning, resolution of the four broader regression failures, and a controlled restart/deployment of the compiled backend. Local synthetic test success does not establish production authorization or clinical readiness.

## Synthetic dataset authorization fix — 1 December 2026

The screenshot failure for `SYN-UHID-001 / SYN-OP-001-03` was a pre-inference authorization denial. The original gate required hospital cloud approval even for the new fictional fixture. It did not invoke Foundry.

`backend/Workspace/WorkspaceCloudAuthorization.cs` now permits only the exact compiled synthetic dataset in Development, with LocalDemoMode, `ClinicalWorkspace:AllowVerifiedSyntheticFoundry` and `Security:SyntheticData:AllowExternalFoundryForVerifiedSynthetic` enabled. The new workspace option is false in base settings and true in Development settings. The hospital source adapter requires the synthetic database flag and the recognized `apollo_synthetic` schema marker, then verifies the UHID, OP number, note ID, visit date, full source text, hash and version against the embedded `tests/clinical-workspace-demo/seed.json` manifest. A synthetic text prefix or browser flag does not grant access; the server's synthetic proof is excluded from JSON. Changed notes, unrelated records, Staging and Production retain the institutional approval requirement. Source authorization, PHI screening, Foundry-only routing and inference-ledger protections remain unchanged.

The frontend now labels this preflight denial **Blocked**, leaves a safe manual retry available, and does not show a misleading status-refresh button for a job that was never created.

Verification: **31 backend/privacy/PostgreSQL/browser tests passed, zero skips; 66 Angular tests passed; Debug and Release builds and Angular production build passed.** The exact S1 scenario completed through an offline Foundry HTTP fixture and PostgreSQL persistence with three validated investigations and zero fabricated medications. See [offline browser screenshot](final-ui-evidence/06-synthetic-s1-authorized-offline.png) and [browser output](final-ui-evidence/synthetic-authorization-playwright.log).

All **53** actual stored synthetic notes also passed the real authorization path on a separate localhost backend with `PauseAllExtractions=true`; the kill switch stopped every submission before inference. Foundry and ONNX counters both remained zero. Evidence: [database-backed authorization probe](../tests/clinical-workspace-demo/cloud-gate-verification.json). The paused verification process was stopped, and the tested backend was restarted on the normal local ports with background messaging still disabled. All 15 UHIDs and 53 recommendations were reverified through authenticated read-only source requests. The normal local instance is not paused; users can submit these verified synthetic notes explicitly with **Extract Note**. No live Foundry request was made during this fix.
