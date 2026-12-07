# Audit coverage and traceability

Audit date: 7 December 2026 (Asia/Calcutta). Initial/final inspected HEAD: 51517814d8ea836762819821cb2b2a604d70c064 on main. Initial worktree clean. Audit changes are limited to eleven Markdown reports under docs/production-audit. No existing tracked content was changed. HEAD has 51 commits; the reachable object scan includes other refs and is not limited to HEAD.

## Scope and review depth

229 tracked first-party repository files were inventoried, including hidden .github/frontend configuration. Textual manifests/configuration/contracts/SQL/source/tests were included in structural and targeted static searches. Twenty-three ordinary JSON files parsed successfully; TypeScript JSONC configuration was consumed by the production build. The source/dependency manifests compiled/restored with their locks, and the shipping artifact was inspected. No repository AGENTS.md was found by repository discovery.

Deep execution-path review concentrated on host/DI/middleware, authentication/authorization, Foundry routing/HTTP/schema/validation/ledger, workspace state/identity, EHIS retrieval/writeback, migration ordering/transaction ownership and export contracts. Review was not a claim that every line of every large helper, stylesheet, legacy UI and test fixture received a manual clinical/security interpretation. The per-file register below records this distinction instead of marking every inventoried file deeply reviewed.

Generated node_modules, bin, obj, dist, .angular, logs, temporary evidence, local database clusters and tool binaries were excluded from manual line-by-line review. Their dependency manifests, lockfiles, vulnerability metadata and relevant publication contents were inspected. Git objects were read for history scanning without switching branches or restoring old files. 1,288 historical text blobs were scanned; candidates were handled without exposing matched values. No old audit report was accepted as a current verification result.

## Material areas reviewed

| Area | Implementation evidence | Execution evidence | Remaining limits |
|---|---|---|---|
| Solution/dependencies/hidden CI | Two .NET projects; Angular application; locked manifests; CI workflow | Restore/install/build/advisory scans | Pristine other-OS build, signed artifact/SBOM, action-pinning policy |
| Host/security | Minimal APIs, startup services, CORS/HTTPS/JWT/cookie/CSRF/record boundary | Synthetic JWT/rate-limit/privacy tests | Real institutional identity/session flow absent; production proxy/keys unverified |
| Foundry/workflow | Sole registered extractor; strict live schema; deadlines/retries/model checks; durable lease flow | Offline provider and safety/grounding cases | No actual model/credentials/quota/region acceptance |
| Clinical helpers | Assertion/attribute/scope/relationship/completeness/terminology review and tests | Synthetic clinical rules pass except specified EHIS envelope regression | All languages/specialties, independently annotated held-out accuracy and licensing not certified |
| EHIS read/write | Read-only transactions; schema/cursor/store/roles; V2 capability/lock/conflict/timestamp/readback paths | Capability/stub tests; database scenarios not executed | P0 findings; no hospital metadata or additional triggers/RLS/ACL inspection |
| Platform migrations/repositories | V0001–V0013, current-schema storage, schema checks, snapshots/reviews/ledger | Unit/stub execution; actual migrations skipped | Fresh/upgrade/failure/retention/query/pool/load/backup tests |
| Active frontend | Workspace route/state/identity/cancellation/export/session rendering | Angular production build and 97 unit tests | Browser/database/visual/accessibility/production reauthentication |
| Legacy frontend/backend | Unreachable route/import/caller analysis; historical adapter | Some passing legacy unit tests | Not a supported production workflow; manual exhaustive review not claimed |
| Exports/FHIR/CSV | Full/compact schemas, projections, span/ID checks, formula neutralization | Offline schema/parity/stable-ID/formula tests | P2-011 auditRef stability; real importer/hospital FHIR profile untested |
| Worker | Registered services and consumer/outbox code reviewed | No actual background pipeline execution | Worker returns immediately; Service Bus/database tests skipped |
| Deployment/observability | Launcher/Compose/publish map, health, aggregate Meter/counters, logging boundaries | Published files/bundle sizes inspected | No actual deployment/rollback/restore/load/alerts/TLS rehearsal |

## Requirement-to-implementation and production-critical test mapping

A test name is evidence of coverage only when the status says executed. A skipped case is not a pass. In-memory/stub execution does not establish real database/procedure behavior.

