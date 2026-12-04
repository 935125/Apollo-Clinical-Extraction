# Apollo Stage 20: strict JSON and authorized JSONB write-back

Implementation and verification date: 1 December 2026. **Hospital activation remains blocked.** All database integration verification described here uses generated synthetic schemas in the dedicated local `cx_audit_test` database and offline Foundry responses. No live hospital metadata, records, grants, procedure, schema or JSONB column were accessed or changed. No paid Foundry inference was used.

## Delivered behavior

The current workspace retains its UHID search, note-specific OP selection, read-only note, Foundry-only Extract Note action, five initially collapsed categories and JSON/FHIR/CSV Extract menu. Opening the menu performs no save. Extract Note persists its clinically validated result through the existing Apollo repository. JSON export resolves that persisted result; it does not invoke a model.

The new JSON action can save through a separately configured writer only after explicit source, entitlement, role and write-back approvals. A disabled or unsuccessful hospital save still permits an authorized, schema-valid JSON download with separate save feedback. Source identity conflicts and patient authorization failures do not return a stale file. CSV and FHIR continue to use the Stage 19 export endpoint and never invoke the hospital writer.

The checked-in defaults remain `SourceKind=Wards`, `Ehis.MappingApproved=false`, `Ehis.ProcedureReadOnlyApproved=false`, `WriteBack.Enabled=false`, empty approval/role references and no hospital writer connection. Existing running processes were not restarted or redeployed. The UI recognizes the new server capability `jsonSaveSupported`; when communicating with an older backend it retains its existing download endpoint and reports that hospital saving was not confirmed.

## Source and stored procedure contract

| Source | Clinical input | Status |
| --- | --- | --- |
| Existing wards adapter | `wards.opnotes.recommendations` | Preserved; its existing approval rules still apply. |
| New explicit `EhisProcedure` adapter | `ehis.opemrnotes_nlp.message` | Implemented and tested on synthetic data; disabled for hospital use. |

The supplied description identifies `ehis.sp_get_opemrnotes_nlp(varchar(50), refcursor)`, returning `id`, `opnumber`, `message`, `createddate`, `updateddate` and filtering by OP. Its reported script creation date is 1 December 2026; this is supplied information, not independently verified hospital metadata. The DBA-approved UHID/OP/note/clinician relationship has **not** been supplied. There is no evidence that wards and ehis notes are interchangeable. No UHID is inferred from an OP string.

The adapter checks column types, a valid nonpartial single-key unique index on `id`, and one unambiguous two-argument procedure signature. Supported IDs are PostgreSQL integer, bigint, UUID, text or varchar; OP/message must be text/varchar and date columns timestamp/timestamptz. Unsupported shapes fail closed. The reader verifies its configured effective role, rejects superuser/bypass-RLS and source-write privileges, and starts a repeatable-read **READ ONLY** transaction with UTC session time. The OP is a parameter bound as varchar and limited to 50 characters. An internally generated cursor is opened with CALL and fetched in the same transaction; each row is mapped separately, the exact five-column result shape is checked, duplicate IDs/wrong OPs are rejected, and only the authorized selected ID is returned. Connections, readers, commands, cursor transaction and rollback paths are disposed.

Synthetic tests implement the supplied shape using `IN chosen_op varchar(50), INOUT note_cursor refcursor`. They prove two notes can belong to one OP and remain distinct. They do not prove the hospital's actual procedure modes, body, ownership, external consumers or authorization relationship. The existing procedure is neither recreated nor extended by application startup.

## DBA entitlement integration contract

The DBA must supply an independently reviewed view, default `ehis.apollo_clinical_access`, usable by the approved reader and writer. The adapter does not create this view or invent its joins.

| Required column | Contract |
| --- | --- |
| `subject_id` | UUID matching the authenticated clinician subject resolved by Apollo. |
| `uhid` | Text containing the verified hospital patient identifier. |
| `opnumber` | Text containing the authorized OP, exactly matching the source row. |
| `opnote_id` | Text representing the exact source `id` using PostgreSQL `id::text`. |
| `visit_date` | Non-null timestamptz for the selected note/encounter, supplied by the verified relationship. |

