# Complete issue register

Audit date: 7 December 2026. Baseline: main at 51517814d8ea836762819821cb2b2a604d70c064. Reports only; no application corrections were applied. All reproduction instructions involving data mutations are for a separately approved disposable cx_audit_test database/clone with synthetic records only. No production/hospital writes were executed.

Twenty-one findings: P0=2, P1=7, P2=11, P3=1, P4=0. Missing live/operational evidence is listed separately in reports 07, 08 and 11. Source evidence establishes a reachable implementation/configuration condition, not that a hospital has deployed or suffered it. Severity does not imply that a probable runtime outcome was reproduced.

## APOLLO-P0-001 — EHIS encounter authorization can be disabled at both read and procedure boundaries

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P0-001 |
| Severity | P0 |
| Title | EHIS encounter authorization can be disabled at both read and procedure boundaries |
| Category | Security / EHIS |
| Location | backend/Workspace/EhisRecommendationSource.cs:27–35, 207–231, 260–269; backend/Workspace/ClinicalExtractionWriteBack.cs:199–222; backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql:100–107 |
| Affected component | OptionalView, SearchByOpNumberCore, LoadCore, Save, V2 procedure |
| Evidence | Empty/none AccessView returns null. Direct OP lookup never uses subject; Load skips Entitled when View is null. V2 checks access only IF to_regclass(access_view) IS NOT NULL. ExactEncounterWriteBackTests.cs:380 explicitly tests successful operation without the view. |
| Expected behavior | Every clinical read and write must verify current subject entitlement to the exact encounter note; absent entitlement infrastructure must deny access. |
| Actual behavior | A configured and approved source can return arbitrary known OP/note records without subject entitlement; missing database view also removes the procedure boundary. |
| Root cause | Entitlement is implemented as an optional adapter capability instead of a mandatory security invariant. |
| Production impact | Authenticated clinicians can access unrelated encounters in the no-view configuration. Writeback can also proceed without the required entitlement boundary. |
| Clinical impact | Cross-patient disclosure and unauthorized note extraction/save. |
| Reproduction | On an approved disposable clone only, remove/disable AccessView, sign in as an unassigned synthetic doctor, and request another synthetic OP/note. Do not run against hospital data. |
| Recommended fix | Reject absent/empty/none AccessView outside isolated tests; require the view in the approved procedure; verify exact subject/UHID/OP/note entitlement on every path. |
| Regression tests | Unassigned subject, absent view, empty/none setting, revoked assignment, altered UHID and exact note mismatch must all fail closed, including direct procedure calls. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | Yes — both scenarios when the bypass configuration is permitted. |

## APOLLO-P0-002 — Hospital output-column grants permit bypassing the controlled V2 write path

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P0-002 |
| Severity | P0 |
| Title | Hospital output-column grants permit bypassing the controlled V2 write path |
| Category | Database / clinical integrity |
| Location | backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql:43–50; backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql:62, 109–128; backend/Workspace/ClinicalExtractionWriteBack.cs:189–197 |
| Affected component | Hospital runtime role and SECURITY INVOKER procedure |
| Evidence | The role receives UPDATE(ai_extraction_fields,updateddate) on the table. V2 is SECURITY INVOKER; no shipped output-update enforcement trigger or RLS policy requires its conflict/source checks. The application privilege guard explicitly accepts these direct grants. |
| Expected behavior | The application's database identity must be unable to overwrite conflicting extractions or bypass exact-note/source/entitlement controls. |
| Actual behavior | The same database identity can issue direct UPDATE on any qualifying table row, including replacing an existing extraction or assigning an arbitrary timestamp. |
| Root cause | Column-level restrictions protect source columns but do not enforce the approved mutation semantics or row authorization. |
| Production impact | A buggy or unauthorized SQL path using application credentials can circumvent V2, approval references, source validation and conflict handling. No such SQL was executed. |
| Clinical impact | Conflicting extraction data can be overwritten, producing unsafe clinical provenance and hospital data corruption. |
| Reproduction | Only in a disposable clone, connect as the application role and attempt direct replacement of a non-null conflicting output on a different synthetic note; current grants permit it absent additional hospital controls. |
| Recommended fix | DBA-design an enforceable database mutation boundary, for example a narrowly owned audited routine with no direct output DML, or equivalent mandatory triggers/RLS with trusted subject binding. Review any SECURITY DEFINER design carefully; do not simply flip the existing flag. |
| Regression tests | Application-role direct SQL cannot overwrite conflicts, mutate an unauthorized note, fabricate updateddate, or avoid mandatory source checks; approved V2 operations remain functional. |
| Confidence | Confirmed by source-code analysis; deployed hospital-specific additional controls are unverified. |
| Release blocker | Yes — writeback-enabled; keep write privileges unavailable in a read-only deployment. |

