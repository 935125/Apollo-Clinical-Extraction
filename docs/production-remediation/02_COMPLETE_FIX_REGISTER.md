# Complete fix register

7 December 2026. Original paths/line numbers below are copied from the baseline issue register, not asserted to be post-edit line numbers. Tests overlap between workstreams; counts must not be added together. Status is scoped to application remediation; external boundaries are explicit.

## FIX-01 - Patient entitlement validation

- Original audit: APOLLO-P0-001; Critical; **FIXED — VERIFICATION PENDING**.
- Confirmed problem: A configured and approved source can return arbitrary known OP/note records without subject entitlement; missing database view also removes the procedure boundary.
- Root cause: Entitlement is implemented as an optional adapter capability instead of a mandatory security invariant.
- Original location: backend/Workspace/EhisRecommendationSource.cs:27–35, 207–231, 260–269; backend/Workspace/ClinicalExtractionWriteBack.cs:199–222; backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql:100–107

Implementation: Empty/none access-view configuration made subject checks optional. Require the existing entitlement view and approved mapping, remove direct no-view OP lookup, and deny an empty clinical UUID before opening PostgreSQL. Existing exact subject/UHID/OP/note checks remain authoritative.

Changed files:

- `backend/Workspace/EhisRecommendationSource.cs`
- `backend/tests/RemediationAccessTests.cs`
- `backend/tests/ExactEncounterWriteBackTests.cs`

Compatibility and intentional change: Valid configured entitlement workflows are retained. Empty/none configuration deliberately no longer works. A missing configuration entry selects the established mandatory view name; it never disables authorization.

Regression verification: RemediationAccessTests (6 passed); existing isolated workspace and cross-user tests pass. The former skipped no-view success test is replaced by a fail-closed search/load/extract regression; it remains database-blocked locally.

Remaining risks and external dependencies: The institution must validate the real entitlement view and assignments. Database procedure optional-view behavior and direct-DML enforcement were not changed. PostgreSQL-backed negative and exact-note tests remain pending.

## FIX-02 - Production authentication

- Original audit: APOLLO-P1-001; High; **PARTIALLY RESOLVED**.
- Confirmed problem: A new production user cannot obtain the required session through any implemented flow. Configuring Authority/Audience alone does not connect institutional identity to DoctorEmr.
- Root cause: Development authentication was retired from Production without a replacement institutional session and subject-mapping implementation.
- Original location: backend/Emr/EmrEndpoints.cs:28–65; backend/Emr/EmrAuth.cs:33–56; backend/Workspace/ClinicalWorkspaceEndpoints.cs:33; backend/Security/ClinicalApiSecurity.cs:29–30; frontend/src/app/app.routes.ts:8–16; frontend/src/app/workspace/clinical-workspace.ts:77–98

Implementation: Use standard ASP.NET Core JWT middleware and a configurable bearer scheme, authority, audience and immutable subject claim. Preserve strict signature/issuer/audience/expiry checks. DoctorEmr now accepts a verified mapped JWT, while local Development authentication remains available only in Development. Production rejects Development-issued cookies before a database session lookup.

Changed files:

- `backend/Security/ClinicalApiSecurity.cs`
- `backend/Emr/EmrAuth.cs`
- `backend/Emr/EmrEndpoints.cs`
- `backend/tests/Stage6SecurityTests.cs`
- `backend/tests/RemediationIdentityTests.cs`

Compatibility and intentional change: Development login and loopback bootstrap contracts remain. Production login still returns unavailable until a real institutional portal/session flow is integrated. The browser does not invent or acquire institutional bearer credentials.

Regression verification: RemediationIdentityTests (5 passed): real signed synthetic JWT success, wrong issuer/audience/signature, malformed/expired token, absent credentials, unapproved mapping, Production isolation and protected Development-cookie denial. Existing security and session tests remain in the full suite.

Remaining risks and external dependencies: No institution-approved issuer, audience, client/session integration or trust contract exists. Complete portal login/logout/token handling and approved staging tests before release. No identity provider was inferred from Foundry authentication.

## FIX-03 - Clinical subject mapping

