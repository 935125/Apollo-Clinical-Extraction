# Apollo Stage 20.1 regression closure and database handoff

**ENGINEERING QUALIFIED FOR CONTROLLED HANDOFF — HOSPITAL PRODUCTION ACTIVATION BLOCKED**

On 1 December 2026 the final hardened backend passed all **457 executed cases** in the broad offline run. Fourteen discovered cases skipped under their existing test gates. One additional case requires live Azure Service Bus and was excluded from offline execution. All six workspace browser cases ran in the broad suite. The Stage 20 browser case passed all 40 assertions. The independent source-archive build reproduced the Release DLL byte for byte.

The versioned handoff is at `D:\Apollo_Database_Handoff_Stage20_Verified`. Start with its README.md for build and startup instructions and MANIFEST.md for integrity checks.

## Terminology correction

Apollo's pinned 02-Nov-2026 snapshot identifies RxCUI **8638** as the active RxNorm ingredient **prednisolone**, term type IN. The Indian ontology resolver returns that candidate for a documented prednisolone acetate mention. The clinical matcher compares the documented ingredient to the candidate. The acetate ester makes the base ingredient broader than the source. The ophthalmic product label identifies prednisolone acetate as its active ingredient and basis of strength, and identifies prednisolone as its active moiety. This supports retaining the ester in the source identity and withholding an exact base-ingredient code. [DailyMed product label](https://dailymed.nlm.nih.gov/dailymed/lookup.cfm?setid=3011a244-24a4-46ef-979a-b5d9e7076246&version=1)

The obsolete expectation in `backend/tests/Evaluation/AuditRemediationTests.cs` was corrected to `partial_match` with a comment explaining 8638. The isolated source also adds `backend/tests/Stage201ClosureTests.cs`. Its eight matrix rows assert source identity, evidence spans, candidate code, accepted code, semantic classification, resolution status, strength and formulation. Plain prednisolone accepts 8638 at ingredient level. Documented acetate retains candidate 8638, semantic status broader, uncertain resolution and a null exact code. The tests distinguish an ingredient match from verification of an ophthalmic product. Moxifloxacin, methotrexate, Dolo and Glycomet GP cases ran. Existing insulin concentration versus administered units, weekly methotrexate, combination and alias safety cases also ran. This qualifies the tested cases only.

The production matcher, pinned terminology, inference routing, clinical validation and application code are byte-identical to the captured working source. The two test-file changes are in the handoff source and in `tests/Stage20.1-tests.patch`. The original working tree retains its prior test file. Running the original checkout without the patch still encounters its old expectation.

## Source identity and preservation

The baseline was Git HEAD `e4a5de6473e718a287b9591fb3c90eb0dd477e5e` plus staged, unstaged and untracked implementation changes. Building from a plain checkout of that commit would omit Stage 20. The private verification copy at `D:\Apollo_Stage20_1_QA\snapshot` captured the working changes. Both the build and the package use sanitized configuration files. Database connections are blank, the development institution endpoint is removed, and messaging is disabled. Dedicated QA settings supplied synthetic connectivity and offline routing configuration separately.

| Verified artifact | SHA-256 |
| --- | --- |
| Production input manifest | `39fc8b1fcf7bf6430de1fb19ee00660bfee147e59c52ffc0f30c93efe6c77c8e` |
| Broad-run Debug backend DLL | `a63ab446b2aa389667294a51735a2c554ce77d13212933e7ebc51f7414658bde` |
| Broad-run test DLL | `4127ffb9a1625c3c959e87d1a45d78159935a86d5089651c62178d22bd1629b1` |
| Published and independently republished Release backend DLL | `7dcd9677b459aace90488847e6adb4b2fece152a3cdb821c71610062cdf86699` |
| Apollo-source-Stage20.1.zip | `a09a4760e82e77a25f060032511dfeae18e429a6d421b4487720afb0fd018459` |
| Apollo-runtime-Stage20.1.zip | `63489e9695d3002791a723fddb97eb1832cb838428e8c19b6c002a3109c72298` |

All 1,291 pre-existing tracked and non-ignored untracked files retained their hashes. Git status matched the baseline before this requested report was added. The original backend remained on ports 5000 and 8000 (PID 28072), Angular on 4200 (PID 15860, launcher 21476), and PostgreSQL on 5432 (PID 10768). The original backend continued running its Stage 19 build. No service deployment, hospital connection, hospital migration or paid inference occurred. The earlier handoff remains at its original location.

## Verification results

| Run | Executed | Passed | Failed | Skipped / blocked |
| --- | ---: | ---: | ---: | --- |
| Previous Stage 20 broad baseline | 441 | 440 | 1 | 9 skipped |
| First Stage 20.1 broad run, before QA inputs were complete | 451 | 446 | 5 | 14 skipped, browsers scheduled separately |
| Final Stage 20.1 broad run, including browsers | **457** | **457** | **0** | 14 skipped, 1 external-service case excluded |
| Terminology matrix, corrected assertion and exact clinical note | 10 | 10 | 0 | 0 |
| Existing Stage 20 database cases within the broad suite | 9 | 9 | 0 | 0 |
| Separate deferred-commit failure probe on the source archive | 1 | 1 | 0 | 0 |
| Angular unit tests | 87 | 87 | 0 | 0 |
| Extracted-runtime DI and health probes | 2 | 2 | 0 | 0 |

