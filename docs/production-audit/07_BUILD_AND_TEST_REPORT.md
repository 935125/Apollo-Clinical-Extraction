# Build, dependency and test report

Audit date: 7 December 2026 (Asia/Calcutta). Baseline: main / 51517814d8ea836762819821cb2b2a604d70c064. This is an execution report, not an assertion that skipped safety cases passed.

## Environment and safety preparation

Windows win-x64; .NET SDK 10.0.403, MSBuild 18.9.15, runtime/ASP.NET 10.0.14; Node v24.12.0, npm 11.6.2. No global.json pins the local SDK; CI requests 10.0.x. Both projects target net10.0 with nullable and warnings-as-errors. NuGet package locks and package-lock.json exist; Angular/TypeScript strict settings are enabled. CS1591 is the explicit documentation-warning suppression; no newly disabled warning/test/security control was introduced.

Inspected project scripts, test host replacements, opt-in attributes, database fixture creation/drop boundaries and launcher side effects before execution. Database/browser/live Foundry/Service Bus/fixture-setup/historical-evaluation opt-ins were absent or explicitly removed from the test process. TEST_POSTGRES_CONNECTION was not supplied. All actual inference in the executed endpoint tests used isolated test handlers; no hospital/database/live inference was requested. Start-Apollo service startup, EmrAdmin migration/seed, Docker, hospital proposal SQL and live metadata probes were not run.

## Command results

Commands ran from the repository root unless a frontend working directory is stated. Configuration/build artifacts were allowed; application source and lockfiles were not changed. The package restore/install retries below address sandbox process/network restrictions; compiler warnings and security auditing were not disabled.

| Command | Result / exit | Evidence |
|---|---|---|
| dotnet --info | Passed, exit 0 on final separate verification | Versions above; initial combined discovery ended nonzero because optional commands were unavailable |
| node --version / npm --version | Both passed, exit 0 on final separate verification | v24.12.0 / 11.6.2 |
| dotnet restore AIExtraction.slnx --locked-mode | Initial restricted attempt exit 1 | First minimal attempt had no output; normal/diagnostic retries reported failed MSBuild tasks, 0 warnings/0 errors |
| dotnet build AIExtraction.slnx --no-restore | Initial restricted attempt exit 1 | 0 warnings/0 compiler errors; canceled/failed task behavior |
| dotnet build AIExtraction.slnx -c Release --no-restore | Initial restricted attempt exit 1 | MSB5021 compiler task canceled; 1 warning/0 compiler errors |
| dotnet restore AIExtraction.slnx --locked-mode -m:1 -nr:false -p:BuildInParallel=false -v minimal | Restricted retry exit 1 | NU1900 vulnerability-feed access failures for both projects; no package advisory result was inferred |
| Same locked serial restore outside sandbox | **Passed, exit 0** | Both projects restored; backend/test projects each reported 1.6 seconds |
| dotnet build AIExtraction.slnx --no-restore -v minimal outside sandbox | **Passed, exit 0** | 0 warnings, 0 errors; 13.24 seconds |
| dotnet build AIExtraction.slnx -c Release --no-restore -v minimal outside sandbox | **Passed, exit 0** | 0 warnings, 0 errors; 15.37 seconds |
| frontend: npm ci with isolated temp cache / --no-fund --no-audit | Initial restricted attempt exit 1 | Environment npm offline=true, ENOTCACHED plus peer/cleanup warnings |
| frontend: npm ci --offline=false --prefer-offline --fetch-retries=0 --fetch-timeout=15000 --no-fund --no-audit | Restricted retry exit 1 | OS spawn EPERM; installation lifecycle could not run |
| Same npm ci outside sandbox, NG_CLI_ANALYTICS=false | **Passed, exit 0** | 476 packages added in 10 seconds; no package changes/automatic fixes |
| frontend: npm run build | **Passed, exit 0** | Production default; 3.564 seconds; no reported warnings |
| frontend: npm test -- --watch=false | **Passed, exit 0** | 3 files, 97 tests; 4.91 seconds; jsdom diagnostic: Window.confirm not implemented |
| dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore --logger trx;LogFileName=production-audit.trx --results-directory <isolated-temp>/test-results -v minimal | **Failed, exit 1** | 406 total: 296 passed, 1 failed, 109 skipped; reported test duration 10 seconds |
| dotnet list AIExtraction.slnx package --vulnerable --include-transitive --format json | **Passed, exit 0** | Both projects listed without vulnerable package entries; NuGet and local package sources reported |
| frontend: npm audit --json --offline=false --fetch-retries=0 --fetch-timeout=15000 | **Passed, exit 0** | 0 info/low/moderate/high/critical vulnerabilities; total 0; tree metadata reports 578 dependencies |
| dotnet publish backend/Apollo.Backend.csproj -c Release --no-restore -o <unique-isolated-temp-output> -v minimal | **Passed, exit 0** | Artifact inspected below |
| JSON syntax inspection | **Passed, exit 0** | 23 tracked JSON files parsed without errors; JSONC tsconfig files intentionally excluded from JSON parsing, but consumed by Angular build |
| Current/history secret pattern scans | **Completed, exit 0** | Metadata-only output; 229 tracked files inventoried, 1,288 historical text blobs scanned; details/limits in report 03 |