## APOLLO-P1-001 — No implemented production authentication path can establish the required workspace session

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-001 |
| Severity | P1 |
| Title | No implemented production authentication path can establish the required workspace session |
| Category | Authentication / deployment |
| Location | backend/Emr/EmrEndpoints.cs:28–65; backend/Emr/EmrAuth.cs:33–56; backend/Workspace/ClinicalWorkspaceEndpoints.cs:33; backend/Security/ClinicalApiSecurity.cs:29–30; frontend/src/app/app.routes.ts:8–16; frontend/src/app/workspace/clinical-workspace.ts:77–98 |
| Affected component | DoctorEmr authorization, cookie issuance, institutional entitlement adapter |
| Evidence | Login returns 503 outside Development; dev-session is Development/loopback-only. DoctorEmr authenticates ApolloDoctor cookies only. No OIDC callback or token-to-cookie exchange is registered. The shipped IClinicalDataAccess is DenyUnconfiguredClinicalAccess. Angular only routes to the workspace and supplies no bearer credentials. |
| Expected behavior | An authorized hospital clinician can authenticate in Production and access only entitled workspace records. |
| Actual behavior | A new production user cannot obtain the required session through any implemented flow. Configuring Authority/Audience alone does not connect institutional identity to DoctorEmr. |
| Root cause | Development authentication was retired from Production without a replacement institutional session and subject-mapping implementation. |
| Production impact | Primary hospital workspace is unusable for new production sessions; standalone institutional clinical APIs also deny access by default. |
| Clinical impact | Clinical workflow unavailable; using Development/demo mode to work around it would violate release controls. |
| Reproduction | In an isolated Production host with synthetic configuration, observe /auth/login rejection and cookie-only DoctorEmr policy; a valid institutional bearer alone cannot satisfy that policy. |
| Recommended fix | Implement and qualify an approved institutional authentication/session flow and immutable subject-to-clinician mapping; implement scoped IClinicalDataAccess where standalone APIs remain supported. |
| Regression tests | Fresh production login, role mapping, entitlement enforcement, session expiry/revocation, logout, cross-patient denial, and browser reauthentication using real middleware. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | Yes — both scenarios. |

## APOLLO-P1-002 — Blank ledger encryption settings silently select an ephemeral process key

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-002 |
| Severity | P1 |
| Title | Blank ledger encryption settings silently select an ephemeral process key |
| Category | Security / recovery |
| Location | backend/Program.cs:129–139; backend/Storage/InferenceExecutionLedger.cs:184–197 |
| Affected component | Ledger registration and StagedPayloadProtector.ResolveKeyRing |
| Evidence | Program checks the configured key with null coalescing, which accepts empty/whitespace strings. ResolveKeyRing returns FallbackProcessKey for whitespace or an empty parsed key ring. |
| Expected behavior | Outside Development, startup must require persistent valid high-entropy key material; invalid key rings must be rejected. |
| Actual behavior | A blank or delimiter-only non-null setting is accepted and encrypts staged responses with a random key unique to the process. Validation is lazy rather than a startup gate. |
| Root cause | Presence checking and cryptographic key parsing have different validity definitions; the production path can reach a test/development fallback. |
| Production impact | After restart or across replicas, paid inference responses become unreadable and require manual reconciliation. Weak nonblank keys are also not strength-validated. |
| Clinical impact | Delayed or unavailable extraction recovery; provenance continuity cannot be assumed. |
| Reproduction | Offline only: supply empty/whitespace or delimiter-only key material and inspect ResolveKeyRing; a second process cannot decrypt bytes sealed with the first process fallback. |
| Recommended fix | Validate a nonempty persistent key ring and entropy/format at startup; prohibit process-key fallback for the production SQL ledger; rehearse rotation and cross-instance decryption. |
| Regression tests | Null, empty, whitespace, delimiter-only and weak keys fail production startup; valid keys decrypt across processes/restarts; old keys support controlled rotation. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | Yes — both scenarios. |

## APOLLO-P1-003 — EHIS JSON note envelopes in text columns fail the existing clinical-source regression

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-003 |
| Severity | P1 |
| Title | EHIS JSON note envelopes in text columns fail the existing clinical-source regression |
| Category | EHIS / clinical text |
| Location | backend/Workspace/EhisRecommendationSource.cs:62–64, 302–310; backend/tests/EhisRecommendationTextTests.cs:14–20, 33–59 |
| Affected component | ExtractRecommendations and source raw-message preservation |
| Evidence | Executed test NoteEnvelope_ReturnsOnlyEnteredText(isJsonb: False) fails at line 19: expected clinical text, actual serialized object beginning with a note property. The method immediately returns raw when isJsonb is false. SourceRawMessage is populated only for jsonb columns. |
| Expected behavior | Recognized note envelopes in supported column types yield exact entered text while preserving the original database message for writeback verification. |
| Actual behavior | Text/varchar envelope JSON, including escaped line breaks, reaches the clinical workflow as serialized source text. The database integration counterpart was skipped. |
| Root cause | Envelope interpretation and raw-message preservation are coupled to PostgreSQL storage type rather than supported message content. |
| Production impact | Required backend suite fails. Evidence, source hashes and rendered text differ from the intended clinical note for this supported representation. |
| Clinical impact | Potential extraction omissions and misaligned evidence; no live-model accuracy impact was measured. |
| Reproduction | Run the named existing test with isJsonb=false; synthetic input only. It fails without database or network access. |
| Recommended fix | Define and implement content-aware envelope handling for supported storage types; preserve original raw message whenever unwrapping occurs; retain unrelated/free-text input unchanged. |
| Regression tests | Both column types, multiline/quotes/Unicode, unrelated JSON, null/malformed envelopes, source hash/evidence, and exact-note writeback preserving raw message. |
| Confidence | Confirmed by executed test. |
| Release blocker | Yes — both scenarios. |