The focused and broad counts overlap. Platform was Windows x64, .NET SDK 10.0.403, ASP.NET Core 10.0.14, PostgreSQL 18.7, Node 24.12.0 and npm 11.6.2. Debug and Release builds, Angular production build, fresh-cache offline dependency restore, independent Release build and publish all passed. The 14 skips cover optional live Foundry/safety benchmarks, dedicated benchmark and retained-fixture gates, offline ablation and the sealed clinical evaluation. The separate live Service Bus case attempts external token acquisition and queue delivery. The full case list and raw TRX hashes are in the handoff evidence.

The five initial broad failures came from two missing historical replay inputs and three missing synthetic database/provider readiness settings. QA supplied the offline inputs and synthetic configuration, then reran the full suite. The tests retained their assertions. A preliminary published probe failed to locate its solution marker. Restoring the probe's standard .sln marker resolved both cases. Secure-mode startup also demonstrated its HTTPS authority/audience and transport requirements. A separate Development loopback host served the actual Angular UI and health routes.

## Database and clinical JSON

The exact note supplied for Stage 20.1 ran without a synthetic header. It traversed the workspace HTTP extract action, offline Foundry fixture, clinical validator, Apollo PostgreSQL persistence, export schema validation, EHIS JSONB writer and download. It yielded **1 medication, 1 investigation, 0 follow-ups, 3 care items and 1 other recommendation**. All six evidence spans matched original text. MRI carried reviewed-report intent. The conditional S1 root block retained its condition and consideration status. Downloaded JSON matched the selected row's JSONB.

The broader export cases exercised canonical schema `apollo.clinical-extraction.export.v1`, source and execution provenance, legacy null categories, decimal precision, clinical review labels, unresolved facts and safety findings. The synthetic browser artifact contained zero literal UI placeholder values. The browser downloaded JSON, FHIR and CSV from one saved extraction. Opening the menu and exporting caused zero additional inference calls. Five result accordions remained collapsed by default.

The synthetic integration cases exercised parameterized OP lookup, cursor CALL and FETCH on the same read-only transaction, distinct note IDs under one OP, clinician/UHID/OP/note binding, separate reader/writer roles, exact row locks and hash/version checks. Tests verified idempotence and concurrent saves, preservation of conflicting JSON, stale-source refusal, byte-identical source text, no clinical payload in the tested read/write error paths and download availability when hospital saving fails. The deferred-commit probe forced a PostgreSQL error at COMMIT after the in-transaction read-back. The service returned DatabaseUnavailable with committed=null. The test confirmed rollback. A network interruption after an actual successful commit was not induced.

## Independent handoff and reproduction

The independently extracted archives matched their manifests across **227 source files** and **85 runtime/UI files**. The handoff includes 48 managed/native DLL inventory entries, assembly/file versions, transitive package metadata and the 35 registrations resolved by the published DI probe. Packaged source, including the Stage 20 reader-exception guard and migration tests, matched the tested working snapshot. Runtime/ frontend layout and model assets use relative paths. The handoff excludes private QA replay records, environment files, credentials, PostgreSQL server binaries and Git metadata.

Freshly extracted runtime probes returned 200 for liveness and ping, 401 for anonymous patient lookup and 503 for intentionally unavailable database/readiness. Standalone Kestrel returned 200 for the UI and liveness and 503 for the unavailable database. The health probe exercised an unavailable loopback port. The actual database integration tests used generated schemas in cx_audit_test.

To reproduce the broad run from the private QA snapshot, restore the backend test project from an approved package feed, build Release (including the apphost needed by launcher tests), build Debug tests and build Angular production. Supply TEST_POSTGRES_CONNECTION and ConnectionStrings__Postgres for the synthetic database with Pooling=false, set APOLLO_WORKSPACE_BROWSER=1 and redirect APOLLO_EVALUATION_OUTPUT_ROOT to QA. Use the synthetic Development routing settings supplied with the private snapshot. Leave live-test opt-ins unset. The following command runs the selected tests serially.

```powershell
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-build --no-restore --filter 'FullyQualifiedName!~Stage9RealServiceBusSmokeTests' --results-directory ../evidence --logger 'trx;LogFileName=repeat.trx' -- xUnit.ParallelizeTestCollections=false
```

The handoff README contains standalone archive build, publish and offline startup instructions. Full historical offline replay depends on the separately controlled QA fixtures. Case outcomes, environment, hashes and initial-attempt evidence are under tests/evidence. Machine-local full TRX files are retained at `D:\Apollo_Stage20_1_QA\evidence`.

## Release decision

The release is qualified for controlled engineering handoff. Hospital production activation requires the DBA's independently verified UHID/OP/note mapping and clinician entitlements, source metadata and trigger review, separate approved credentials and JSONB write permissions, and institutional Foundry authorization. SourceKind remains Wards and the EHIS read and write-back gates are disabled. Partially verified clinical results still require the applicable review policy. Clinical effectiveness, live hospital operation and live FHIR interoperability require separate qualification.