- Original audit: APOLLO-P1-001; High; **PARTIALLY RESOLVED**.
- Confirmed problem: A new production user cannot obtain the required session through any implemented flow. Configuring Authority/Audience alone does not connect institutional identity to DoctorEmr.
- Root cause: Development authentication was retired from Production without a replacement institutional session and subject-mapping implementation.
- Original location: backend/Emr/EmrEndpoints.cs:28–65; backend/Emr/EmrAuth.cs:33–56; backend/Workspace/ClinicalWorkspaceEndpoints.cs:33; backend/Security/ClinicalApiSecurity.cs:29–30; frontend/src/app/app.routes.ts:8–16; frontend/src/app/workspace/clinical-workspace.ts:77–98

Implementation: Add IClinicalSubjectResolver and a protected-server-configuration adapter keyed by the exact verified issuer and immutable subject. Require one active mapping, an approved UUID, an allowed clinical role and a real approval reference. Remove token-supplied internal mapping claims and replace mapped roles with the approved server role.

Changed files:

- `backend/Security/ClinicalSubjectMapping.cs`
- `backend/Security/ClinicalApiSecurity.cs`
- `backend/Emr/EmrAuth.cs`
- `backend/Emr/EmrEndpoints.cs`
- `backend/tests/RemediationIdentityTests.cs`

Compatibility and intentional change: The mapped opaque UUID is passed into the existing EHIS subject-entitlement interface. No email, username, OP number, browser header or database login is accepted as clinical authorization. No hospital schema or relationship is invented.

Regression verification: The 5 shared identity tests pass, including missing, duplicate, inactive and ambiguous claims, role escalation and mapping-claim forgery. Existing synthetic cross-subject access/export tests pass; hospital entitlement verification is skipped.

Remaining risks and external dependencies: The approved mapping source, immutable subject claim, lifecycle/revocation and clinical UUID contract remain unavailable. Missing approval/configuration denies clinical access. Standalone IClinicalDataAccess remains deny by default until its institution-approved adapter exists.

## FIX-04 - Ledger encryption validation

- Original audit: APOLLO-P1-002; High; **FIXED AND VERIFIED**.
- Confirmed problem: A blank or delimiter-only non-null setting is accepted and encrypts staged responses with a random key unique to the process. Validation is lazy rather than a startup gate.
- Root cause: Presence checking and cryptographic key parsing have different validity definitions; the production path can reach a test/development fallback.
- Original location: backend/Program.cs:129–139; backend/Storage/InferenceExecutionLedger.cs:184–197

Implementation: Add hosted startup validation outside Development, require persistent primary material of at least 32 UTF-8 bytes and reject blank/control/obviously weak keys. Remove the process-random fallback. Retain AES-256-GCM v1 framing, SHA-256 derivation, execution-identity AAD and historical decryption key-ring order.

Changed files:

- `backend/Security/LedgerKeyConfiguration.cs`
- `backend/Storage/InferenceExecutionLedger.cs`
- `backend/Program.cs`
- `backend/tests/RemediationLedgerKeyTests.cs`

Compatibility and intentional change: Existing payload bytes and derivation are unchanged. The first key encrypts; secondary historical shorter keys remain accepted for decryption. Development-only connection-string fallback remains. No production ciphertext was migrated.

Regression verification: RemediationLedgerKeyTests (9 passed), including 7 invalid-key cases, ciphertext round trip/tampering/wrong-key/AAD/truncation/old-key rotation and a new independent dotnet test-host process reading persisted synthetic ciphertext.

Remaining risks and external dependencies: Operational key escrow, replica configuration, historical production-record recovery and backup restore still require institutional acceptance. These were not simulated as approved. Code-level defect is verified with synthetic persisted ciphertext.

## FIX-05 - EHIS message parsing

- Original audit: APOLLO-P1-003; High; **FIXED AND VERIFIED**.
- Confirmed problem: Text/varchar envelope JSON, including escaped line breaks, reaches the clinical workflow as serialized source text. The database integration counterpart was skipped.
- Root cause: Envelope interpretation and raw-message preservation are coupled to PostgreSQL storage type rather than supported message content.
- Original location: backend/Workspace/EhisRecommendationSource.cs:62–64, 302–310; backend/tests/EhisRecommendationTextTests.cs:14–20, 33–59