## APOLLO-P1-004 — Registered signed-note processing never publishes or consumes events

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-004 |
| Severity | P1 |
| Title | Registered signed-note processing never publishes or consumes events |
| Category | Background processing |
| Location | backend/Emr/EmrAuth.cs:61–69; backend/Emr/EmrMessaging.cs:163–185; README.md:13, 46, 192 |
| Affected component | INoteBroker registration and EmrMessagingService.ExecuteAsync |
| Evidence | DI unconditionally registers DisabledNoteBroker. ExecuteAsync logs that processing is disabled and returns Task.CompletedTask; publish/consume wiring is commented out. Configuration cannot activate it. |
| Expected behavior | The advertised signed-note workflow either processes durable events with bounded recovery, or is explicitly excluded and removed from the released feature contract. |
| Actual behavior | Signed notes/outbox rows can be created, but the registered host never drains them even when messaging mode/inference flags request processing. |
| Root cause | Deferred implementation is shipped with active feature documentation and configuration surface. |
| Production impact | Signed-note extraction jobs remain pending indefinitely; there is no working hosted recovery loop. |
| Clinical impact | Delayed or absent extraction for signed clinical notes; downstream clinicians may wait for results that will never arrive. |
| Reproduction | Offline source/DI inspection: configure Simulated or AzureServiceBus mode and inspect resolved broker/ExecuteAsync. Do not send any real broker messages. |
| Recommended fix | Restore supported broker registration and worker lifecycle with approved privacy gates and durable recovery, or formally remove the feature from the release scope and documentation. |
| Regression tests | Run actual hosted worker end-to-end with synthetic durable outbox, restart, poison event, bounded retries, cancellation and broker outage; direct EmrConsumer tests alone are insufficient. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | Yes — both scenarios under the requested signed-note release scope. |

## APOLLO-P1-005 — The shipped migration CLI never applies V0013 export-format support

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-005 |
| Severity | P1 |
| Title | The shipped migration CLI never applies V0013 export-format support |
| Category | Migrations / exports |
| Location | backend/Emr/EmrAdmin.cs:60–73; backend/db/platform/migrations/V0012__structured_exports.sql:9; backend/db/platform/migrations/V0013__compact_export_audit_formats.sql:3–7; backend/Apollo.Backend.csproj:35 |
| Affected component | EmrAdmin.Run --emr-migrate |
| Evidence | The CLI loads V0009–V0012 and reports completion; it never reads embedded V0013. V0012 permits only json/fhir/csv, whereas the export endpoint accepts compact-json and audit-json and records the requested format. |
| Expected behavior | The supported migration path installs the complete schema required by every advertised export format. |
| Actual behavior | A database initialized/upgraded solely through this CLI retains the V0012 constraint and rejects compact-json/audit-json audit insertion. Manual V0013 application can avoid this specific defect. |
| Root cause | An embedded migration was added without updating the migration execution sequence. |
| Production impact | Advertised audit/compact export downloads fail when audit insertion violates the stale constraint. |
| Clinical impact | Audit/provenance artifacts become unavailable; hospital audit-json rendering itself does not insert this export-audit row. |
| Reproduction | On a disposable V0008/baseline database, use the CLI and inspect the format constraint; exercise audit-json download with synthetic data. |
| Recommended fix | Use one ordered, versioned, complete migration runner or explicitly remove the incomplete CLI; include V0013 and subsequent supported upgrades. |
| Regression tests | Fresh and V0012-upgrade databases allow all five audit formats after the actual shipped migration command; migration reruns preserve records. |
| Confidence | Confirmed by source-code analysis; database reproduction not executed. |
| Release blocker | Yes — both scenarios using the shipped CLI migration path. |

## APOLLO-P1-006 — Migration CLI and embedded SQL both own the same transaction

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-006 |
| Severity | P1 |
| Title | Migration CLI and embedded SQL both own the same transaction |
| Category | Migrations / reliability |
| Location | backend/Emr/EmrAdmin.cs:20, 39, 58–59; backend/db/platform/migrations/V0010__stage16_schema_recovery_and_inference_ledger.sql:6, 109 |
| Affected component | CLI V0009/V0010 migration transaction |
| Evidence | The CLI starts an NpgsqlTransaction and executes V0010 inside it; that SQL contains its own BEGIN and COMMIT. The CLI then calls tx.CommitAsync and subsequently executes V0011/V0012. |
| Expected behavior | Exactly one layer owns transaction boundaries; failures cannot silently commit part of a claimed atomic migration batch. |
| Actual behavior | The embedded COMMIT can end the caller's transaction before the caller finishes. A misleading completion/error or partial upgrade is possible; the exact Npgsql runtime outcome has not been reproduced. |
| Root cause | Standalone SQL scripts with transaction statements are reused inside an application-managed transaction. |
| Production impact | Migration can commit earlier than intended and fail before later schema steps, leaving a partially upgraded deployment. |
| Clinical impact | Application startup/extraction/export failures after an incomplete schema rollout; no hospital schema is modified by this platform runner. |
| Reproduction | On an approved disposable database, run the actual CLI, inject a later migration failure, inspect persisted versions and transaction errors. |
| Recommended fix | Choose script-owned or runner-owned transactions consistently; document per-version atomicity and recovery; do not strip statements with unsafe ad hoc parsing. |
| Regression tests | Real CLI success, injected failure before/after each version, restart/reapply, and version-ledger/schema agreement. |
| Confidence | Probable issue requiring reproduction; transaction ownership conflict confirmed in source. |
| Release blocker | Yes — both scenarios until migration execution/recovery is qualified. |

