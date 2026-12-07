# Apollo Clinical Extraction Platform

ASP.NET Core (.NET 10), Angular 21, and PostgreSQL clinical recommendation extraction platform. **Microsoft Foundry is the sole extraction provider in every environment.** All text, PDF, workspace, legacy NER/safety API, and signed-note worker extractions route through the configured Foundry endpoint and deployment with no local model or fallback engine.

## Configuration

Provide secrets via environment variables, `.NET user-secrets` (`Apollo-AIExtraction-Local`) in `Development`, or your deployment secret store. Never commit credentials.

| Setting | Purpose |
|---|---|
| `Foundry__Endpoint` | HTTPS Azure resource endpoint (root or `/openai/v1/`) |
| `Foundry__DeploymentName` | Deployed Microsoft Foundry model name |
| `Foundry__TargetModel` | Expected model family for validation and provenance |
| `Foundry__AuthenticationMode` | `EntraId` (preferred) or `ApiKey` |
| `Foundry__ApiKey` | Secret (required only in `ApiKey` mode) |
| `ConnectionStrings__Postgres` | Application platform database (`cx_platform`) |
| `ConnectionStrings__HospitalReadOnly` | Hospital EHIS database connection (`SSL Mode=VerifyFull` required in Production; reused for writeback when `HospitalWriteBack` is omitted) |
| `ClinicalWorkspace__Ehis__ExpectedReadRole` | Approved least-privilege non-superuser EHIS PostgreSQL role (e.g., `l3_1080656`; reused as `ExpectedWriteRole` when omitted) |
| `Security__LedgerEncryptionKey` | Persistent secret required outside `Development` |

Invalid required Foundry configuration prevents startup in every environment. Platform migrations live under `backend/db/platform/migrations/` (`V0009`–`V0013`).

## Exports & Hospital Writeback

- **Default JSON download (`format=json` / `compact-json`):** `apollo.clinical.compact.v1` (`backend/contracts/exports/clinical-extraction.compact.v1.schema.json`), storing the source text and UTF-16 offset convention once with validated evidence spans and linking to full execution provenance via `auditRef`.
- **Full Audit JSON download (`format=audit-json`):** `apollo.clinical-extraction.export.v1` (`backend/contracts/exports/clinical-extraction.export.v1.schema.json`), retaining full execution metadata, tokens, attempts, and persisted snapshots.
- **FHIR R4 (`format=fhir`) & CSV (`format=csv`):** Derived from the same validated extraction projection with matching stable UUIDv5 entity IDs.
- **Hospital EHIS Writeback:** Disabled by default. Uses `ehis.sp_update_opemrnotes_nlp_ai_extraction_v2` to save `apollo.clinical-extraction.export.v1` to exactly one row identified by the selected OP number and encounter note ID (`opNoteId` → `ehis.opemrnotes_nlp.id`). Other notes under the same OP number keep their own results, even when their messages differ. The OP-wide V1 procedure is rejected, including legacy single-row approval flags.

For activation, deploy [the exact-note V2 procedure](backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql), remove PUBLIC execution rights, and have the DBA run [DBA__harden_l3_1080656_privileges.sql](backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql) so `l3_1080656` has no broad table DML and holds only column-level `SELECT (id, opnumber, message, createddate, updateddate, ai_extraction_fields)`, column-level `UPDATE (ai_extraction_fields, updateddate)`, `SELECT` on `ehis.apollo_clinical_access`, and `EXECUTE` on `sp_get_opemrnotes_nlp` and V2. Record the read mapping, DBA and exact-note approval references, deployed definition SHA-256, and role (`ExpectedWriteRole` defaults to `ExpectedReadRole` and `HospitalWriteBack` defaults to `HospitalReadOnly` when omitted) using [the disabled configuration example](backend/db/hospital-proposals/STAGE21__configuration_DISABLED.example.json), then enable writeback. A successful new save writes the full audit JSON and stamps `updateddate` with the database transaction's `CURRENT_TIMESTAMP`; both values are checked before and after commit. An identical saved extraction returns `AlreadySaved` without changing the timestamp. Source messages stay unchanged; stale sources and existing conflicting extractions are rejected.

Both development and production default to `SourceKind=EhisProcedure`: OP searches select existing notes from `ehis.opemrnotes_nlp` inside `SET TRANSACTION READ ONLY`, and `ehis.sp_get_opemrnotes_nlp` supplies the selected row's `message` for extraction. The hospital EHIS connection, approved least-privilege role (`l3_1080656`) and verified entitlement mapping must be configured. An empty EHIS table produces no selectable encounters; there is no fallback to `wards.opnotes` or automatic copy into EHIS. A separate hospital encounter ID, if present in another table, needs an explicit DBA mapping; this workflow uses the selected note's existing ID instead of assuming a column or reusing an unrelated ID.

## Build, Test & Run

```powershell
# Frontend
cd frontend
npm ci
npm run build
npm test -- --watch=false
cd ..

# Backend
dotnet restore AIExtraction.slnx --locked-mode
dotnet build AIExtraction.slnx --no-restore
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore

# Local Development launcher
.\Start-Apollo.ps1
```

For deployment, build Angular first, then run `dotnet publish backend/Apollo.Backend.csproj -c Release --no-restore -o <output-dir>` (bundles `frontend/dist/cx-review-ui/browser` into `wwwroot`). Database integration tests require a disposable `cx_audit_test*` database via `TEST_POSTGRES_CONNECTION`; Playwright browser tests additionally require `APOLLO_WORKSPACE_BROWSER=1`.