| Required behavior | Implementation | Existing coverage | This audit / gap |
|---|---|---|---|
| Foundry-only every entry | Program.cs; ExtractionWorkflow; FoundryClinicalExtractor | FoundryOnlyAuditTests, FoundryWorkflowTests, ClinicalWorkspaceTests | Offline cases passed; worker entry inactive; no live provider |
| Invalid Foundry startup, all environments | ProviderStartupDiagnostics; ProviderRoutingPolicy | RequiredFoundryConfigurationIsValidatedAtStartupInEveryEnvironment | Passed for Development/Production/Staging |
| No runtime alternative/local provider | Program registration; application compile exclusions | ShippingAssemblyContainsNoLocalEngineOrInMemoryRepository | Passed |
| Unauthorized clinical record access | ClinicalDataAccessBoundary; EMR assignments; EHIS Entitled | Stage6SecurityTests; Stage9EmrTests; ExactEncounterWriteBackTests | Synthetic JWT tests passed; database isolation tests skipped; no-view bypass fails requirement |
| Empty EHIS yields no selectable note | EhisRecommendationSource Search/Load | EhisSearchOffersOnlyExistingAuthorizedOpAndNotePairs; SuppliedProcedureAuditTests | Database cases skipped; in-memory empty-source checks passed |
| Exact-note isolation | Save row lock/WHERE id+OP; V2 procedure | ExactEncounterWriteBackTests; Stage21/22 scenarios | Skipped |
| Stale source rejection | SourceHash/Version/updateddate checks | Extract_RejectsCsrfStaleSourceEmptyAndUnapprovedCloud_BeforeInference; database stale-source cases | Stub preflight passed; database cases skipped |
| Conflicting extraction rejection | Save SameDocument + V2 non-null conflict | ExistingJsonConflict_Concurrency_AndDatabaseFailure_DoNotOverwriteOrLoseDownload | Skipped; direct SQL bypass remains |
| Repeated identical saves / AlreadySaved | Save/SQL equality path, no UPDATE | Stage20/21/22/ExactEncounter suites | Skipped |
| Timestamp preservation/current transaction stamp | Target type/precision cast; CURRENT_TIMESTAMP | DeploymentProcedure_SavesJsonAndTimestamp_ForBothTimestampTypesAndPrecisions | Skipped |
| Concurrent writeback | Row locks, reauthorization, conditional UPDATE | Stage22_Scenarios10_11_14_15_16_ConcurrentSaves_MissingProcedure_MissingExecute_AndMissingColumnPrivilege | Skipped |
| Precommit verification rollback / postcommit honesty | Save readbacks and nullable committed | IncorrectOrMissingUpdateTimestamp_RollsBackJsonAndTimestamp; Stage21ProcedureTests | Skipped |
| Durable uncertain outcome reconciliation | Receipt response, /result recovery | Existing commit fault cases; no adequate durable receipt regression | P2-008; skipped real faults |
| UTF-16 evidence and Unicode | .NET offsets, unchanged source, export consistency | EvidenceOffsetsRemainUtf16AgainstTheUnchangedUnicodeSource; tampered-span tests | Passed offline; full multilingual clinical interpretation unqualified |
| Export JSON schemas | ClinicalExportFormats + two embedded schemas | CompactClinicalExportTests; Stage19ExportTests | Offline passed; DB audit schema/permissions skipped |
| Stable FHIR/CSV identities | ClinicalExportProjection.StableId and sorted fingerprint/occurrence IDs | StableIdentities_IgnoreRowOrdering_KeepDuplicateNamesAndMultipleRegimenAttributes | Passed offline |
| CSV formula safety | SpreadsheetValue + CSV roundtrip | CsvFormulaInjection_IsEscapedWithoutLosingOriginalCanonicalData | Passed offline |
| Compact auditRef matches obtainable full artifact | Build per-request audit bytes / independent download | Endpoint test checks schema/provenance, not paired-byte checksum | Missing meaningful checksum regression; P2-011 |
| Cross-patient frontend isolation | revision, unsubscribe, resetResult, identity comparison | clinical-workspace.spec.ts; actual Playwright cases | Synthetic unit tests passed; browser/database cases skipped |
| Session expiry clears clinical records | Session interceptor + workspace fail path | Existing UI tests do not prove clearing on expiry | Source defect P2-004; dedicated regression needed |
| Partial clinical findings visible | verificationState/status/template | Existing spec explicitly asserts verification badges are hidden | Tests pass but preserve P2-003 behavior; acceptance requires clinical review |
| Disabled writeback enforced | Capabilities/Enabled gate | Supplied V1/capability unit tests; DB/browser variants | Offline refusal passed; actual DB variants skipped |
| Reject OP-wide V1 regardless of legacy approvals | Exact V2 eligibility/name check | OpWideProcedureIsRejectedDespiteAllLegacyApprovals | Passed offline; direct V1 grants remain DBA concern |
| Persistent key/restart/rotation | StagedPayloadProtector + ledger | InferenceExecutionLedger_EnforcesActiveReservedLease_SupportsKeyRingRotation_AndPurgesStagedPayloadOnCrashAfterSave | PostgreSQL case skipped; blank-production-key regression missing |
| Fresh/upgrade V0013 | SQL migrations + CLI | V0013Migration_UpgradesExistingV0012PlatformDb_AndFreshDb_AllowsCompactAndAuditJsonInserts | Skipped; actual CLI omits V0013 |
| Clinical source envelopes | ExtractRecommendations; SourceRawMessage | NoteEnvelope_ReturnsOnlyEnteredText; NoteEnvelope_LoadsAsFreeText_AndWriteBackPreservesOriginalMessage | text-column unit branch FAILED; jsonb branch passed; DB case skipped |
| Signed-note lifecycle | EmrStore outbox, EmrConsumer, hosted service | Stage9EmrTests; Service Bus opt-in tests | Skipped; worker/broker hard-disabled by implementation |
| Independent clinical evaluation | HeldOutBenchmarkRunner, live synthetic cases | Sealed manifest/live/historical attributes | Skipped; no accuracy claim |
| Deployment recovery / monitoring | Publish map, health, Meter, launcher/Compose | Static publication/build | No rollout, restore, runtime proxy or alerting execution |