## APOLLO-P1-007 — CI does not require the database and browser safety suites

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P1-007 |
| Severity | P1 |
| Title | CI does not require the database and browser safety suites |
| Category | QA / release governance |
| Location | .github/workflows/ci.yml:10–40; backend/tests/FoundryPostgresTests.cs:12–29; backend/tests/ClinicalWorkspaceBrowserTests.cs:18–24 |
| Affected component | CI backend/frontend jobs and opt-in test attributes |
| Evidence | CI provisions no disposable PostgreSQL/pgvector database and sets neither TEST_POSTGRES_CONNECTION nor APOLLO_WORKSPACE_BROWSER. The safety suites skip in their absence. This audit actually skipped 109 backend cases. CI also has no combined publish/static-artifact release gate. |
| Expected behavior | Hospital release qualification requires executed, passing database, migration, authorization, exact-note concurrency/commit, browser and artifact checks. |
| Actual behavior | After the current failing unit regression is fixed, these critical suites could remain skipped in a green CI run. |
| Root cause | Optional local-test gates are reused without a mandatory release qualification job and skip-count enforcement. |
| Production impact | A candidate can advance without verifying the production-critical safety boundaries. |
| Clinical impact | Wrong-note/conflict/entitlement regressions may be undetected before hospital deployment. |
| Reproduction | Inspect CI environment against the test attribute gates; run the standard suite without opt-ins and observe skipped counts. |
| Recommended fix | Provision an explicitly approved disposable cx_audit_test database, validate its identity before mutation, run browser/database suites, fail release on unexpected skips, and inspect a combined published artifact. |
| Regression tests | CI fails when qualification environment is absent or mandatory cases skip; synthetic real-database/browser cases and publish smoke checks pass. |
| Confidence | Confirmed by source-code analysis and executed skip results. |
| Release blocker | Yes — both scenarios. |

## APOLLO-P2-001 — DBA hardening does not remove all effective legacy privileges

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-001 |
| Severity | P2 |
| Title | DBA hardening does not remove all effective legacy privileges |
| Category | Database security |
| Location | backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql:24–50, 52–58, 86–150 |
| Affected component | Privilege revocation and effective-role validation |
| Evidence | REVOKE ALL ON TABLE removes table grants, not separately granted column privileges. Legacy V1 execution is revoked from PUBLIC only, not from the application role or its parent roles. No role-membership/ownership/CREATEROLE/schema-CREATE remediation is performed. |
| Expected behavior | The approved role has exactly the allowed effective privileges, including inherited and PUBLIC permissions, with legacy unsafe routine access removed. |
| Actual behavior | Previously granted column privileges, direct V1 EXECUTE, or SET ROLE capabilities can survive. Runtime checks reject some excessive DML grants, but do not prove the complete requested privilege boundary. |
| Root cause | Hardening assumes a clean direct-grant state and checks only a subset of PostgreSQL effective capabilities. |
| Production impact | Either fail-closed outages from residual grants or retained access to unsafe database capabilities; deployed grants were not inspected. |
| Clinical impact | Potential source/output mutation through retained unsafe roles/routines requires DBA validation; no unauthorized change was reproduced. |
| Reproduction | On a disposable clone, pregrant source-column UPDATE, direct V1 EXECUTE and a privileged parent role; apply hardening and inspect all effective privileges. |
| Recommended fix | Explicitly revoke disallowed column/routine grants; inspect inherited memberships, SET ROLE, ownership and schema/object-creation capabilities; make failed postchecks abort the change transaction. |
| Regression tests | Preexisting column grants, PUBLIC grants, inherited roles, owner privileges and V1 overloads cannot survive a successful hardening run. |
| Confidence | Confirmed by source-code analysis; live grant state unverified. |
| Release blocker | No — must be resolved or explicitly DBA-accepted; enabling writeback still requires the separate P0 controls. |