Implementation: Detect supported JSON envelopes independently of PostgreSQL text/jsonb storage type. Decode JSON strings once; unwrap only known clinical fields with bounded depth. Reject unknown, conflicting or malformed structured content explicitly. Retain the raw hospital message for source identity/audit without emitting it as API metadata.

Changed files:

- `backend/Workspace/EhisRecommendationSource.cs`
- `backend/tests/EhisRecommendationTextTests.cs`

Compatibility and intentional change: Valid supported messages retain their exact intended text and original raw identity. The old case that treated unrelated JSON metadata as clinical prose was intentionally replaced by a rejection regression. Source messages are never updated.

Regression verification: The original failing NoteEnvelope_ReturnsOnlyEnteredText(isJsonb: False) now passes unchanged. Plain text, braces in prose, Unicode, nested supported fields, escaped text, no double decode and unsupported-envelope rejection execute successfully. The real PostgreSQL text/jsonb test is skipped.

Remaining risks and external dependencies: Actual hospital data shapes, storage fidelity and procedure compatibility still require approved read-only staging verification. No undocumented envelope fields were guessed.

## FIX-06 - Signed-note worker

- Original audit: APOLLO-P1-004; High; **FIXED — VERIFICATION PENDING**.
- Confirmed problem: Signed notes/outbox rows can be created, but the registered host never drains them even when messaging mode/inference flags request processing.
- Root cause: Deferred implementation is shipped with active feature documentation and configuration surface.
- Original location: backend/Emr/EmrAuth.cs:61–69; backend/Emr/EmrMessaging.cs:163–185; README.md:13, 46, 192

Implementation: Restore hosted outbox publish/consume/recovery loops through INoteOutbox and IEmrEventConsumer adapters. Reuse durable claims, idempotent consumer and Foundry workflow. Require WorkerEnabled explicitly; Production also requires processing approval and a supported broker. Simulation remains Development-only. Bound processor shutdown and log safe error types.

Changed files:

- `backend/Emr/SignedNoteProcessing.cs`
- `backend/Emr/EmrMessaging.cs`
- `backend/Emr/EmrAuth.cs`
- `backend/appsettings.json`
- `backend/tests/RemediationWorkerTests.cs`

Compatibility and intentional change: Existing PublishOnce callers and Foundry-only consumer contracts remain. Defaults remain disabled, including when a workstation already has broker secrets. No worker path enables hospital writeback.

Regression verification: RemediationWorkerTests (3 passed): actual hosted-loop publication/retry/recovery, duplicate delivery admission, restart/stop and disabled no-dependency behavior. Existing PostgreSQL consumer/idempotency tests and live Service Bus smoke remain skipped.

Remaining risks and external dependencies: Durable PostgreSQL lease/retry/dead-letter and multi-instance crash recovery, broker RBAC and real Service Bus settlement remain unverified. Activation requires actual institutional approval and staged acceptance.

## FIX-07 - Tests and release qualification

- Original audit: APOLLO-P1-007; High; **FIXED — VERIFICATION PENDING**.
- Confirmed problem: After the current failing unit regression is fixed, these critical suites could remain skipped in a green CI run.
- Root cause: Optional local-test gates are reused without a mandatory release qualification job and skip-count enforcement.
- Original location: .github/workflows/ci.yml:10–40; backend/tests/FoundryPostgresTests.cs:12–29; backend/tests/ClinicalWorkspaceBrowserTests.cs:18–24

Implementation: Add a mandatory CI-owned loopback pgvector job, explicit disposable marker/role checks before fixture mutations, browser install/build gates, actual artifact startup and unexpected-skip rejection. Fix obsolete browser expectations for partial status, visible hospital receipts and the baseline API-only export contract. The real artifact test also exposed and fixed anonymous SPA assets being blocked by fallback authorization. Explicit bin/obj/dist exclusions prevent old build trees and nested Development settings from entering publish when output paths change.

Changed files:

- `.github/workflows/ci.yml`
- `scripts/Assert-ReleaseQualification.ps1`
- `backend/tests/FoundryPostgresTests.cs`
- `backend/tests/RemediationDatabaseSafetyTests.cs`
- `backend/tests/PublishedArtifactSmokeTests.cs`
- `backend/Apollo.Backend.csproj`
- `backend/Program.cs`
- `backend/Security/ClinicalApiSecurity.cs`
- `frontend/e2e/remediation-workspace-e2e.mjs`
- `frontend/e2e/saved-export-harness.mjs`
- `frontend/e2e/stage19-exports-e2e.mjs`
- `frontend/e2e/stage20-writeback-e2e.mjs`
- `frontend/e2e/supplied-procedure-policy-e2e.mjs`
- `frontend/e2e/synthetic-foundry-authorization-e2e.mjs`

Compatibility and intentional change: No test is reclassified as passing because infrastructure is missing. Optional live/evaluation skips are narrowly allowlisted; DB/browser/publish skips are not. Historical menu checks were replaced with current UI/API assertions while preserving all clinical export-content checks and adding exact audit SHA verification.

Regression verification: Final clean builds pass; backend 451 total / 342 passed / 0 failed / 109 skipped in each configuration. Angular 104 passed. Chromium synthetic-route UI scenario and actual HTTPS Production artifact pass. Four pure database-safety cases pass. Qualification script rejects both missing prerequisites and this actual TRX with mandatory skips.

Remaining risks and external dependencies: CI workflow has not been run remotely. Locally there is no approved disposable PostgreSQL connection; 83 DB and 9 DB-backed browser tests remain skipped. Linux CI/browser/broker operational evidence is pending. The qualification job must fail until mandatory suites genuinely execute.

## FIX-08 - Partial clinical result handling

- Original audit: APOLLO-P2-003; Medium; **FIXED AND VERIFIED**.
- Confirmed problem: Partial and complete processing share the same status text; some clinically material omissions are visible only in backend audit/export data.
- Root cause: Simplified presentation suppresses validation state instead of translating it into actionable clinical review feedback.
- Original location: frontend/src/app/workspace/clinical-workspace.ts:49–56, 218–249; frontend/src/app/workspace/clinical-workspace.html:34–65

Implementation: Display partial verification honestly, show clinical withholding/review reasons and a no-validated-results message, and prevent invalid saved results from appearing as completed/exportable. Preserve accordions and evidence-linked extraction data.

Changed files:

- `frontend/src/app/workspace/clinical-workspace.ts`
- `frontend/src/app/workspace/clinical-workspace.html`
- `frontend/src/app/workspace/clinical-workspace.spec.ts`
- `frontend/e2e/remediation-workspace-e2e.mjs`
- `frontend/e2e/synthetic-foundry-authorization-e2e.mjs`

Compatibility and intentional change: Partial status intentionally changes from Completed to Partially verified - clinical review required. Existing valid completed-result semantics and export permission remain intact; no UI redesign or fabricated recommendations.

Regression verification: Angular suite 104 passed. New partial/empty/validation-error cases pass. Real Chromium renders the review warning, withholding reason and empty-result message from the production bundle.

Remaining risks and external dependencies: Institutional clinical usability/acceptance and real EHIS end-to-end execution remain operational prerequisites; the demonstrated UI behavior uses synthetic API routes.

## FIX-09 - Session data cleanup

- Original audit: APOLLO-P2-004; Medium; **FIXED AND VERIFIED**.
- Confirmed problem: Previously loaded note and extraction remain displayed after a 401, and ready remains true. Server authorization still rejects subsequent protected requests.
- Root cause: Workspace state is not bound to global authenticated-session lifecycle.
- Original location: frontend/src/app/emr/emr-api.ts:104–111; frontend/src/app/workspace/clinical-workspace.ts:256–273

Implementation: Centralize session invalidation, increment revisions, cancel pending requests/downloads, clear source/results/receipts/identity and encounter caches, and reject late responses from a prior session. Immediate logout cleanup works even on network failure.

Changed files:

- `frontend/src/app/emr/emr-api.ts`
- `frontend/src/app/emr/session-safety.spec.ts`
- `frontend/src/app/workspace/clinical-workspace.ts`
- `frontend/src/app/workspace/clinical-workspace.spec.ts`
- `frontend/e2e/remediation-workspace-e2e.mjs`

Compatibility and intentional change: Existing supported Development workflows remain. A stale earlier-user 401 cannot invalidate a newly accepted user. No PHI persistence or browser identity shortcut was added.