Each authorized `(subject_id, uhid, opnumber, opnote_id)` must resolve to **exactly one** row. The view must enforce current clinician access, including revocation, institution/tenant scope and note-level restrictions. Patient/OP-only entitlement is insufficient. Duplicate entitlement rows fail closed. Both accounts need SELECT on the approved view and source fields; the reader additionally needs approved schema USAGE/procedure EXECUTE. This is an application contract, not a proposed grant script. Real authorization policy and underlying keys remain DBA decisions.

The reader and writer must target the same source store. A private SHA-256 fingerprint binds database name, server address/port and source-table OID. It is never returned as connection metadata. The public source version incorporates its hash, logical source system, note ID, OP, source text hash and original updated timestamp, preventing identical copied rows in another store from reusing the snapshot. Restores, failovers or table replacement may invalidate versions and require a fresh extraction; confirm the approved topology before activation.

## Canonical JSON and evidence

The implementation reuses the versioned Stage 19 contract **`apollo.clinical-extraction.export.v1`**, rather than introducing a second conflicting clinical document. Schema: `backend/contracts/exports/clinical-extraction.export.v1.schema.json`, embedded in the backend and validated by JsonSchema.Net before saving/downloading. Optional nullable `sourceSystem` and `sourceUpdatedAt` extend the source object while older saved records retain compatibility.

The document includes source UHID/OP/note/hash/version, persisted extraction ID and actual provider/deployment/inference provenance; all five categories (`medications`, `investigations`, `followUps`, `careAdvice`, `otherRecommendations`); clinical assertions, per-fact verification, exact evidence and UTF-16 zero-based end-exclusive offsets; unresolved candidates, coverage, safety findings and persistence limitations. Strength and dose remain separate, investigation order/report intent is retained, conditional procedures remain conditional, and null/unknown values are preserved without Angular `_` placeholders. Persisted structured attributes remain JSON objects, not escaped JSON strings. Legacy uncaptured categories may be null with explicit limitations; absence is not falsely asserted.

Schema validity is a structural check, not clinical attestation. Existing evidence and clinical validators continue to govern facts. Hospital saving accepts only persisted Foundry inference with no fallback. Partial export and partial hospital saving are **separate**, default-off policies. A partial save requires both policies approved; no clinician sign-off is fabricated. The synthetic fixture enables them only to exercise review-marked documents.

## DI and connection boundaries

| Component | Responsibility / lifetime |
| --- | --- |
| `IRecommendationSource` | Existing singleton contract selects wards by default or explicitly approved `EhisRecommendationSource`. |
| `IExtractionRepository` | Existing Apollo persistence and historical result retrieval; unchanged registration architecture. |
| `IClinicalExtractionWriteBackService` | Singleton `ClinicalExtractionWriteBackService`; immutable configuration dependency, short connections per request. |
| `IClinicalExportAudit` | Existing metadata-only export preparation audit. |

Three separate configuration keys remain distinct: `ConnectionStrings:HospitalReadOnly`, `ConnectionStrings:HospitalWriteBack`, `ConnectionStrings:Postgres` (Apollo results). No credentials enter Angular. New connections disable parameter/error-detail logging and persisted security information. The writer requires a separately named expected role, refuses superuser/bypass-RLS, verifies UPDATE only on `extraction_json` and rejects UPDATE on `message` or broad INSERT/DELETE/TRUNCATE. The transaction cannot change source text. The DBA must restrict **all** other source-column updates, DDL, role memberships and function side effects as well; runtime checks are not a replacement for reviewed grants.

An inactive configuration example with empty credentials is included at `backend/db/hospital-proposals/STAGE20__configuration_DISABLED.example.json`. It is not loaded by the application. Do not enable its flags merely because synthetic tests pass.

## Save API and receipt

`POST /api/v1/emr/clinical-workspace/extractions/{extractionId}/save-json` uses the workspace authentication, clinician role, CSRF and source authorization rules. Its body is the selected `uhid`, `opNumber`, `opNoteId`, `sourceHash`, `sourceVersion`; the client never supplies clinical JSON for saving. The endpoint retrieves the persisted extraction and verifies its complete source binding. It limits simultaneous preparations to four and applies configured source/file size caps.