## APOLLO-P2-002 — Hardening and rollback scripts hardcode one supported native signature

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-002 |
| Severity | P2 |
| Title | Hardening and rollback scripts hardcode one supported native signature |
| Category | Database deployment |
| Location | backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql:62–67; backend/db/hospital-proposals/ROLLBACK__ehis_exact_note_v2.sql:16–18; backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql:53, 58 |
| Affected component | Procedure GRANT/REVOKE/DROP signatures |
| Evidence | Deployment derives id and updateddate from table %TYPE; runtime accepts int4/int8/uuid/text/varchar and timestamp/timestamptz. Hardening and rollback identify only integer + timestamp. |
| Expected behavior | All deployment lifecycle scripts target the same resolved native procedure signature. |
| Actual behavior | On a supported timestamptz, bigint, UUID or text schema, hardening may fail and rollback may fail or leave the installed procedure in place. |
| Root cause | Ancillary scripts duplicate a narrower procedure type contract than deployment/runtime. |
| Production impact | Activation and rollback cannot be relied on across the advertised schema types. |
| Clinical impact | A failed disable/rollback can leave an unwanted writable capability; not tested on a hospital system. |
| Reproduction | On disposable clones with each native ID/timestamp combination, execute deployment, hardening and rollback and inspect pg_proc. |
| Recommended fix | Resolve a single unambiguous validated signature from catalog/table types in all lifecycle scripts; assert intended object removal. |
| Regression tests | All supported native type combinations; wrong overload, missing routine, and rollback validation. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | No — supported target types must be proven before writeback approval. |

## APOLLO-P2-003 — Active workspace hides the distinction between partial and complete validation

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-003 |
| Severity | P2 |
| Title | Active workspace hides the distinction between partial and complete validation |
| Category | Frontend / clinical safety |
| Location | frontend/src/app/workspace/clinical-workspace.ts:49–56, 218–249; frontend/src/app/workspace/clinical-workspace.html:34–65 |
| Affected component | Workspace result rendering |
| Evidence | Partially Verified is explicitly displayed as Completed. verificationState is retained but not rendered; the active template does not render medication quarantine reasons, removed attributes or the full validation audit. A general clinical-review caption and unresolved recommendation list do exist. |
| Expected behavior | A clinician can identify a partial extraction and see why a fact/attribute was withheld before interpreting an empty cell or absent item. |
| Actual behavior | Partial and complete processing share the same status text; some clinically material omissions are visible only in backend audit/export data. |
| Root cause | Simplified presentation suppresses validation state instead of translating it into actionable clinical review feedback. |
| Production impact | Clinicians may misinterpret withheld data as absent from the source. Export/writeback partial-policy checks still exist server-side. |
| Clinical impact | Risk of overlooking quarantined medication/dose information; no clinical usability study was performed. |
| Reproduction | In the synthetic component fixture, return Partially Verified with a removed medication attribute and inspect the rendered status and missing reason. |
| Recommended fix | Render a clear partial/review-needed status and category/entity-level withheld-fact reasons with evidence; retain the general review instruction. |
| Regression tests | Partial result visibly differs from complete, reasons are keyboard accessible, and default export/writeback restrictions remain enforced. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | No — requires clinical stakeholder acceptance before release. |

## APOLLO-P2-004 — Session expiry does not clear displayed clinical state

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-004 |
| Severity | P2 |
| Title | Session expiry does not clear displayed clinical state |
| Category | Frontend privacy |
| Location | frontend/src/app/emr/emr-api.ts:104–111; frontend/src/app/workspace/clinical-workspace.ts:256–273 |
| Affected component | sessionInterceptor and ClinicalWorkspace.fail |
| Evidence | The interceptor clears only the doctor signal on 401. Workspace.fail displays an expiry message but retains patient, source, extraction, ready and most result state unless the error is SOURCE_CHANGED. |
| Expected behavior | An expired/revoked session promptly disables clinical actions and clears patient-bearing UI state under the hospital session policy. |
| Actual behavior | Previously loaded note and extraction remain displayed after a 401, and ready remains true. Server authorization still rejects subsequent protected requests. |
| Root cause | Workspace state is not bound to global authenticated-session lifecycle. |
| Production impact | Residual sensitive display on a shared workstation; confusing actions against an expired session. |
| Clinical impact | Privacy exposure risk to the next workstation user; no remote authorization bypass was demonstrated. |
| Reproduction | Load synthetic source/results, return 401 for a status/export request, inspect retained DOM and ready state. |
| Recommended fix | Centralize session-expiry handling to cancel requests, reset all patient-bearing state, disable actions and initiate approved reauthentication. |
| Regression tests | 401, logout, revocation and user switch clear source/results/download state and ignore late responses. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | No — privacy policy must explicitly accept or require remediation. |