Regression verification: Three session-safety service tests and workspace expiration/cancellation tests pass within 104 Angular tests. Actual Chromium confirms a current-session 401 clears rendered clinical source/results and OP input, and disables extraction.

Remaining risks and external dependencies: Real institutional refresh/logout/revocation and portal cross-tab behavior need staging acceptance once that session contract exists.

## FIX-10 - PDF processing safety

- Original audit: APOLLO-P2-007; Medium; **FIXED — VERIFICATION PENDING**.
- Confirmed problem: Large/decompression-heavy documents can consume parser CPU/memory outside the inference concurrency gate and continue after client cancellation.
- Root cause: Input byte size is used as a proxy for expanded parsing cost; admission control occurs too late.
- Original location: backend/Program.cs:732–768; backend/Clinical/PdfTextReconstructor.cs:66–130; backend/Clinical/ExtractionWorkflow.cs:39–46

Implementation: Use admission-controlled owned parser subprocesses with bounded upload, page count, extracted text, pipe output, wall-clock deadline and cancellation. Kill and await the owned process before returning capacity. Apply and verify a 64-bit managed-heap ceiling before parsing, clearing inherited per-heap overrides.

Changed files:

- `backend/Clinical/PdfProcessingService.cs`
- `backend/Clinical/PdfTextReconstructor.cs`
- `backend/Program.cs`
- `backend/Emr/EmrEndpoints.cs`
- `backend/appsettings.json`
- `backend/tests/RemediationPdfTests.cs`

Compatibility and intentional change: Both extraction and note-import endpoints use the same service. Text reconstruction and UTF-16 behavior remain. No file paths or clinical temporary files cross the parser boundary. Limits reject rather than silently truncate.

Regression verification: Three PDF safety cases pass, exercising valid real subprocess parsing, invalid/empty/size/text/page boundaries, bounded admission, timeout/cancellation and capacity reuse. Actual 64 MiB and default 256 MiB worker heap ceilings permit valid text. Combined existing endpoint/workflow/PDF run: 52 passed, 0 failed, 0 skipped.

Remaining risks and external dependencies: Representative high-page/compressed/adversarial PDFs and sustained concurrent load are not yet qualified. GC limits do not cap native memory/total working set; deployment OS/container limits and memory/crash monitoring remain necessary. 64-bit parser execution is now explicitly required.

## FIX-11 - Multilingual privacy screening

- Original audit: APOLLO-P2-010; Medium; **FIXED — VERIFICATION PENDING**.
- Confirmed problem: Unrecognized names/labels and other unsupported identifiers can reach Foundry if other gates permit processing. Source screening is heuristic, not proof of de-identification.
- Root cause: Finite lexical detectors are described as a fail-closed zero-leakage boundary without comprehensive language/identifier coverage.
- Original location: backend/Security/ZeroLeakageValidator.cs:68–80, 111–139; backend/Clinical/ExtractionWorkflow.cs:79–85

Implementation: Extend existing name screening with Unicode letters/marks, supported Hindi/Tamil labels and salutations, with bounded regex time. Keep screening before Foundry and preserve clinical source/evidence offsets. Existing eponym exemptions remain.

Changed files:

- `backend/Security/ZeroLeakageValidator.cs`
- `backend/tests/RemediationPrivacyTests.cs`

Compatibility and intentional change: No transliteration, source mutation, external privacy provider or alternative extraction engine was added. Recognized names block the cloud request; approved synthetic rules retain their existing scope.

Regression verification: RemediationPrivacyTests: 7 passed. Four fictional multilingual identity cases return 422 with zero provider calls; three clinical/eponym cases remain allowed. Existing synthetic privacy tests pass where infrastructure-independent; 4 PostgreSQL privacy cases remain skipped.

Remaining risks and external dependencies: Finite lexical screening cannot certify all scripts, unlabelled names or free-form identifiers. Independent institution-approved multilingual privacy corpus, policy and clinical governance acceptance remain release prerequisites.

## FIX-12 - Export and audit integrity

