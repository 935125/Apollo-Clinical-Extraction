# Security remediation and exact changes

8 existing source/configuration/documentation files changed against the Phase 3 fingerprinted baseline. Five implementation/qualification support files were added, plus this audit directory and its raw evidence. The complete per-file list, including every report/raw artifact, is in [FILE_CHANGE_MANIFEST.json](FILE_CHANGE_MANIFEST.json); [SHA256SUMS.txt](SHA256SUMS.txt) records bytes.

| Existing file | Change and purpose |
|---|---|
| `.github/workflows/ci.yml` | Bind the tested candidate/migration manifest, run local qualification, then default Production promotion guard; unresolved external gates fail the release job. Upload review candidate/evidence. Hosted execution remains NOT VERIFIED. |
| `README.md` | Document actual Phase 3 results, local-only V0014, new authorization contract and remaining Production NO-GO. |
| `backend/Workspace/EhisClinicalExtractionStoredProcedureWriter.cs` | Require protected database authorization metadata and the pinned, constrained definer while retaining native V2 signature, SHA and restricted PUBLIC EXECUTE checks. |
| `backend/Workspace/EhisRecommendationSource.cs` | Outside Development, require database authorization evidence/binding before source access; local secure fixtures opt in explicitly. Existing Development compatibility remains. |
| `backend/tests/Stage20WriteBackTests.cs` | Install the new migration, use real constrained LOGINs, pin new metadata and dispose only unique owned roles/schema. The original APOLLO-P0-002 assertion file is untouched. |
| `backend/tests/Stage21ProcedureTests.cs` | Retain SHA/PUBLIC/overload denials. Replace the obsolete blanket definer-bit mutation with an unapproved runtime-LOGIN definer owner, which must be rejected. Approved NOLOGIN definer is a deliberate new constrained protocol, not an authentication bypass. |
| `backend/tests/SuppliedProcedureAuditTests.cs` | Direct corruption now must return Unauthorized. Add a real authorized routine write followed by a deliberately mismatched test receipt and require SaveConflict/rollback; retain concurrency/source/output assertions. |
| `scripts/Assert-ReleaseQualification.ps1` | Require all 448 exact mandatory test IDs, complete runtime/static dependencies, candidate/test assembly fingerprints, V0014 receipt/checksum and external gates. Default scope is ProductionPromotion. |

| New implementation/support file | Behavior |
|---|---|
| `backend/db/hospital-proposals/V0014__disposable_clinical_authorization.sql` | Transactional/repeatable explicitly disposable authorization contract; literal database prefix, marker and loopback preflight; constrained roles, protected binding/migration receipt, filtered entitlement view, forced RLS, pinned V2 and output guard. |
| `backend/Workspace/EhisDatabaseAuthorization.cs` | Fail-closed catalog/subject validation: actual login, no privileged role attributes/memberships, forced RLS, policy count, protected migration checksum, pinned active mutation trigger and constrained routine owner/search_path. |
| `backend/tests/Phase3AdversarialSqlTests.cs` | Fifteen genuine PostgreSQL methods with independent raw SQL, constrained logins, before/after fingerprints, SQLSTATEs, authorized workflow, rollback/revocation/pooling and migration checks. |
| `scripts/New-QualificationManifest.ps1` | Refuse failed/incomplete qualification before making a new candidate copy; fingerprint every file and bind exact TRX/tested backend/security receipt. Never overwrite an existing candidate. |
| `scripts/release-required-tests.json` | Retain all 433 previously executed mandatory cases, including the failed critical case, plus all 15 new security cases as exact IDs/display names. Duplicate truncated theory names remain distinct. |

## SQL scope and ownership

Only new owned loopback databases/schemas/roles and synthetic records were modified. V0001-V0013 and every historical hospital/simulator SQL source remain byte-identical. V0014 is **not** added to platform startup or the administrative migration CLI. It uses the next local contract version while refusing institutional execution. The five existing entitlement-view columns are preserved; the additional principal-binding/migration tables are explicitly local contract objects, not assumptions about hidden hospital columns.

Runtime retains only required source/output column grants, schema USAGE and controlled EXECUTE. UPDATE column ACLs are retained for the existing SELECT FOR UPDATE protocol; RLS and the mutation trigger enforce the independent write boundary. Table owner, policy-helper owner and procedure owner are distinct NOLOGIN/nonprivileged roles with no runtime membership. Their extra view/principal UPDATE grants support row locking inside fixed trusted code, not caller-set identity. All installed routine PUBLIC EXECUTE privileges are revoked. The captured default-ACL list documents built-in defaults for future administrative object creation; there was no blanket change to unrelated creator defaults. Future institution deployments require a default-privilege policy and effective ACL review.

Existing V2/source interfaces, clinical schemas, terminology, providers, exports, UTF-16 behavior, source/audit records, PDF code and disabled writeback/worker defaults remain. Institution schema/privileges/procedures were not changed. No cloud resource, paid request, deploy, commit or push occurred.

The first full run exposed two obsolete test-protocol expectations and a new lock-timeout setup error. The meaningful assertions were retained/strengthened as described above; PostgreSQL's rolled-back multi-statement SET was replaced with a separate persistent timeout command. A final script review replaced SQL LIKE wildcard matching with literal-prefix plus loopback checks. All intermediate failures and earlier passing runs are retained separately; the final qualifying runs use the final d415... migration fingerprint recorded in the machine evidence.

## Integration inputs and staging use

Outside Development the source adapter always requires this approved database authorization contract. The Development opt-in is `ClinicalWorkspace:Ehis:RequireDatabaseAuthorization=true`; setting it false cannot disable the Production check. In addition to existing issuer/mapping/EHIS approvals and read/write connections, protected server configuration must provide:

| Configuration key under ClinicalWorkspace:WriteBack | Required value source |
|---|---|
| ExpectedProcedureOwner | Actual approved NOLOGIN, nonprivileged, non-table-owner V2 role; never an invented hospital role |
| ApprovedDefinitionSha256 | DBA-reviewed SHA-256 of pg_get_functiondef for the exact native V2 signature |
| ApprovedSecurityMigrationSha256 | Reviewed deployed security-script/receipt checksum; actual V0014 in the disposable fixture only |
| ApprovedMutationGuardSha256 | Reviewed SHA-256 of pg_get_functiondef for the active output guard |

These catalog inputs do not enable writeback. Enabled remains false. Read/write connections must authenticate as the correct bound SQL principal, with no administrative credentials plus role-option shortcut. The current static connection resolver does not provision/delegate a credential per clinician; an approved integration adapter remains a Production blocker. Real credentials/keys belong in approved secret providers, never the report or repository.

For local reproduction, use only a new marked loopback cx_audit_test* database, set TEST_POSTGRES_CONNECTION/APOLLO_TEST_DATABASE_DISPOSABLE=1 and run the Phase3AdversarialSqlTests and original boundary test. The Stage20 fixture creates its own unique constrained roles/schema and renders/applies V0014 after target verification. Set APOLLO_WORKSPACE_BROWSER=1, APOLLO_PG_DUMP/APOLLO_PG_RESTORE and a fresh APOLLO_PUBLISH_ROOT for complete text qualification. Run the unchanged text filter, then New-QualificationManifest.ps1 and Assert-ReleaseQualification.ps1 with explicit LocalQualification. ProductionPromotion remains the default and must reject the unresolved gate document. See the CI source for exact portable command arguments; no command here authorizes hospital execution.