## APOLLO-P2-005 — Readiness omits required stores and EHIS availability

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-005 |
| Severity | P2 |
| Title | Readiness omits required stores and EHIS availability |
| Category | Reliability / health |
| Location | backend/Program.cs:66–70; backend/Configuration/OpenApiEndpoints.cs:15–53; backend/Storage/SqlExtractionRepository.cs:237–264 |
| Affected component | PostgresReadinessHealthCheck and schema preflight |
| Evidence | Readiness checks platform SELECT 1, a 17-column count, and Foundry configuration. It does not check inference_execution_ledger, clinical_export_audit/V0013 constraint, required EMR tables, or EHIS role/view/procedure access. |
| Expected behavior | Readiness accurately identifies whether the configured primary clinical workflow can operate, with dependencies separated from liveness. |
| Actual behavior | A platform database with the counted columns but missing ledger/export objects, or unavailable EHIS, can satisfy current readiness. |
| Root cause | A narrow persistence-column probe is used as overall clinical service readiness. |
| Production impact | Traffic may be sent to instances that fail every actual extraction or hospital lookup. |
| Clinical impact | Clinical workflow outage is concealed until a clinician attempts the operation. |
| Reproduction | On a disposable clone, retain the counted columns while removing a required ledger/audit object or isolating EHIS; compare ready and real synthetic workflow results. |
| Recommended fix | Add bounded configuration-aware readiness checks for required schema versions and enabled dependencies; keep /health/live independent and avoid leaking sensitive details. |
| Regression tests | Missing ledger/export/EMR schema, V0013 absence, EHIS outage and invalid role/procedure make configured workflow readiness unhealthy. |
| Confidence | Confirmed by source-code analysis; outage behavior requires operational reproduction. |
| Release blocker | No — required monitoring/readiness acceptance remains an unmet release gate. |

## APOLLO-P2-006 — Platform-versus-hospital isolation guard compares credentials as database identity

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-006 |
| Severity | P2 |
| Title | Platform-versus-hospital isolation guard compares credentials as database identity |
| Category | Database isolation |
| Location | backend/Workspace/EhisRecommendationSource.cs:108–123, 147 |
| Affected component | MatchesApplicationDatabase |
| Evidence | Equality requires matching host, port, database, username AND Options. The same host/database under a different username or SET ROLE option returns false. |
| Expected behavior | Platform and hospital database identity is compared independently of login credentials, with aliases and actual connected database identity considered. |
| Actual behavior | Changing the role makes a connection to the same database pass this particular isolation guard. |
| Root cause | Connection identity includes credential/role attributes that do not distinguish databases. |
| Production impact | A misconfigured EHIS connection can target the platform database if matching EHIS-shaped objects exist; other schema checks reduce but do not enforce isolation. |
| Clinical impact | Incorrect source-store selection and provenance risk; no wrong-database clinical access was executed. |
| Reproduction | Offline call MatchesApplicationDatabase with synthetic same-host/port/database settings differing only in username or Options; it returns false. |
| Recommended fix | Separate database identity from authentication identity and verify actual connected database/server against an approved source identity. |
| Regression tests | Same database under different roles/options is rejected; approved distinct stores pass; aliases/proxies receive explicit operational verification. |
| Confidence | Confirmed by source-code analysis. |
| Release blocker | No — deployment must independently prove database isolation. |

## APOLLO-P2-007 — PDF processing is unbounded before the extraction capacity gate

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-007 |
| Severity | P2 |
| Title | PDF processing is unbounded before the extraction capacity gate |
| Category | Performance / denial of service |
| Location | backend/Program.cs:732–768; backend/Clinical/PdfTextReconstructor.cs:66–130; backend/Clinical/ExtractionWorkflow.cs:39–46 |
| Affected component | Multipart PDF handler and PDF reconstruction |
| Evidence | The 20 MiB compressed-file check precedes synchronous reconstruction of every page with raw/reconstructed strings and coordinate collections. The 65,536-character check and four-slot extraction gate occur only afterward. Reconstruction accepts no CancellationToken/page/output budget. |
| Expected behavior | Resource-heavy parsing is bounded and cancellable before allocation grows, including concurrent authenticated requests. |
| Actual behavior | Large/decompression-heavy documents can consume parser CPU/memory outside the inference concurrency gate and continue after client cancellation. |
| Root cause | Input byte size is used as a proxy for expanded parsing cost; admission control occurs too late. |
| Production impact | Potential memory/CPU exhaustion under legitimate large files or adversarial PDFs. No PDF bomb or load test was executed. |
| Clinical impact | Extraction service availability risk, without demonstrated clinical data corruption. |
| Reproduction | Only in a resource-limited synthetic test process, submit multi-page/compressed fixtures concurrently and measure parsing allocations/cancellation. |
| Recommended fix | Bound parser concurrency, pages, extracted characters and processing time; enforce during iteration; propagate cancellation or isolate parsing workers. |
| Regression tests | Early oversized-output/page rejection, cancellation, malformed/compressed files, concurrent saturation and memory/time ceilings. |
| Confidence | Confirmed by source-code analysis for missing bounds; performance magnitude unmeasured. |
| Release blocker | No — workload/resource risk needs mitigation or acceptance. |