NuGet restore diagnostics include workload resolver fallback messages in diagnostic verbosity. They were not treated as confirmed missing-workload repository defects because the same installed SDK subsequently restored, compiled, tested and published successfully outside the restricted execution environment. No warning was suppressed to obtain the passing final builds. Readiness of a pristine empty-cache build on another OS is not established by this Windows/cached environment.

## Backend failure

### Apollo.Backend.Tests.EhisRecommendationTextTests.NoteEnvelope_ReturnsOnlyEnteredText(isJsonb: False)

Confidence: confirmed by executed test. Issue APOLLO-P1-003. Synthetic fixture only.

~~~text
Assert.Equal() Failure: Strings differ
           ↓ (pos 0)
Expected: "Blood tests for CBP, ESR, Creatinine and "···
Actual:   "{"note":"Blood tests for CBP, ESR, Creati"···
           ↑ (pos 0)
   at Apollo.Backend.Tests.EhisRecommendationTextTests.NoteEnvelope_ReturnsOnlyEnteredText(Boolean isJsonb) in D:\AI Extraction\backend\tests\EhisRecommendationTextTests.cs:line 19
   at InvokeStub_EhisRecommendationTextTests.NoteEnvelope_ReturnsOnlyEnteredText(Object, Span`1)
   at System.Reflection.MethodBaseInvoker.InvokeWithOneArg(Object obj, BindingFlags invokeAttr, Binder binder, Object[] parameters, CultureInfo culture)
~~~

The failing theory is the text-column branch; the jsonb branch passes. The PostgreSQL source-load/writeback counterpart is among the skipped tests, so raw-message preservation on either database representation was not demonstrated in this run. No test was modified, weakened, filtered away or retried until it passed.

## Published artifact inspection

Output directory was a unique temporary publish-ccffb6cae4944d9faff8af11fef8bf0a directory beneath the audit temp root. Publication is framework-dependent and requires the .NET 10 ASP.NET runtime.

Expected wwwroot contents were present: index.html, main-B2IIKLZB.js, chunk-NIKECH7V.js, chunk-KXJJNDXT.js, styles-2UDXSY75.css, apollo-logo.png and favicon.ico. Initial bundle is 275.14 kB (estimated transfer 73.78 kB); workspace lazy chunk is 75.94 kB (estimated transfer 17.09 kB). The .csproj maps frontend/dist/cx-review-ui/browser into wwwroot. Source-map files were not listed in the production wwwroot.

The artifact contains appsettings.json and appsettings.Development.json, backend binaries/dependencies, runtimes, web.config, PDB and embedded-resource-bearing assembly. It does not contain the test project as an application component or loose hospital migration scripts. Development settings are ordinary deployment content; explicit Production environment/secret injection and artifact minimization require release review. No published host was started, because doing so could consume configured hospital/database secrets; static packaging success is not runtime deployment proof.

## Skipped and blocked verification

109 backend cases were reported NotExecuted by the test runner. This includes PostgreSQL safety/migration/concurrency/role/writeback scenarios, all database-backed Playwright scenarios, live Foundry and Service Bus probes, historical external-evidence tests and sealed held-out qualification. These are distinct from the 1 failed case and 296 passes. Browser tests additionally need APOLLO_WORKSPACE_BROWSER=1 and a verified disposable cx_audit_test database; live-service opt-ins require separate explicit authorization and synthetic data.

No psql or Docker command was available on PATH during discovery. Bundled/local data clusters were not started or inspected as an audit database. A cluster listening on localhost is not approval to mutate it. Neither Foundry credentials nor hospital configuration present in Development user-secrets was used for a live test.

Unexecuted: fresh and upgrade migrations on real PostgreSQL, actual migration CLI rollback/failure behavior, database source identity, hospital view/procedure/ACL/fingerprint, concurrent writeback, pre/postcommit faults, post-response-loss reconciliation, real browser/layout/accessibility, clinical held-out accuracy, live model/Entra/ApiKey deployment, latency/throughput/soak, external FHIR/CSV importer compatibility, Linux CI replay, deployment/rollback/backup restore and alerting. Each remains a release qualification requirement; no missing evidence was marked passed.

### Complete skipped-case register

- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.EhisSource_OneOp_TwoEncounterNotes_SaveOnlySelectedRow_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.ProductionAngular_RealApi_ReadOnlyPostgres_OfflineFoundry_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.SeededS1Note_CompleteIndependentCandidate_PreservesAllCategories_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.SeededS1Note_SyntheticAuthorization_OfflineFoundry_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.Stage18_AllFiveCategories_MultipleOther_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.Stage18_Thyronorm_FiveAccordions_EmptyOther_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.Stage19_SavedExports_DesktopMobile_RealDownloads_NoInference_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.Stage20_Procedure_Jsonb_WriteBack_Download_Playwright
- Apollo.Backend.Tests.ClinicalWorkspaceBrowserTests.SuppliedProcedure_DifferingMessages_BlockWritebackAndKeepSelectedResult_Playwright
- Apollo.Backend.Tests.ClinicalWorkspacePostgresTests.IntegratedApi_HospitalReadOnlySource_OfflineFoundry_SqlLedger_ValidatedPostgresRoundTrip
- Apollo.Backend.Tests.ClinicalWorkspacePostgresTests.ReadOnlyHospitalAdapter_VerifiesBothSourceIdSpellings_ExactPatientJoinAndSourceIsolation
- Apollo.Backend.Tests.CompactClinicalExportTests.V0013Migration_UpgradesExistingV0012PlatformDb_AndFreshDb_AllowsCompactAndAuditJsonInserts
- Apollo.Backend.Tests.EhisRecommendationTextTests.NoteEnvelope_LoadsAsFreeText_AndWriteBackPreservesOriginalMessage
- Apollo.Backend.Tests.Evaluation.AuditRemediationTests.DiagnoseSavedFoundryCasesOffline
- Apollo.Backend.Tests.Evaluation.ClinicalSafetyTests.Safety_ConditionalChestXRay_RemainsConditional
- Apollo.Backend.Tests.Evaluation.ClinicalSafetyTests.Safety_MethotrexateWeekly_NeverExtractedAsDaily
- Apollo.Backend.Tests.Evaluation.ClinicalSafetyTests.Safety_NegatedPenicillinAllergy_IsNotRecordedAsConfirmedAllergy
- Apollo.Backend.Tests.Evaluation.ClinicalSafetyTests.Safety_PediatricWeightBasedDosing_PreservesExactDoseAndWeightContext
- Apollo.Backend.Tests.Evaluation.ClinicalSafetyTests.Safety_WarfarinAndInr_CorrelatesAnticoagulantWithMonitoring
- Apollo.Backend.Tests.Evaluation.HeldOutBenchmarkRunner.Benchmark_MicrosoftFoundry_DevelopmentCases
- Apollo.Backend.Tests.Evaluation.HeldOutBenchmarkRunner.SavedLegacyFoundryResponsesCannotMasqueradeAsCurrentSchema
- Apollo.Backend.Tests.Evaluation.HeldOutBenchmarkRunner.SealedFinalEvaluation_OnceAfterImplementationFreeze
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.DatabaseProcedureRejectsMismatchedOpNotePairsAndSourceStores
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.DeploymentProcedure_SavesJsonAndTimestamp_ForBothTimestampTypesAndPrecisions
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.DirectSpGetContract_WithoutAccessView_LoadsByOpNumberAndWritesExactNoteV2
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.EhisSearchOffersOnlyExistingAuthorizedOpAndNotePairs
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.IncorrectOrMissingUpdateTimestamp_RollsBackJsonAndTimestamp
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.LiveEhishydSchema_Int4IdAndJsonbMessage_UpdatesOnlyExactNoteAndUpdatedDate
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.SameOpDifferentEncounterMessages_SaveIndependently
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.SameOpIdenticalEncounterMessages_SaveIndependently
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.SharedSingleRole_DefaultsExpectedWriteRoleAndConnection_AndEnforcesColumnBoundary
- Apollo.Backend.Tests.ExactEncounterWriteBackTests.WriteBackRetryEndpoint_CommitsPersistedExtractionWithoutExtraFoundryCalls
- Apollo.Backend.Tests.FollowUpAuditTests.AccessDeniedDoesNotLeaveAnInFlightLeaseAndCanRecoverWithinBudget
- Apollo.Backend.Tests.FollowUpAuditTests.ActiveStagedResponseCannotBeRecoveredByASecondWorker
- Apollo.Backend.Tests.FollowUpAuditTests.ExpiredReservationFencesOldWorkerAndRestartRecoversWithoutNewInference
- Apollo.Backend.Tests.FollowUpAuditTests.IndependentS1ExpectationsSurviveProviderDatabaseExportAndWriteback
- Apollo.Backend.Tests.FollowUpAuditTests.KnownFailureRecoversWithinBudgetAndNewSourceGetsNewExecution
- Apollo.Backend.Tests.FoundryLiveSmokeTests.LiveFoundryDeployment_ExtractsFictionalClinicalNote_WithActualMetadata
- Apollo.Backend.Tests.FoundryLiveSmokeTests.LiveFoundryDeployment_ExtractsStage2Note_WithoutFallback
- Apollo.Backend.Tests.FoundryLiveSmokeTests.SingleAuthorizedLivePdfVerification_CapturesRawAndFinalAndPersistsToIsolatedPostgres
- Apollo.Backend.Tests.FoundryOnlyAuditTests.ChangingDeploymentOrPromptCannotResetTheSameJobsCallBudget
- Apollo.Backend.Tests.FoundryPostgresTests.EntityReviewWorkflow_ConcurrentSubmissions_ProduceStrictlyMonotonicUniqueVersionNumbers
- Apollo.Backend.Tests.FoundryPostgresTests.EntityReviewWorkflow_PersistsVersionHistory_ValidatesCodesAndComments_AndNeverOverwritesOriginalAiCandidate
- Apollo.Backend.Tests.FoundryPostgresTests.FailureDuringQuarantineInsert_RollsBackParentAndAllChildren_WithoutModelRetry
- Apollo.Backend.Tests.FoundryPostgresTests.HistoricalRun_WithNullProviderMetadata_RemainsReadable
- Apollo.Backend.Tests.FoundryPostgresTests.RuntimeRole_CanSaveAndReadWithoutSchemaOrDatabaseCreation
- Apollo.Backend.Tests.FoundryPostgresTests.Stage6_StaleConcurrentReview_Is409_AndAuditRemainsImmutable
- Apollo.Backend.Tests.FoundryPostgresTests.TextAndPdf_PrimaryAndRealOnnx_SaveOneParentWithChildrenAndProviderMetadata
- Apollo.Backend.Tests.LiveAuditProbeTests.ConfiguredHospitalMetadataOnly_NoPatientRowsOrMutations
- Apollo.Backend.Tests.LiveAuditProbeTests.OneSyntheticRequestValidatesConfiguredDeploymentWithoutDatabaseWrites
- Apollo.Backend.Tests.ProductionReleaseQualificationTests.InferenceExecutionLedger_EnforcesActiveReservedLease_SupportsKeyRingRotation_AndPurgesStagedPayloadOnCrashAfterSave
- Apollo.Backend.Tests.Stage12QueueTests.DevSessionEndpoint_CreatesRealServerSideSession_InDevelopmentLoopback
- Apollo.Backend.Tests.Stage12QueueTests.QueueApi_RequiresAuthentication_AndEnforcesStrictEncounterIsolation
- Apollo.Backend.Tests.Stage12_1UhidIsolationTests.SinglePatient_MultipleEncountersAndVersions_NeverMixesExtractions_AndPreservesBackendValidation
- Apollo.Backend.Tests.Stage13Top10QueueAndForensicsTests.QueueApi_ReturnsTop10IndividualSubmissionEvents_RetainsRepeatedPatientsAndFailedEvents_AndPaginates
- Apollo.Backend.Tests.Stage15E2EEnvironmentTests.CreateIsolatedRetainedSyntheticFixture
- Apollo.Backend.Tests.Stage16AdversarialAndResilienceTests.Gate42_DatabaseSchemaIncompatibility_BlocksBeforeFoundryCall_NeverReturnsSilentNull_AndRecoversAfterMigration
- Apollo.Backend.Tests.Stage16AdversarialAndResilienceTests.Gate43_And_Gate44_PostInferencePersistenceFailure_And_UnknownOutcomeCrash_NeverReInvokeFoundry
- Apollo.Backend.Tests.Stage18RecommendationTests.OfflineFoundry_AllFiveCategories_PersistAtomicallyAndRestoreFromPostgreSql
- Apollo.Backend.Tests.Stage18RecommendationTests.OtherAndLegacyRecords_RoundTripWithoutInventingEmptyLegacyArrays
- Apollo.Backend.Tests.Stage18RecommendationTests.RecommendationPersistenceFailure_RollsBackEveryCategory_WithoutRetryOrFallback
- Apollo.Backend.Tests.Stage19ExportTests.Migration_RuntimeAuditPermission_IsAppendOnly
- Apollo.Backend.Tests.Stage19ExportTests.RealPostgres_SnapshotAndLegacyRoundTrips_UnknownFields_Audit_NoExtractionWrites
- Apollo.Backend.Tests.Stage201ClosureTests.ExactFiveLineNote_ProducesSixGroundedFacts_FromPersistedResult
- Apollo.Backend.Tests.Stage20WriteBackTests.AllFivePopulatedCategories_SaveSecondNoteOnly_AndTimestampOnlyChangeRejectsStaleVersion
- Apollo.Backend.Tests.Stage20WriteBackTests.DatabaseExceptionContainingClinicalPayload_IsRedactedFromReceiptAndLogs_AndRolledBack
- Apollo.Backend.Tests.Stage20WriteBackTests.EndToEnd_Refcursor_MultipleNotes_FoundryValidation_ApolloPersistence_ExactJsonbCommitAndReadback
- Apollo.Backend.Tests.Stage20WriteBackTests.ExistingJsonConflict_Concurrency_AndDatabaseFailure_DoNotOverwriteOrLoseDownload
- Apollo.Backend.Tests.Stage20WriteBackTests.MappingAndApprovalGates_AndWrongTargetStore_FailClosed
- Apollo.Backend.Tests.Stage20WriteBackTests.ProposedAdditiveMigration_SyntheticSchemaOnly_IsIdempotent_PreservesSource_RejectsIncompatibleColumn
- Apollo.Backend.Tests.Stage20WriteBackTests.SourceChanges_WrongPatientOpNote_ArbitraryId_AndCsrf_AreDenied
- Apollo.Backend.Tests.Stage20WriteBackTests.TriggerMutation_RollsBack_SourceAndJson_AndWriterCannotEditMessage
- Apollo.Backend.Tests.Stage21ProcedureTests.SectionA_SuppliedV1_ContractBinding_MultiRowHazard_UpdatedDateDrift_AndProductionRefusal
- Apollo.Backend.Tests.Stage21ProcedureTests.SectionB_ProposedV2_CommitException_LockTimeout_ReadBackMismatch_SchemaFailure_AndPartialPolicy
- Apollo.Backend.Tests.Stage21ProcedureTests.SectionB_ProposedV2_ProcedureSecurityPreflight_RejectsPublicGrant_SecurityDefiner_WrongSha_AndOverloads
- Apollo.Backend.Tests.Stage21ProcedureTests.SectionB_ProposedV2_SingleAndMultiNote_IdentityRejection_AndStaleGuards
- Apollo.Backend.Tests.Stage21ProcedureTests.SectionC_EndToEnd_MandatoryFiveLineNote_SavesAtExtractCompletion_AndExportsMakeZeroModelOrSaveCalls
- Apollo.Backend.Tests.Stage22AuditRemediationTests.Stage22_Scenario02_SuppliedV1_ThreeNotesUnderOneOp_OverwritesAllThreeRows_WhileV2UpdatesOnlySelected
- Apollo.Backend.Tests.Stage22AuditRemediationTests.Stage22_Scenarios10_11_14_15_16_ConcurrentSaves_MissingProcedure_MissingExecute_AndMissingColumnPrivilege
- Apollo.Backend.Tests.Stage22AuditRemediationTests.Stage22_Scenarios17_18_And_S22_001_002_003_ReaderCursorOutsideTx_NullVisitRow_MissingUhid_AndReadPrivilegeGuards
- Apollo.Backend.Tests.Stage7BrowserFixtureTests.IsolatedBrowserFixture_CanSeedSavedProviderResultsWithoutCallingModels
- Apollo.Backend.Tests.Stage7PostgresTests.ExistingExtractionId_CannotOverwriteCandidateOrChildren
- Apollo.Backend.Tests.Stage7PostgresTests.FoundryHistoricalMentionsPersistWithoutBecomingActivePrescriptions
- Apollo.Backend.Tests.Stage7PostgresTests.V0008_TransactionRollbackAndReapply_PreserveExistingAuditRows
- Apollo.Backend.Tests.Stage8OptionalLiveTests.OptionalSingleAuthorizedGptRequest_NoRetries_NoFallback_NoApplicationDatabase
- Apollo.Backend.Tests.Stage8PostgresProvenanceTests.FoundryProvenanceSurvivesDatabaseReload
- Apollo.Backend.Tests.Stage9EmrTests.Test10_AiRouting_MicrosoftFoundryIsPrimary_FallbackOnlyOnEligibleFaults
- Apollo.Backend.Tests.Stage9EmrTests.Test11_DoctorCannotExecuteDirectExtraction_BlockedWith403_ClinicalAccessDenied
- Apollo.Backend.Tests.Stage9EmrTests.Test1_DoctorLogin_SucceedsWithValidCredentials_RejectsInvalidPassword_AndHandlesLockout
- Apollo.Backend.Tests.Stage9EmrTests.Test2_Authorization_DoctorACannotAccessDoctorBEncounterOrNote
- Apollo.Backend.Tests.Stage9EmrTests.Test3_Dashboard_AssignedEncountersLoadFromPostgresWithStatuses
- Apollo.Backend.Tests.Stage9EmrTests.Test4_Draft_CreateAndPersistDraft_NoOutboxEventPublished
- Apollo.Backend.Tests.Stage9EmrTests.Test5_Sign_CreatesImmutableSignedVersion_AndAtomicallyInsertsOutboxEvent
- Apollo.Backend.Tests.Stage9EmrTests.Test6_BrokerOutage_DisabledBroker_LeavesNoteSignedAndOutboxPending
- Apollo.Backend.Tests.Stage9EmrTests.Test7_Publish_SimulatedBroker_PublisherClaimsAndMarksPublished
- Apollo.Backend.Tests.Stage9EmrTests.Test8_Consume_WorkerProcessesSignedNote_ValidatesHash_LinksExtraction
- Apollo.Backend.Tests.Stage9EmrTests.Test9_DuplicateDelivery_IsIdempotent_DoesNotDuplicateExtractionLink
- Apollo.Backend.Tests.Stage9RealServiceBusSmokeTests.RealAzureServiceBus_SendReceiveCompleteAndIdempotency_Succeeds
- Apollo.Backend.Tests.Stage9SeedTests.DevelopmentSeeder_StoresUtcFixturesAndAuthenticatablePasswordHash
- Apollo.Backend.Tests.SuppliedProcedureAuditTests.ExactSuppliedRetrievalHandlesZeroMultipleAndConcurrentCursorCalls
- Apollo.Backend.Tests.SuppliedProcedureAuditTests.LegacyApprovalCannotEnableOpWideWrites_EvenWithOnlyOneRow
- Apollo.Backend.Tests.SuppliedProcedureAuditTests.LegacyApprovalCannotEnableOpWideWrites_ForDifferingOrIdenticalMessages
- Apollo.Backend.Tests.SuppliedProcedureAuditTests.MismatchedReadbackRollsBackAndConcurrentSavesCannotOverwrite
- Apollo.Backend.Tests.SuppliedProcedureAuditTests.ReadProcedureCannotSubstituteFabricatedClinicalText
- Apollo.Backend.Tests.SuppliedProcedureAuditTests.StaleSourceZeroRowsAndExistingJsonAreNeverOverwritten
- Apollo.Backend.Tests.SyntheticDataPrivacyGateTests.DirectApi_NeverTrustsClientSuppliedIsSyntheticFlag_AndRejectsWith422PiiLeakage
- Apollo.Backend.Tests.SyntheticDataPrivacyGateTests.OfflineFoundryContract_PermitsVerifiedSynthetic_PreservesStrictEvidenceValidation_AndRespectsFoundryToggle
- Apollo.Backend.Tests.SyntheticDataPrivacyGateTests.OfflineFoundry_PermitsAuthorizedSyntheticNoteWithFictionalHeaders_AndPreservesExactSourceText
- Apollo.Backend.Tests.SyntheticDataPrivacyGateTests.OfflineFoundry_RejectsUnallowlistedPatientWithIdentifiableText_AsSourceRequiresPrivacyReview

## Evidence integrity and reproducibility

TRX SHA-256: 62d01ddf6fc1345ed2c0a8642150e398ea503e3c67ee638a3884a1781535d4d6. The TRX is in the execution host temporary audit directory, not committed as a non-Markdown deliverable. Counts, failure details and all skipped case names are preserved above so this report is self-contained. Generated build/dependency outputs and temporary evidence are not application-source edits. Re-run at the recorded commit with the listed tool versions and approved qualification environments; retain fresh logs/artifact hashes for release approval.