Without `download=true`, the response is a metadata-only receipt `{status, committed, detail, extractionId}`. With `download=true`, the body is the actual JSON attachment and save metadata is sent through `X-Apollo-Writeback-Status` and base64 UTF-8 JSON `X-Apollo-Writeback-Receipt`. The receipt headers are exposed through the existing CORS policy. `committed=false` means this request did not commit a write; `null` means commit acknowledgement is uncertain; `true` means COMMIT was acknowledged, even if a later read-back needs review. The UI displays Saved only for the verified Saved status; download success alone never means hospital save success.

| Status | Meaning |
| --- | --- |
| `Saved` | One authorized JSONB update committed and final read-back matched. |
| `AlreadySaved` | Same extraction/facts already persisted; no UPDATE issued, committed read-back matched. |
| `Disabled` | Explicit approval/configuration absent; authorized JSON remains downloadable. |
| `ReviewRequired` | Clinical review policy blocks saving. |
| `SourceChanged` | Snapshot stale; reload before a new extraction/save decision. |
| `Unauthorized` | Effective role, store or current entitlement does not permit this target. |
| `InvalidExtraction` | Schema/source/provider requirements failed. |
| `SaveConflict` | Existing different payload or failed source/result integrity check; no silent overwrite. |
| `DatabaseUnavailable` | Save cannot be confirmed; no automatic retry or inferred success. |

Early authorization/source failures also use the existing safe workspace 401/403/404/409 responses, validation failures use 422, size limits 413, and capacity limits 429. Unknown extraction IDs are not exposed across patient/note boundaries.

## Transaction and history protection

1. Build and schema-validate the JSON from persisted facts; record metadata-only export **preparation** audit before hospital saving. No transaction waits for model inference.
2. Open the separate writer and a bounded READ COMMITTED transaction (3-second lock timeout, 10-second statement timeout). Verify store, metadata, restricted role and current entitlement.
3. Lock the exact `(id::text, opnumber::text)` source row with FOR UPDATE, recheck entitlement, recompute source SHA-256/version including unchanged updateddate, and reject stale snapshots.
4. If JSONB is empty, parameterize one UPDATE using note ID, OP, original message and NULL output guard; bind the document as `NpgsqlDbType.Jsonb`. Require exactly one affected row. Only `extraction_json` is assigned.
5. Verify source and JSON inside the transaction, COMMIT, then verify source and JSON again after commit. Trigger changes to source text/timestamp or JSON fail verification and roll back when detected before commit.

An identical existing document is compared structurally, ignoring only generated `exportMetadata.exportedAt`, then returned unchanged. The repeat download contains the original committed document so downloaded JSON and JSONB compare equally. Different persisted content is a conflict even if the source text matches; no historical result is overwritten. Existing Apollo extraction records preserve history. A transport failure during COMMIT has unknown outcome; reconcile through a later explicit request/read rather than automatically repeating inference or assuming failure.

The preparation audit records identifiers, timestamp, source hash, verification state, size and prepared-document hash. It does **not** claim a hospital commit or hash the older attachment returned by an AlreadySaved result. The receipt is the save outcome; persistent hospital receipt/history storage would require a separately approved design. No note or clinical JSON is intentionally logged. Raw writer exceptions are converted to safe metadata receipts; reader/procedure exceptions are replaced with a safe EHIS exception before generic HTTP logging, without attaching the original exception. Synthetic trigger/procedure errors deliberately include clinical text to test both boundaries.

## Proposed DBA artifacts (not executed on hospital)

- `backend/db/hospital-proposals/STAGE20__metadata_preflight_READ_ONLY.sql`: catalog-only, read-only checks of columns, indexes, procedure definition/ACL/security-definer, triggers and dependencies. Catalog dependencies cannot establish all external/dynamic consumers.
- `backend/db/hospital-proposals/STAGE20__extraction_json_PROPOSED_DO_NOT_AUTO_RUN.sql`: idempotent additive nullable JSONB column with existing-type guard and bounded locks. Not an embedded Apollo migration; no auto execution, ownership or grants. The test adapts only the schema name to its generated synthetic schema, applies it twice, verifies source bytes are unchanged, and verifies an incompatible existing column is rejected without conversion.
- `backend/db/hospital-proposals/STAGE20__alternative_results_table_PROPOSAL.md`: history-table option if source-column changes are prohibited. Requires approved FK/key/version mapping and a future separately approved adapter; not represented as implemented activation.