## APOLLO-P2-008 — Hospital save receipts cannot be recovered after response loss or refresh

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-008 |
| Severity | P2 |
| Title | Hospital save receipts cannot be recovered after response loss or refresh |
| Category | Reliability / observability |
| Location | backend/Workspace/ClinicalWorkspaceEndpoints.cs:82–83, 105–120, 125–151, 156–162; backend/Workspace/ClinicalExtractionWriteBack.cs:240–254; frontend/src/app/workspace/clinical-workspace.ts:227–240 |
| Affected component | Writeback response and /result recovery |
| Evidence | Save returns a receipt with committed true/false/null, but no writeback operation receipt is stored. /result reconstructs WorkspaceResult without HospitalSave. No dedicated writeback outcome metrics or durable operation audit is emitted by this service. |
| Expected behavior | An authorized operator/client can reconcile committed, rejected and uncertain hospital outcomes without blind inference or write retries. |
| Actual behavior | Recovery of the Apollo extraction loses hospital save confirmation and displays unconfirmed. The normal safe response does distinguish post-commit failure; that useful distinction is not durable. |
| Root cause | Transaction outcome exists only in the HTTP response; there is no durable writeback operation/reconciliation model. |
| Production impact | Network loss or refresh leaves manual investigation without a correlated operation receipt. /result must not be treated as a hospital save verification. |
| Clinical impact | Uncertainty about whether the hospital has the extraction can delay review or encourage manual duplicate actions. |
| Reproduction | With a disposable clone, save successfully, discard the HTTP response, then request /result; HospitalSave is absent. Repeat a post-commit readback failure. |
| Recommended fix | Persist a PHI-minimized operation record and provide authorized reconciliation against exact hospital state; record status/commit-phase metrics and correlation. Retain uncertain outcomes honestly. |
| Regression tests | Response loss, refresh, cancellation before/after commit, post-commit verification failure, revoked access, and reconciliation without additional Foundry calls. |
| Confidence | Confirmed by source-code analysis; commit-fault execution skipped. |
| Release blocker | No — mandatory uncertain-outcome operational handling still requires qualification. |

## APOLLO-P2-009 — Compose mounts the obsolete data directory for the PostgreSQL 18 image

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-009 |
| Severity | P2 |
| Title | Compose mounts the obsolete data directory for the PostgreSQL 18 image |
| Category | Infrastructure / persistence |
| Location | backend/infra/docker/docker-compose.yml:3, 11–13 |
| Affected component | pgvector/pgvector:pg18 named volume |
| Evidence | Compose mounts cx_postgres_data at /var/lib/postgresql/data without overriding PGDATA. The upstream PostgreSQL 18 image uses /var/lib/postgresql/18/docker and declares the parent /var/lib/postgresql volume; pgvector builds FROM the official postgres major image. |
| Expected behavior | The named persistent volume contains the database files for the exact image version. |
| Actual behavior | The declared named volume does not cover default PGDATA; startup behavior and actual data persistence require Docker reproduction. |
| Root cause | Compose storage layout was not updated with the PostgreSQL 18 image layout. |
| Production impact | If this development-oriented Compose file is reused, data may live in an unintended anonymous volume or startup may reject a legacy layout. No container was started. |
| Clinical impact | Potential loss of platform extraction/audit availability on container recreation; no patient database was touched. |
| Reproduction | In an isolated Docker environment with synthetic data, inspect effective PGDATA and mounts and verify named-volume persistence across container replacement. |
| Recommended fix | Pin the intended image/digest and mount the supported parent directory, or explicitly set a compatible reviewed PGDATA; test backup/restore. Keep development credentials out of production. |
| Regression tests | Fresh start, container replacement, persistent-volume inspection, backup/restore and major-version migration rehearsal. |
| Confidence | Confirmed configuration discrepancy by source and primary upstream documentation; operational verification required. |
| Release blocker | No — conditional on using this Compose deployment. |

## APOLLO-P2-010 — ASCII-oriented patient-name screening does not cover multilingual identifiers

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-010 |
| Severity | P2 |
| Title | ASCII-oriented patient-name screening does not cover multilingual identifiers |
| Category | Privacy / AI egress |
| Location | backend/Security/ZeroLeakageValidator.cs:68–80, 111–139; backend/Clinical/ExtractionWorkflow.cs:79–85 |
| Affected component | PatientNameLabelRegex, SalutationNameRegex and pre-inference Validate |
| Evidence | Name values and salutations use Latin A–Z character classes and English labels. Validate passes text when the finite detectors return no matches. A synthetic non-Latin name under an English patient-name label is not captured by those name expressions. |
| Expected behavior | The privacy boundary has a validated scope for hospital languages and identifier formats; unsupported text must not be described as guaranteed free of patient identifiers. |
| Actual behavior | Unrecognized names/labels and other unsupported identifiers can reach Foundry if other gates permit processing. Source screening is heuristic, not proof of de-identification. |
| Root cause | Finite lexical detectors are described as a fail-closed zero-leakage boundary without comprehensive language/identifier coverage. |
| Production impact | Institutional cloud-processing approval and privacy review must address the remaining identifier categories; no real patient data was transmitted. |
| Clinical impact | Patient confidentiality risk, especially for multilingual notes; this finding does not quantify model accuracy. |
| Reproduction | Use purely fictional Unicode names/labels and no external calls; check Scan returns no NAME finding for formats outside its character classes. |
| Recommended fix | Define the approved privacy/AI-processing contract with hospital stakeholders; validate multilingual de-identification or explicitly block unsupported formats; use layered controls and a reviewed corpus. |
| Regression tests | Fictional multilingual names/labels, unlabeled identifiers, dates and address variants with measured false-negative/false-positive rates; no external PHI transmission. |
| Confidence | Confirmed by source-code analysis for detector coverage; organizational acceptability unverified. |
| Release blocker | No — privacy governance and accepted data-processing scope remain mandatory release conditions. |