## Unverified operational dependencies and approvals

- Actual production clinician identity provider, session issuance/subject mapping, entitlement data and access revocation.
- Separate database/server identity, approved roles/memberships/ownership/PUBLIC grants, installed procedures/fingerprints, hospital triggers/RLS/rules and schema-type constraints.
- Approved disposable PostgreSQL/pgvector target and actual server identity before all test mutations; required browser runtime.
- Foundry deployment/target-model identity, Entra/API-key authorization, quota, regional processing and approved clinical data-processing policy.
- Independently annotated clinical corpus/thresholds, clinician review workflow, multilingual privacy coverage and terminology governance/licensing.
- Production host/reverse-proxy/TLS/secret stores/session-key persistence, runtime patching and access-log redaction.
- Database/backup encryption, retention/purge, tested key recovery and backup restoration, deployment/failed-migration rollback and RPO/RTO.
- Measured load/soak/resource ceilings, pool/queue behavior, monitoring/exporter/alert routes and accountable incident responders.
- Formal hospital clinical, security/privacy, DBA, operations and release approvals; no approval string was treated as evidence that approval occurred.

## Explicit unreviewed or incomplete areas

No live hospital metadata/rows, production services, external secret values, cloud resource state, backup media, deployment permissions or organizational records were inspected. No database/browser/live inference test ran. Binary PDF/image fixture contents were not independently clinically annotated or visually audited; filenames/manifests/publication were inventoried and fixture provenance remains an organizational responsibility. A pattern scan cannot certify that every encoded secret or patient identifier is absent. All branches of large clinical helpers/styles/legacy pages/test fixtures were not manually interpreted line by line; targeted paths and meaningful executed tests provide the stated coverage, not proof of absence of all defects.

No claimed external application, production service, hospital write or migration result was fabricated. Findings requiring reproduction are labeled. This evidence-limited decision must be revisited after remediation and the missing qualification, not promoted to a passing audit by accepting a numeric score.

## Complete tracked-file coverage register

Each row records the inspected baseline content fingerprint (SHA-256 prefix) and actual line count for text files. A fingerprint inventories content; it is not a security signature. Depth labels distinguish focused source review, test/tool verification, static inventory and binary-content limitations.

