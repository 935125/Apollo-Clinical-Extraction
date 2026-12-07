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
| `ConnectionStrings__HospitalReadOnly` | Dedicated read-only hospital EHIS database (`SSL Mode=VerifyFull` required for remote hosts) |
| `ClinicalWorkspace__Ehis__ExpectedReadRole` | Expected least-privilege EHIS read-only PostgreSQL role |
| `Security__LedgerEncryptionKey` | Persistent secret required outside `Development` |

Invalid required Foundry configuration prevents startup in every environment. Platform migrations live under `backend/db/platform/migrations/` (`V0009`–`V0013`).

## Exports & Hospital Writeback

- **Default JSON download (`format=json` / `compact-json`):** `apollo.clinical.compact.v1` (`backend/contracts/exports/clinical-extraction.compact.v1.schema.json`), storing the source text and UTF-16 offset convention once with validated evidence spans and linking to full execution provenance via `auditRef`.
- **Full Audit JSON download (`format=audit-json`):** `apollo.clinical-extraction.export.v1` (`backend/contracts/exports/clinical-extraction.export.v1.schema.json`), retaining full execution metadata, tokens, attempts, and persisted snapshots.
- **FHIR R4 (`format=fhir`) & CSV (`format=csv`):** Derived from the same validated extraction projection with matching stable UUIDv5 entity IDs.
- **Hospital EHIS Writeback:** Disabled by default. Uses `ehis.sp_update_opemrnotes_nlp_ai_extraction_v2` to save `apollo.clinical-extraction.export.v1` to exactly one row identified by the selected OP number and encounter note ID (`opNoteId` → `ehis.opemrnotes_nlp.id`). Other notes under the same OP number keep their own results, even when their messages differ. The OP-wide V1 procedure is rejected, including legacy single-row approval flags.

For activation, the DBA must deploy [the exact-note V2 procedure](backend/db/hospital-proposals/STAGE21__exact_note_v2_REVIEW_ONLY.sql), remove PUBLIC execution rights, and grant the separate writer role SELECT on the source/access view, EXECUTE on V2, and UPDATE on **only** `ai_extraction_fields` and `updateddate`. Record the read mapping, DBA and exact-note approval references, deployed definition SHA-256, writer role and `HospitalWriteBack` connection using [the disabled configuration example](backend/db/hospital-proposals/STAGE21__configuration_DISABLED.example.json), then enable writeback. A successful new save writes the full audit JSON and stamps `updateddate` with the database transaction's `CURRENT_TIMESTAMP`; both values are checked before and after commit. An identical saved extraction returns `AlreadySaved` without changing the timestamp. Source messages stay unchanged; stale sources and existing conflicting extractions are rejected.

Both development and production default to `SourceKind=EhisProcedure`: OP searches select existing notes from `ehis.opemrnotes_nlp`, and `ehis.sp_get_opemrnotes_nlp` supplies the selected row's `message` for extraction. The dedicated read connection, restricted reader role and verified entitlement mapping must be configured. An empty EHIS table produces no selectable encounters; there is no fallback to `wards.opnotes` or automatic copy into EHIS. A separate hospital encounter ID, if present in another table, needs an explicit DBA mapping; this workflow uses the selected note's existing ID instead of assuming a column or reusing an unrelated ID.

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