## APOLLO-P2-011 — Compact auditRef checksum cannot be reproduced by the separate audit download

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P2-011 |
| Severity | P2 |
| Title | Compact auditRef checksum cannot be reproduced by the separate audit download |
| Category | Exports / provenance |
| Location | backend/Exports/ClinicalExportEndpoint.cs:89–100; backend/Exports/ClinicalExportFormats.cs:73–82; backend/Exports/CompactClinicalExportProjection.cs:282–287, 877–881 |
| Affected component | Compact audit reference generation and audit-json download |
| Evidence | Each download builds the canonical document with clock.GetUtcNow(). Compact rendering hashes the current serialized canonical audit document, including exportMetadata.exportedAt. Those audit bytes are not saved or exposed by hash. A later audit-json download builds a new timestamped document. |
| Expected behavior | A compact artifact's advertised auditExportSha256 identifies an obtainable matching full audit artifact, or is clearly defined as a non-retrievable transient projection checksum. |
| Actual behavior | A separate audit-json download for the same extraction normally has a different hash because its export time differs, even when all persisted facts are unchanged. Existing endpoint tests check format/schema/provenance but do not compare the downloaded audit checksum. |
| Root cause | The reference hashes per-request generated metadata while the referenced artifact is regenerated independently without a stable artifact identity or retained bytes. |
| Production impact | Consumers cannot verify the linked audit artifact using the compact checksum, weakening interoperability and forensic reconstruction. |
| Clinical impact | Execution/fact identifiers remain present, but audit artifact traceability is misleading; no altered clinical fact was demonstrated. |
| Reproduction | Using only synthetic saved data, download compact JSON, then audit-json at a later clock value, SHA-256 the audit response bytes, and compare with compact.auditRef.auditExportSha256. |
| Recommended fix | Persist/version the exact referenced audit artifact, offer an atomic paired export, or define a stable content hash excluding explicitly volatile metadata and use that convention consistently. |
| Regression tests | Two separately downloaded formats at different clock times can resolve and verify the advertised audit reference; modified persisted facts still change the appropriate identity/hash. |
| Confidence | Confirmed by source-code analysis; paired-download checksum reproduction not executed. |
| Release blocker | No — resolve or explicitly document/accept the interoperability limitation. |

## APOLLO-P3-001 — Legacy workflows and design contracts remain alongside the active release

| Field | Finding |
|---|---|
| Issue ID | APOLLO-P3-001 |
| Severity | P3 |
| Title | Legacy workflows and design contracts remain alongside the active release |
| Category | Maintainability / documentation |
| Location | frontend/src/main.ts:1–5; frontend/src/app/app.routes.ts:8–16; frontend/src/app/app.ts:1–52; frontend/src/app/emr/dashboard.ts:1; frontend/src/app/emr/login.ts:1; backend/Workspace/SuppliedEhisWriteBack.cs:19; backend/contracts/openapi/platform-api.v1.yaml:91–303 |
| Affected component | Legacy App/reviewer/EMR pages and historical V1 adapter |
| Evidence | Bootstrap uses PortalShell, whose only normal route lazy-loads ClinicalWorkspace. Legacy App, login, dashboard, editor and related views remain in source/tests but are not routed. The historical V1 adapter has no runtime caller found. Older OpenAPI design contracts advertise review-queue/processing-details/writeback-operation routes absent from current registration. |
| Expected behavior | Released features and their regression coverage are clearly distinguished from retained historical/reference implementations. |
| Actual behavior | Substantial passing tests cover unreachable UI while critical active-workspace/database behavior remains unqualified. Dead implementations complicate review. |
| Root cause | Previous workflow generations remain alongside the single-screen release without a clear archive boundary. |
| Production impact | Maintenance and test-coverage interpretation risk; tree-shaken legacy UI was not observed in the production route chunks. |
| Clinical impact | Indirect risk of fixes targeting an inactive screen rather than the hospital workflow. |
| Reproduction | Follow main.ts → PortalShell → app.routes.ts and inspect production lazy chunk names; compare test imports. |
| Recommended fix | Archive/remove unsupported implementations or explicitly document their scope; focus tests and contracts on active routes. Keep V1 rejection regressions without a production legacy writer. |
| Regression tests | Route/feature inventory matches release documentation; active-workflow tests remain meaningful after cleanup. |
| Confidence | Confirmed by source-code analysis and production chunk inventory. |
| Release blocker | No. |

## Primary references for database semantics and image layout

- PostgreSQL privilege inquiry functions support querying the PUBLIC pseudo-role; this was checked and is **not** reported as a defect: [PostgreSQL 18 system information functions](https://www.postgresql.org/docs/18/functions-info.html).
- Direct/table/column privilege semantics and ownership require DBA review: [PostgreSQL privileges](https://www.postgresql.org/docs/18/ddl-priv.html).
- PostgreSQL 18 volume and PGDATA layout: [Official PostgreSQL image documentation](https://github.com/docker-library/docs/blob/master/postgres/README.md); [pgvector Dockerfile](https://github.com/pgvector/pgvector/blob/master/Dockerfile). These support P2-009; no local container result is claimed.