| Path | Lines / binary bytes | SHA-256 prefix | Review depth |
|---|---:|---|---|
| .github/workflows/ci.yml | 43 | 0824829cb9708efe | Targeted configuration/deployment/documentation consistency review |
| .gitignore | 39 | a133844458396bff | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| AIExtraction.slnx | 6 | c7f9f889613cb0d9 | Dependency/project manifest review + restore/build/advisory verification |
| Apollo Clinical Extraction.session.sql | 7 | 9304e98f6d88a223 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| Apollo-LaunchEnvironment.ps1 | 15 | cebc1f6b364d0240 | Targeted configuration/deployment/documentation consistency review |
| README.md | 889 | 0b9c822aebb1989f | Targeted configuration/deployment/documentation consistency review |
| SELECT current_database(), current_user;.sql | 6 | 3cf992d4a8926ce9 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| Start-Apollo.bat | 15 | 83a3c686fa501b8a | Targeted configuration/deployment/documentation consistency review |
| Start-Apollo.ps1 | 119 | 158897aaa7a48378 | Targeted configuration/deployment/documentation consistency review |
| backend/Apollo.Backend.csproj | 52 | 29fe7b5fd1a8833b | Dependency/project manifest review + restore/build/advisory verification |
| backend/Clinical/ActiveLearningFeedbackService.cs | 142 | 4b7f7cf3c6af7159 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalAssertionClassifier.cs | 116 | 8f08b2d5e53c6061 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalAttributeGrounding.cs | 67 | 77cd78f06471c7b3 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalCompletenessEvaluator.cs | 430 | f756965bc78b0f1d | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalEntitySpan.cs | 10 | 99f81f6d0622e5f2 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalObservability.cs | 125 | 2bd6afcffac895af | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalProviders.cs | 173 | b334528362343e95 | Focused execution-path source review + relevant test trace |
| backend/Clinical/ClinicalResultValidator.cs | 1676 | 32947379e3e8c397 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalReview.cs | 166 | 3d58e9bb337ad8da | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalSafetyRuleEngine.cs | 534 | 3733371f1b455bb8 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalSectionDetector.cs | 64 | 030d094d568daecd | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalTextRules.cs | 72 | 509b6526dbb78cee | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ClinicalValidationDiagnostics.cs | 77 | b53e969a7214d021 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ContextEngine.cs | 361 | bae1f2b923d5c8b7 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ExtractionCapacity.cs | 10 | 9ebf4a674a24bae2 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ExtractionWorkflow.cs | 513 | 5609907e44d072c4 | Focused execution-path source review + relevant test trace |
| backend/Clinical/FoundryClinicalExtractor.cs | 255 | 7922c9255081e956 | Focused execution-path source review + relevant test trace |
| backend/Clinical/FoundryClinicalSupport.cs | 239 | 942687a89af5efbd | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/FoundryNerProjection.cs | 43 | 1e5371e84f46155f | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/IndianOntologyResolver.cs | 470 | f333dfc384129e4f | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/InvestigationMentionRules.cs | 17 | 941b3149950cec53 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/LocalClinicalScope.cs | 214 | 5ce8fee2a5d0397e | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/MedicationAttributeExtractor.cs | 106 | 5afdf2cde4518a76 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/MedicationRelationshipEngine.cs | 406 | dc5378df2757d000 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/MicroCardBuilder.cs | 229 | 9cf4efd1a5d9ad3d | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/PdfTextReconstructor.cs | 395 | f6e8d1fed2bf8625 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/PosologyBinder.cs | 227 | e8b87b68012eea56 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/ProviderDiagnostics.cs | 63 | cf91182084164228 | Focused execution-path source review + relevant test trace |
| backend/Clinical/ProviderRoutingPolicy.cs | 91 | 51e263d218c1aefd | Focused execution-path source review + relevant test trace |
| backend/Clinical/RecommendationEvidenceValidator.cs | 299 | 5942f88764cad8f6 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/Terminology/clinical-recognition-v1.json | 2474 | dd5d4257d2b5d530 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/TerminologyVerification.cs | 193 | 0dadc597093b5575 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/VersionedClinicalTerminology.cs | 88 | 7d48f3502332e7d1 | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Clinical/terminology-verification.json | 625 | 2ee9c4c2175561de | Static/caller and targeted clinical-rule/test review; no exhaustive medical validation |
| backend/Configuration/LocalDevelopmentConfiguration.cs | 47 | 635199d61b730441 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Configuration/OpenApiEndpoints.cs | 171 | 64388d25d20ac5cf | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Configuration/PostgresConnectionPolicy.cs | 59 | 0ae828b0dc30309b | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Emr/EmrAdmin.cs | 154 | 457e3fd89d94b9a9 | Focused execution-path source review + relevant test trace |
| backend/Emr/EmrAuth.cs | 187 | c717699a988144e4 | Focused execution-path source review + relevant test trace |
| backend/Emr/EmrContracts.cs | 137 | 666057f3efa69ad0 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Emr/EmrEndpoints.cs | 210 | c8857f6f23f8cea4 | Focused execution-path source review + relevant test trace |
| backend/Emr/EmrMessaging.cs | 296 | 3fcb70c9db8f891e | Focused execution-path source review + relevant test trace |
| backend/Emr/EmrStore.cs | 418 | 1aef9fdd123bba02 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Exports/ClinicalExportEndpoint.cs | 106 | 84920986626f9b03 | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Exports/ClinicalExportFormats.cs | 267 | 85b3740fcd3e7a39 | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Exports/ClinicalExportProjection.cs | 187 | 5a6bf117a0c3f2c0 | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Exports/CompactClinicalExportProjection.cs | 962 | 24c86f6573a83836 | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Fhir/FhirR4Mapper.cs | 939 | 36ebab5789e1869a | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Models/Contracts.cs | 625 | 9ae008687bc05e79 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Nlp/ClinicalEmbeddingGenerator.cs | 157 | 4a7e49470473069a | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Program.cs | 840 | 0467e46146749c11 | Focused execution-path source review + relevant test trace |
| backend/Properties/AssemblyInfo.cs | 4 | dcbefd64856c4312 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Properties/launchSettings.json | 15 | 87d8182d207b9ad3 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Security/ArtifactChecksumVerifier.cs | 114 | ff9c310553d49a71 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Security/ClinicalApiSecurity.cs | 128 | 883cc35e118a165b | Focused execution-path source review + relevant test trace |
| backend/Security/ClinicalDataAccess.cs | 64 | 30fb772f33ba728b | Focused execution-path source review + relevant test trace |
| backend/Security/SyntheticDataPrivacyPolicy.cs | 127 | 0d35ce873d13c8b8 | Focused execution-path source review + relevant test trace |
| backend/Security/ZeroLeakageValidator.cs | 198 | 3cba5c3e3cb5344f | Focused execution-path source review + relevant test trace |
| backend/Storage/EntityReviewSnapshot.cs | 63 | 954721c6efcb1fbc | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Storage/IExtractionRepository.cs | 44 | 1aac7c85a8d81f8d | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Storage/InferenceExecutionLedger.cs | 676 | 4b16d055c4408a62 | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Storage/SqlExtractionRepository.cs | 1424 | e2ce4bcfb8de3e05 | Targeted persistence/export/concurrency path and test review; not exhaustive manual bodies |
| backend/Workspace/ClinicalExtractionWriteBack.cs | 257 | ec824f1b0b6f9d51 | Focused execution-path source review + relevant test trace |
| backend/Workspace/ClinicalJsonSaveEndpoints.cs | 30 | 5d439f30b549b9d2 | Focused execution-path source review + relevant test trace |
| backend/Workspace/ClinicalWorkspaceEndpoints.cs | 166 | 577afc4ca01ef127 | Focused execution-path source review + relevant test trace |
| backend/Workspace/EhisClinicalExtractionStoredProcedureWriter.cs | 89 | f78691ea1c9960fc | Focused execution-path source review + relevant test trace |
| backend/Workspace/EhisRecommendationSource.cs | 312 | 75645dd44ec66f5b | Focused execution-path source review + relevant test trace |
| backend/Workspace/HospitalRecommendationSource.cs | 158 | db78e0f9915494d8 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Workspace/OpNumberContract.cs | 27 | c72b8f97b59abf82 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Workspace/SuppliedEhisWriteBack.cs | 121 | 446b0442d98098ab | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/Workspace/WorkspaceCloudAuthorization.cs | 75 | 0d0677c2ca30cbd6 | Focused execution-path source review + relevant test trace |
| backend/Workspace/synthetic-workspace-15-v1.json | 482 | 8d8bfe2b51fc5496 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| backend/appsettings.Development.json | 58 | 42c055d4ba97718a | Targeted configuration/deployment/documentation consistency review |
| backend/appsettings.json | 77 | 8e259ccf3258bc49 | Targeted configuration/deployment/documentation consistency review |
| backend/contracts/enums.v1.json | 39 | e807519b57481290 | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/events/note-version-committed.v1.schema.json | 36 | 515cb3f26c8a8778 | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/exports/clinical-extraction.compact.v1.schema.json | 619 | 85cb273217e32eda | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/exports/clinical-extraction.export.v1.schema.json | 693 | 68e33d532410d98a | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/extraction/llm-extraction-output.v1.schema.json | 46 | 3a5d4bd764f09e9a | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/extraction/llm-extraction-output.v2.schema.json | 368 | faac6882847065a5 | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/internal/internal-ai-extraction.v1.schema.json | 179 | 8722f1539a85f1e6 | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/openapi/emr-integration.v1.yaml | 152 | af8bc0837b427ed9 | Contract/schema/route structure and relevant runtime/test parity review |
| backend/contracts/openapi/platform-api.v1.yaml | 778 | 9947178a88478aac | Contract/schema/route structure and relevant runtime/test parity review |
| backend/db/emr-simulator/migrations/V0001__baseline_emr_simulator.sql | 83 | 39ac9de01e3961ec | Reference-schema structural review; not active clinical runtime |
| backend/db/emr-simulator/migrations/V0002__outbox_leasing.sql | 15 | 25a53ac3f7955209 | Reference-schema structural review; not active clinical runtime |
| backend/db/hospital-proposals/AUDIT__ehis_privileges_REVIEW_ONLY.sql | 34 | 4ab36c3a7b23a95b | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql | 150 | 1add13ea57ae3506 | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql | 145 | 899112d2b45c3270 | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/ROLLBACK__ehis_exact_note_v2.sql | 20 | f674f03e497a6dec | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/STAGE20__configuration_DISABLED.example.json | 27 | aa1a3f75b50204b6 | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/STAGE20__extraction_json_PROPOSED_DO_NOT_AUTO_RUN.sql | 14 | bf0f8d932095e8ab | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/STAGE20__metadata_preflight_READ_ONLY.sql | 12 | da730bdd2a74418c | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/STAGE21__configuration_DISABLED.example.json | 34 | abcf749432bc63aa | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/STAGE21__exact_note_v2_REVIEW_ONLY.sql | 84 | 357ef7591882ebc4 | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/hospital-proposals/STAGE21__metadata_READ_ONLY.sql | 12 | d40b1ea106ed66a9 | Procedure/privilege/lifecycle source review; SQL not executed |
| backend/db/platform/migrations/V0001__baseline_platform.sql | 556 | ff193d8c257df16f | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0002__extraction_runs_persistence.sql | 84 | 4122efa6fa3c3751 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0003__oov_quarantine_active_learning.sql | 27 | 60862cdf905d9876 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0004__semantic_vector_search_and_safety.sql | 32 | cc33480de2029e04 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0005__unified_text_pdf_extractions.sql | 13 | d4a0c5fc7eb9086c | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0006__provider_provenance.sql | 4 | f1c5d912588f2283 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0007__runtime_role_grants.sql | 18 | e670607e7abad944 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0008__clinical_review_audit.sql | 27 | a981ed2876b41fc8 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0009__doctor_emr.sql | 101 | 163b4077d0cc77f3 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql | 109 | ae2c37b1ea99a54f | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0011__complete_recommendation_categories.sql | 15 | 407d19ad1b3d3cc9 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0012__structured_exports.sql | 30 | 568c2cb45eb6d511 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/db/platform/migrations/V0013__compact_export_audit_formats.sql | 8 | b029101e5def4002 | Migration ordering/schema/transaction/grant review; SQL not executed |
| backend/infra/docker/docker-compose.yml | 22 | a60112c76f408df7 | Targeted configuration/deployment/documentation consistency review |
| backend/packages.lock.json | 245 | 3ba9a65669749dc9 | Dependency/project manifest review + restore/build/advisory verification |
| backend/tests/ApiEndpointTests.cs | 506 | 6131ace4a1ffcdc7 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Apollo.Backend.Tests.csproj | 34 | cb40647a15030bf2 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/ClinicalWorkspaceBrowserTests.cs | 153 | 3fea5586cff189ab | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/ClinicalWorkspacePostgresTests.cs | 77 | 8a58ce29d7ac4275 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/ClinicalWorkspaceTests.cs | 271 | 06429590e88f74e3 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/CompactClinicalExportTests.cs | 549 | 0fa311c4635efc0a | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/EhisRecommendationTextTests.cs | 62 | 4ebacccd8a0336d1 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/AuditRemediationTests.cs | 326 | b984907b6176a3c1 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/ClinicalEvaluator.cs | 187 | bf2fd2c5eb768de7 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/ClinicalSafetyTests.cs | 122 | ac3806e82d72ec24 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/Fixtures/Inpatient_Cardiology_Pulmonology_Discharge_Summary.pdf | 153130 bytes | 06ec68d60afc1a60 | Inventoried; binary contents not independently annotated/visually audited |
| backend/tests/Evaluation/FoundryEvaluationBudget.cs | 89 | d69396f2aa9acf37 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/HeldOutBenchmarkRunner.cs | 371 | 57e9132d5ee21b10 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/held_out_cases.json | 270 | 55c343dad9cfdc78 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Evaluation/validator_fix_aml_source.json | 7 | b06fee33ea6f48a4 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/ExactEncounterWriteBackTests.cs | 417 | bd278bf2453e3c8a | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FollowUpAuditTests.cs | 293 | 3d50beeede42bb37 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryEvidenceResilienceTests.cs | 205 | 4313af8640878352 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryLiveSmokeTests.cs | 334 | 40a5a87874f6d866 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryOnlyAuditTests.cs | 146 | 86b03cf4f1a757f5 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryPostgresTests.cs | 284 | 4f7319880f5ddb8d | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryValidatorOncologyTests.cs | 96 | 9027b51a67598a42 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryValidatorSafetyTests.cs | 171 | 7fcedf0854ac399f | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/FoundryWorkflowTests.cs | 380 | f8990f469f6d0864 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/HistoricalReportFactAttribute.cs | 19 | af007220347ad1c4 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/LiveAuditProbeTests.cs | 160 | 16605ca8ca4662ab | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/LiveFoundryTestHost.cs | 59 | f5ddeaf96c0eb499 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/ProductionReleaseQualificationTests.cs | 310 | 4a54aa09858d0a3f | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/SecurityTests.cs | 83 | 7fd651b0447074ad | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage12QueueTests.cs | 169 | 894bfff8e840aa37 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage12_1UhidIsolationTests.cs | 176 | 699862a2728a7e7b | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage13Top10QueueAndForensicsTests.cs | 207 | cd1c127dcac904ca | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage15E2EEnvironmentTests.cs | 46 | b3f43d00f10cf855 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage16AdversarialAndResilienceTests.cs | 648 | 047d05f21e552612 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage16HeldOutClinicalEvaluationTests.cs | 281 | 7c630bb825a9bf7a | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage18RecommendationTests.cs | 265 | da8ccfdb50710c41 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage19ExportTests.cs | 258 | adcc7563bfe55f25 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage201ClosureTests.cs | 87 | 30ea279f8549ebcc | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage20WriteBackTests.cs | 270 | c59e731c111044f8 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage21ProcedureTests.cs | 562 | 90fd6837b3cedbb4 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage22AuditRemediationTests.cs | 275 | c44ae34761d02d04 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage6ClinicalAttributeTests.cs | 24 | 95da59d174bd489d | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage6SecurityTests.cs | 129 | af6bac2facdf97e0 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage7BrowserFixtureTests.cs | 39 | b49c224574d388bf | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage7ClinicalRulesTests.cs | 3 | 0bf80edeb8b7e746 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage7IntegrityTests.cs | 40 | 99614a65adf3ea34 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage7PostgresTests.cs | 73 | 2e4194c32e674707 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage8ConfigurationTests.cs | 113 | 0a8e527e636a1d92 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage8OptionalLiveTests.cs | 59 | 29701fb9599bbce3 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage8PostgresProvenanceTests.cs | 35 | 3a5a59b3888a23e2 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage8RoutingTests.cs | 66 | a80fd8b5e1ea4281 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage9EmrTests.cs | 661 | ff3231f1beb1c983 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage9RealServiceBusSmokeTests.cs | 207 | a7ecac309b24abab | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/Stage9SeedTests.cs | 44 | 20bc3cd8fa6808df | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/SuppliedProcedureAuditTests.cs | 149 | fe6780c5fe913786 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/SyntheticApiFoundry.cs | 51 | 347bbbe0bfc711c5 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/SyntheticDataPrivacyGateTests.cs | 446 | f0a98d6633aaae8a | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/TestDoubles/InMemoryClinicalExportAudit.cs | 7 | a40a19533f54719f | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/TestDoubles/InMemoryExtractionRepository.cs | 221 | 5841bfcc1f330d59 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/TestDoubles/InMemoryInferenceExecutionLedger.cs | 294 | 1669644995a1b548 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/TestHostIsolation.cs | 14 | 301ed5eeb4787050 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/WorkspaceCloudAuthorizationTests.cs | 157 | 8b5ac9bc2fc3e456 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/isolated-postgres-schema.sql | 69 | 726eccf54d07bfcc | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| backend/tests/packages.lock.json | 671 | 0217229a1faff328 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| frontend/.editorconfig | 17 | 9da1d179fa691e79 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/.gitignore | 44 | ae6d22f040c44292 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/.prettierrc | 12 | 7bbd911f1ad35a68 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/angular.json | 82 | bf798e64f48610ca | Targeted configuration/deployment/documentation consistency review |
| frontend/e2e/exact-encounter-writeback-e2e.mjs | 39 | 5282157e66ad6b54 | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/e2e/final-workspace-e2e.mjs | 110 | 8981aabc135c91b5 | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/e2e/stage18-recommendations-e2e.mjs | 72 | 4a2420c8c911f656 | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/e2e/stage19-exports-e2e.mjs | 89 | 36a1fb87b1a389ba | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/e2e/stage20-writeback-e2e.mjs | 96 | 6fe0e8ebb8b7feb9 | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/e2e/supplied-procedure-policy-e2e.mjs | 31 | 7a6525b5566e8407 | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/e2e/synthetic-foundry-authorization-e2e.mjs | 55 | 87f98c71f1ae2e27 | Harness/side-effect and scenario inventory; browser execution skipped |
| frontend/package-lock.json | 8757 | 2f134100bb36ced2 | Dependency/project manifest review + restore/build/advisory verification |
| frontend/package.json | 40 | ab4a95695c4eaaa6 | Dependency/project manifest review + restore/build/advisory verification |
| frontend/proxy.conf.json | 22 | 7110a776b49bc00e | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/public/apollo-logo.png | 284963 bytes | 550dd0c1d9e48cf1 | Inventoried; binary contents not independently annotated/visually audited |
| frontend/public/favicon.ico | 15086 bytes | f9102be80297c052 | Inventoried; binary contents not independently annotated/visually audited |
| frontend/src/app/app.config.ts | 21 | 41f0c31d88a729d6 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/app.html | 1622 | 7dc1e66e8fe8b339 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/app.routes.ts | 17 | e69c84717220733d | Focused execution-path source review + relevant test trace |
| frontend/src/app/app.scss | 1587 | 84d7394f66c36c52 | Build validation and layout structure inventory; no visual/accessibility audit |
| frontend/src/app/app.spec.ts | 857 | 285eb93b80857e8a | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| frontend/src/app/app.ts | 1065 | 853f498fac96109c | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/clinical-note-sections.ts | 189 | af7cf613f22d1153 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/dashboard.ts | 747 | 2c01c2626e69458f | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/emr-api.ts | 114 | 93a236a1082aa0a8 | Focused execution-path source review + relevant test trace |
| frontend/src/app/emr/emr.scss | 1929 | c4b017df0e2045c1 | Build validation and layout structure inventory; no visual/accessibility audit |
| frontend/src/app/emr/emr.spec.ts | 220 | eadda7e0596c92a8 | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| frontend/src/app/emr/extraction-status.ts | 40 | b3395f96d5d1da46 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/login.ts | 219 | d6c6c7c2b37f82d9 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/note-editor.ts | 547 | f354b35a7349b8bf | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/portal-shell.ts | 49 | b68e6002b0e0c8dd | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/emr/restricted-view.ts | 89 | bfc3548d7a0dbc41 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/models/extraction.model.ts | 344 | e2eb2b63fd7cce42 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/services/extraction.service.ts | 151 | 0d4f08ebd2664cc8 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/app/workspace/clinical-workspace.html | 68 | d51aedb1857795f0 | Focused execution-path source review + relevant test trace |
| frontend/src/app/workspace/clinical-workspace.scss | 37 | 344b48c0c21331ba | Build validation and layout structure inventory; no visual/accessibility audit |
| frontend/src/app/workspace/clinical-workspace.spec.ts | 350 | 35d0283efdd6ec8d | Compiled/discovered/executed or explicitly skipped; targeted suite/fixture review |
| frontend/src/app/workspace/clinical-workspace.ts | 334 | 0f1a5b8179a98576 | Focused execution-path source review + relevant test trace |
| frontend/src/app/workspace/workspace-api.ts | 59 | 6a29d29003516784 | Focused execution-path source review + relevant test trace |
| frontend/src/index.html | 16 | 6ceb46fd7773d9ba | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/main.ts | 6 | a0d3b1eabbe4a723 | Inventoried/static-scanned; compiled/built where applicable; targeted structure review |
| frontend/src/styles.scss | 85 | 465cafd521eda0f4 | Build validation and layout structure inventory; no visual/accessibility audit |
| frontend/tsconfig.app.json | 15 | 33c72ad2ebdc8048 | Targeted configuration/deployment/documentation consistency review |
| frontend/tsconfig.json | 33 | 2031c6eeaaa0d915 | Targeted configuration/deployment/documentation consistency review |
| frontend/tsconfig.spec.json | 15 | cb4eb7ca14ffd7ab | Targeted configuration/deployment/documentation consistency review |