The current five-field procedure remains unchanged. If consumers need JSON returned through a procedure, approve a versioned read procedure or separate read query. Review PUBLIC EXECUTE with its owner; no automatic revoke/grant is performed. Procedure execution does not imply table update permission. Approved rollback must preserve JSON/history and backups; there is no automatic DROP COLUMN.

## Verification evidence

| Check | Passed | Failed | Skipped | Evidence / scope |
| --- | ---: | ---: | ---: | --- |
| .NET Debug build | 1 | 0 | 0 | `backend/artifacts/stage20/verified-debug`; zero warnings/errors, separate intermediates. |
| .NET Release build | 1 | 0 | 0 | `backend/artifacts/stage20/verified-release`; zero warnings/errors, separate intermediates. |
| Final Stage 20 tests | 9 | 0 | 0 | `backend/tests/TestResults/stage20-hardened-writeback.trx`; offline + synthetic PostgreSQL. |
| Final browser E2E | 1 | 0 | 0 | `backend/tests/TestResults/stage20-hardened-browser.trx`; 40 browser assertions, real JSON/FHIR/CSV downloads. |
| Angular unit tests | 87 | 0 | 0 | `npm test -- --watch=false`; three test files, including eight separate save outcomes. |
| Angular production build | 1 | 0 | 0 | `npm run build`; production bundle 289.33 kB initial. |
| Launcher diagnostic rerun alone | 1 | 0 | 0 | `backend/tests/TestResults/stage20-launcher-rerun.trx`; earlier broad-run timeout did not reproduce alone. |
| Broad offline regression | 440 | 1 | 9 | 450 selected cases; `backend/tests/TestResults/stage20-final-regression.trx`; optional live-service classes and browser cases excluded. |
| Hospital integration / live Foundry / live FHIR | 0 | 0 | — | Blocked or untested; no hospital approval/mapping, no external verification attempted. |

Final counts and command results are recorded in `docs/stage20-evidence/verification-summary.json` and the matching TRX/log files. Synthetic tests cover refcursor retrieval, multiple notes, persisted Foundry provenance, all five populated categories, strict schema validation, exact JSONB row/read-back, UTF-8 source bytes, patient/OP/note/clinician/CSRF denials, stale text and timestamp versions, wrong store, mapping and approval gates, duplicate/concurrent saves, existing-payload preservation, writer failure, trigger rollback and clinical exception redaction. The browser checks real production Angular downloads and unchanged accordion behavior.

The broad suite's sole failure is the already documented `AuditRemediationTests.TerminologyVerification_DistinguishesFiveClassificationStates` at line 282: its Prednisolone acetate/base ingredient expectation is `exact_clinical_match`, while the validator returns `partial_match`. The validator and assertion were not changed to make this pass. The nine skips are pre-existing optional environment, Foundry benchmark, real-model safety/ablation and independently sealed evaluation gates. They are not counted as successful verification. The earlier unpooled broad run had 438 passed / 2 failed / 9 skipped (449 selected cases), including a launcher timeout; its standalone rerun passed and the serial broad run did not reproduce that timeout. The first resource-constrained broad attempt had 431 passed / 9 failed / 9 skipped (449 cases).

The broad suite used its `Stage20Final` build, before the final reader-exception guard and migration-test addition. The completed backend was then compiled into `Stage20Hardened` and verified with all nine focused tests, Debug/Release builds and the final browser run. Final Angular status wording is covered by 87 unit tests and the final production browser bundle. Counts describe each run, not a sum of overlapping suites. Build/source hashes and runtime process observations are captured in `implementation-manifest.json` and `runtime-check.json` beside the summary.