- Original audit: APOLLO-P2-011; Medium; **FIXED AND VERIFIED**.
- Confirmed problem: A separate audit-json download for the same extraction normally has a different hash because its export time differs, even when all persisted facts are unchanged. Existing endpoint tests check format/schema/provenance but do not compare the downloaded audit checksum.
- Root cause: The reference hashes per-request generated metadata while the referenced artifact is regenerated independently without a stable artifact identity or retained bytes.
- Original location: backend/Exports/ClinicalExportEndpoint.cs:89–100; backend/Exports/ClinicalExportFormats.cs:73–82; backend/Exports/CompactClinicalExportProjection.cs:282–287, 877–881

Implementation: Keep the existing checksum definition and schemas. Expose the compact full-audit timestamp/hash and support a paired auditExportedAt/auditSha256 reference on authorized full-audit downloads. Reconstruct and compare SHA-256 of exact UTF-8 bytes before returning; mismatch is explicit 409. Carry/reset the reference in the frontend service flow.

Changed files:

- `backend/Exports/ClinicalExportEndpoint.cs`
- `backend/Program.cs`
- `backend/tests/RemediationExportReferenceTests.cs`
- `frontend/src/app/workspace/workspace-api.ts`
- `frontend/src/app/workspace/clinical-workspace.ts`
- `frontend/src/app/workspace/clinical-workspace.spec.ts`
- `frontend/e2e/saved-export-harness.mjs`

Compatibility and intentional change: json/compact-json/audit-json/fhir/csv names and both published schema identifiers/JSON-schema files remain unchanged. The hash still covers full audit bytes including exportedAt, attempts, provenance and snapshots. Hospital V2 audit payload rendering remains unchanged.

Regression verification: Export group: 40 total, 37 passed, 0 failed, 3 PostgreSQL skipped. New endpoint case verifies separate/repeated exact bytes, bad hash and cross-subject denial with zero inference. Angular verifies header/query propagation and clearing after source change. Existing schema, evidence, FHIR/CSV stable-ID tests pass.

Remaining risks and external dependencies: When mutable review/audit state changes, the old reference returns 409 rather than different bytes; refresh compact JSON. Immutable historical byte retention across later state changes remains a separate storage/operational dependency. Authorized database-backed round trips remain pending.

## FIX-13 - Legacy cleanup and documentation

- Original audit: APOLLO-P3-001; Low; **FIXED AND VERIFIED**.
- Confirmed problem: Substantial passing tests cover unreachable UI while critical active-workspace/database behavior remains unqualified. Dead implementations complicate review.
- Root cause: Previous workflow generations remain alongside the single-screen release without a clear archive boundary.
- Original location: frontend/src/main.ts:1–5; frontend/src/app/app.routes.ts:8–16; frontend/src/app/app.ts:1–52; frontend/src/app/emr/dashboard.ts:1; frontend/src/app/emr/login.ts:1; backend/Workspace/SuppliedEhisWriteBack.cs:19; backend/contracts/openapi/platform-api.v1.yaml:91–303

Implementation: Trace active bootstrap/routes and retain compatibility code safely. Mark inactive workbench/login/dashboard/editor and the Milestone 0 OpenAPI design as reference-only. Preserve the already-labelled V1 historical adapter, all SQL history, supported NER/safety APIs and tests. Update runtime Development OpenAPI and README with actual identity/worker/PDF/export/release behavior.

Changed files:

- `README.md`
- `backend/contracts/openapi/platform-api.v1.yaml`
- `backend/Configuration/OpenApiEndpoints.cs`
- `frontend/src/app/app.ts`
- `frontend/src/app/emr/login.ts`
- `frontend/src/app/emr/dashboard.ts`
- `frontend/src/app/emr/note-editor.ts`

Compatibility and intentional change: No source files, historical database artifacts or valid features deleted. Historical design metadata is clarified; executable API contracts and export schemas retain their established behavior.

Regression verification: Active PortalShell/single ClinicalWorkspace route traced; no routes or public legacy APIs removed. Full backend 342 executed passes and Angular 104 passes retain legacy API/workbench coverage. Production bundle and artifact startup pass. Documentation links/paths and horizontal Mermaid layouts reviewed.

Remaining risks and external dependencies: Historical drafts remain reference-only, not evidence of current deployed identity, messaging or clinical approval. Documentation explicitly lists unresolved database and external prerequisites.