The broad first run encountered PostgreSQL max-client errors while test runs overlapped. That run is retained, not presented as passing. It also included a wrong-store rejection status mismatch (503 instead of 403); store verification now runs first and the focused rejection test passes without a write. Subsequent synthetic fixtures use `Pooling=false` on dedicated test connections; the final broad run also disables test-collection parallelism. No PostgreSQL limits or existing sessions were changed. One attempted test rebuild encountered a DLL held by the regression runner; final test compilation uses a separate `Stage20Hardened` output directory, with no running application outputs affected. Historical evidence was copied before regression runs to `backend/artifacts/stage20/pre-regression-20261201-162915/docs`; some legacy tests regenerate fixed-path benchmark artifacts, while supported evaluation output is redirected to Stage 20 artifacts. Those files are test evidence, not patient data or application runtime configuration.

Required verification commands (PowerShell from repository root; dedicated synthetic PostgreSQL prerequisites required):

```powershell
$env:TEST_POSTGRES_CONNECTION='Host=127.0.0.1;Port=5432;Database=cx_audit_test;Username=postgres;Pooling=false'
$env:APOLLO_EVALUATION_OUTPUT_ROOT='D:\AI Extraction\backend\artifacts\stage20\verified-regression'
dotnet build backend/Apollo.Backend.csproj -c Debug --no-restore -o backend/artifacts/stage20/verified-debug -p:IntermediateOutputPath=artifacts/stage20/obj/verified-debug/ -p:UseAppHost=false
dotnet build backend/Apollo.Backend.csproj -c Release --no-restore -o backend/artifacts/stage20/verified-release -p:IntermediateOutputPath=artifacts/stage20/obj/verified-release/ -p:UseAppHost=false
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore -o backend/tests/bin/Stage20Hardened/net10.0 -p:UseAppHost=false --filter FullyQualifiedName~Stage20WriteBackTests
# Run browser separately after building Angular; never point this variable at a hospital database.
$env:APOLLO_WORKSPACE_BROWSER='1'
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-build --no-restore -o backend/tests/bin/Stage20Hardened/net10.0 --filter FullyQualifiedName~Stage20_Procedure_Jsonb
# Broad offline regression (leave live service gates disabled; use a fresh logger filename).
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-build --no-restore -o backend/tests/bin/Stage20Hardened/net10.0 --filter 'FullyQualifiedName!~Adversarial25BenchmarkTests&FullyQualifiedName!~FoundryLiveSmokeTests&FullyQualifiedName!~Stage8OptionalLiveTests&FullyQualifiedName!~Stage9RealServiceBusSmokeTests&FullyQualifiedName!~ClinicalWorkspaceBrowserTests' -- xUnit.ParallelizeTestCollections=false
```

Angular commands are `npm test -- --watch=false` and `npm run build` in `frontend`. FHIR is syntactically validated and browser-downloaded using synthetic exports; interoperability against a live FHIR server is not claimed. Live Foundry, hospital reads/writes and real clinical effectiveness are untested and remain blocked.

## Hospital activation blockers and approval checklist

1. Supply and independently confirm authoritative source designation, verified UHID/OP/note mapping, exact `id` type/uniqueness/null rules, clinician entitlement view and revocation rules. No equivalence with wards is assumed.
2. Run only DBA-authorized metadata preflight, confirm the actual procedure signature/modes, exact five-field shape, read-only behavior, grants/owner/security-definer, PUBLIC EXECUTE scope and external application consumers.
3. Confirm timestamp precision/time-zone semantics and editing rules, source text encoding, note identity stability and approved server topology. Review triggers so JSON-only updates do not alter source message/updateddate; the implementation rejects such mutations.
4. Approve nullable `extraction_json jsonb` or an alternative history-table design, backup/restore and rollback procedures, DDL locking/window, dependencies and expected JSON storage size. No schema changes are authorized by this report.
5. Provision separate least-privilege reader, writer and Apollo credentials outside source control; constrain writer to the one approved output column, audit memberships and RLS policies, and verify reader/writer store identity. Do not borrow production credentials.
6. Approve clinical partial-export/save policies, institution-authorized Foundry processing, clinician review workflow, audit retention and hospital write-back permissions with a traceable approval reference.
7. Independently verify the mappings/permissions and rehearse under approved controls before any flag changes or deployment. Keep gates false until then. Activation/restart/deployment is outside this completed synthetic implementation task.
