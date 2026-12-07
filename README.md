# Apollo Clinical Extraction Platform

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Angular 21](https://img.shields.io/badge/Angular-21-DD0031?logo=angular&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-Database-4169E1?logo=postgresql&logoColor=white)
![Microsoft Foundry](https://img.shields.io/badge/Microsoft%20Foundry-Sole%20Provider-0078D4)
![FHIR R4](https://img.shields.io/badge/HL7%20FHIR-R4-E44D26)
![EHIS writeback](https://img.shields.io/badge/EHIS%20Writeback-Disabled%20by%20Default-E08E0B)

Apollo is a clinical recommendation extraction platform built with ASP.NET Core (.NET 10), Angular 21, PostgreSQL, and Microsoft Foundry. It transforms unstructured clinical text and PDF documents into structured, evidence-linked clinical recommendations with execution provenance, versioned exports, and controlled hospital EHIS integration.

> [!IMPORTANT]
> **Microsoft Foundry is the sole extraction provider in every environment.** Text, PDF, clinical workspace, legacy NER and safety APIs, and signed-note worker extractions all use the configured Foundry endpoint and deployment. There is no local model, alternative extraction provider, or fallback engine. Invalid required Foundry configuration prevents startup, including in Development.

> [!WARNING]
> Hospital EHIS writeback is disabled by default. It must not be enabled until the exact-note V2 stored procedure, least-privilege access, entitlement mapping, and required approvals have been verified.

## Table of contents

- [Platform capabilities](#platform-capabilities)
- [Technology stack](#technology-stack)
- [System architecture](#system-architecture)
- [Clinical extraction pipeline](#clinical-extraction-pipeline)
- [Hospital EHIS integration](#hospital-ehis-integration)
- [Exact-note hospital writeback](#exact-note-hospital-writeback)
- [Export formats and contracts](#export-formats-and-contracts)
- [Security and data integrity](#security-and-data-integrity)
- [Repository structure](#repository-structure)
- [Configuration](#configuration)
- [Getting started](#getting-started)
- [Testing](#testing)
- [Deployment](#deployment)
- [Production readiness checklist](#production-readiness-checklist)
- [Troubleshooting](#troubleshooting)
- [Architectural invariants](#architectural-invariants)
- [Clinical data governance](#clinical-data-governance)

## Platform capabilities

| Capability | Description |
| --- | --- |
| Clinical text extraction | Extract structured clinical recommendations from unstructured text. |
| PDF extraction | Extract clinical recommendations from PDF documents using the configured Foundry deployment. |
| Clinical workspace | Search existing EHIS notes by OP number, select a note, extract, review, and export results. |
| Legacy API compatibility | Route legacy NER and safety API extraction through Microsoft Foundry. |
| Signed-note processing | Route signed-note worker extractions through Microsoft Foundry. |
| Evidence traceability | Preserve validated source evidence spans using the UTF-16 offset convention. |
| Execution provenance | Retain execution metadata, token usage, attempts, and persisted snapshots in the full audit export. |
| Versioned exports | Support compact JSON, full audit JSON, FHIR R4, and CSV. |
| Deterministic identifiers | Use matching stable UUIDv5 entity IDs in FHIR R4 and CSV exports. |
| Controlled EHIS writeback | Save the full audit JSON to the selected note only, when explicitly enabled and approved. |
| Data integrity | Reject stale sources and conflicting existing extractions; preserve timestamps on identical repeated saves. |

## Technology stack

| Layer | Technology |
| --- | --- |
| Frontend | Angular 21 |
| Backend | ASP.NET Core / .NET 10 |
| AI extraction | Microsoft Foundry (sole provider) |
| Foundry authentication | Microsoft Entra ID (preferred) or API key |
| Platform database | PostgreSQL (`cx_platform`) |
| Hospital integration | EHIS PostgreSQL and approved stored procedures |
| Export contracts | Versioned JSON schemas |
| Clinical interoperability | HL7 FHIR R4 |
| Browser testing | Playwright |
| Local launcher | PowerShell |
| Architecture documentation | Mermaid |

## System architecture

The following diagrams describe the **logical architecture and data flows**. Diagram nodes represent responsibilities, not necessarily individual classes, services, processes, or deployment units. They do not prescribe an internal implementation order beyond the documented guarantees.

```mermaid
flowchart LR
    USER["Clinical user"] --> UI["Angular 21 workspace"]

    subgraph APP["Apollo application - ASP.NET Core / .NET 10"]
        API["Application APIs"]
        TXT["Text and PDF extraction"]
        WS["Clinical workspace"]
        LEGACY["Legacy NER and safety APIs"]
        WORKER["Signed-note worker"]
        EXTRACT["Foundry extraction routing"]
        PROJECTION["Validated extraction projection"]
        AUDIT["Execution provenance and audit"]
        EXPORT["Export generation"]
        WRITE["Approved exact-note writeback"]

        API --> TXT
        API --> WS
        API --> LEGACY
        TXT --> EXTRACT
        WS --> EXTRACT
        LEGACY --> EXTRACT
        WORKER --> EXTRACT
        EXTRACT --> PROJECTION
        PROJECTION --> AUDIT
        PROJECTION --> EXPORT
        AUDIT --> WRITE
        WS -. "Explicit save when enabled" .-> WRITE
    end

    subgraph AI["AI provider boundary"]
        FOUNDRY["Microsoft Foundry<br/>Configured endpoint and deployment"]
    end

    subgraph PLATFORM["Platform data boundary"]
        PG[("PostgreSQL: cx_platform")]
    end

    subgraph HOSPITAL["Hospital EHIS boundary"]
        READ["Entitlement-controlled read access"]
        V2["Approved exact-note V2 procedure"]
        NOTES[("ehis.opemrnotes_nlp")]
        READ --> NOTES
        V2 --> NOTES
    end

    UI --> API
    EXTRACT <-->|"HTTPS / Entra ID or API key"| FOUNDRY
    AUDIT --> PG
    WS --> READ
    EXPORT --> API
    WRITE --> V2

    classDef provider fill:#0078D4,stroke:#005A9E,color:#fff
    classDef database fill:#336791,stroke:#244B69,color:#fff
    class FOUNDRY provider
    class PG,NOTES database
```

### Architecture principles

- One extraction provider in all environments, with no fallback.
- Separation between platform persistence and hospital EHIS persistence.
- Validated clinical evidence and versioned export contracts.
- Traceable execution provenance and controlled writeback.
- Least-privilege hospital access and explicit note targeting.
- Startup validation of required Foundry configuration.

## Clinical extraction pipeline

All extraction entry points use the configured Microsoft Foundry endpoint and deployment. Provider or extraction failures must not cause routing to an alternative model engine.

```mermaid
flowchart LR
    subgraph INPUTS["Supported extraction entry points"]
        direction LR
        TEXT["Text"]
        PDF["PDF"]
        WS["EHIS workspace note"]
        NER["Legacy NER / safety API"]
        SIGNED["Signed-note worker"]
    end

    TEXT --> ROUTE["Configured Foundry extraction routing"]
    PDF --> ROUTE
    WS --> ROUTE
    NER --> ROUTE
    SIGNED --> ROUTE
    ROUTE --> FOUNDRY["Microsoft Foundry"]
    FOUNDRY --> RESULT{"Usable extraction response?"}
    RESULT -->|No| ERROR["Extraction failure - no fallback"]
    RESULT -->|Yes| VALIDATE["Validate source evidence and extraction"]
    VALIDATE --> VALID{"Valid projection?"}
    VALID -->|No| ERROR
    VALID -->|Yes| PROJECTION["Validated extraction projection"]
    PROJECTION --> AUDIT["Execution provenance and snapshots"]
    AUDIT --> DB[("Platform PostgreSQL")]
    PROJECTION --> EXPORT["Versioned export generation"]
    EXPORT --> COMPACT["Compact JSON"]
    EXPORT --> FULL["Full audit JSON"]
    EXPORT --> FHIR["FHIR R4"]
    EXPORT --> CSV["CSV"]

    classDef provider fill:#0078D4,stroke:#005A9E,color:#fff
    classDef blocked fill:#B91C1C,stroke:#991B1B,color:#fff
    class FOUNDRY provider
    class ERROR blocked
```

### Foundry-only provider policy

| Extraction entry point | Provider | Fallback |
| --- | --- | --- |
| Text extraction | Microsoft Foundry | None |
| PDF extraction | Microsoft Foundry | None |
| Clinical workspace | Microsoft Foundry | None |
| Legacy NER API | Microsoft Foundry | None |
| Legacy safety API | Microsoft Foundry | None |
| Signed-note worker | Microsoft Foundry | None |

Required Foundry configuration must be valid before the application starts. The configured deployment and expected target model support validation and execution provenance. This policy applies equally to Development and Production.

## Hospital EHIS integration

### Source of truth

Both Development and Production default to `SourceKind=EhisProcedure`.

- OP searches select existing notes from `ehis.opemrnotes_nlp` inside `SET TRANSACTION READ ONLY`.
- `ehis.sp_get_opemrnotes_nlp` supplies the selected row's `message` for extraction.
- The hospital EHIS connection, approved least-privilege database role, and verified entitlement mapping must be configured.
- An empty EHIS table produces no selectable encounters.
- There is no fallback to `wards.opnotes` and no automatic copy of notes into EHIS.

The selected existing EHIS note ID is the authoritative writeback identifier:

```text
opNoteId -> ehis.opemrnotes_nlp.id
```

A separate encounter ID in another hospital table, if present, requires explicit DBA mapping. Do not assume that an unrelated encounter identifier is interchangeable with the selected EHIS note ID.

### Clinical workspace sequence

```mermaid
flowchart LR
    SEARCH["Clinical user / Angular workspace<br/>Search by OP number"] --> REQUEST["Apollo API<br/>Request selectable notes"]
    REQUEST --> READ["Hospital EHIS<br/>Verify access and search existing notes<br/>in a read-only transaction"]
    READ --> AVAILABLE{"Authorized notes available?"}
    AVAILABLE -->|No| EMPTY["Angular workspace<br/>No encounters available"]
    AVAILABLE -->|Yes| SELECT["Angular workspace<br/>Return notes and select exact opNoteId"]
    SELECT --> MESSAGE["Apollo API / Hospital EHIS<br/>Retrieve selected message via<br/>sp_get_opemrnotes_nlp"]
    MESSAGE --> FOUNDRY["Microsoft Foundry<br/>Extract using configured deployment"]
    FOUNDRY --> VALIDATE["Apollo API<br/>Validate response and source evidence"]
    VALIDATE --> AUDIT["Platform PostgreSQL<br/>Persist execution provenance<br/>Return audit reference"]
    AUDIT --> RESULT["Apollo API / Angular workspace<br/>Return validated extraction<br/>Review and export results"]

    classDef provider fill:#0078D4,stroke:#005A9E,color:#fff
    classDef database fill:#336791,stroke:#244B69,color:#fff
    classDef success fill:#0F766E,stroke:#115E59,color:#fff
    class FOUNDRY provider
    class READ,AUDIT database
    class RESULT success
```

The horizontal workflow shows the intended successful extraction flow and the empty-note case. Exact API routes, authorization implementation, and failure response codes are not specified here.

## Exact-note hospital writeback

Writeback is **disabled by default**. When explicitly approved and enabled, Apollo uses the following procedure to save the full audit export:

```sql
ehis.sp_update_opemrnotes_nlp_ai_extraction_v2
```

The target is exactly one row identified by the selected OP number and the selected encounter note ID (`opNoteId`). The payload is `apollo.clinical-extraction.export.v1`.

The OP-wide V1 procedure is rejected, including when legacy single-row approval flags are supplied. The V2 procedure is required even when an OP number currently has only one note.

### Exact-note isolation

```mermaid
flowchart LR
    OP["Selected OP number"]
    OP --> A["Note A - existing ID"]
    OP --> B["Note B - selected opNoteId"]
    OP --> C["Note C - existing ID"]

    A --> KEEP_A["Unchanged"]
    C --> KEEP_C["Unchanged"]
    B --> V2["Approved exact-note V2 procedure"]
    V2 --> SAVE["Save full audit JSON<br/>Stamp updateddate for a new save"]
    SAVE --> SAME_SOURCE["Selected note message stays unchanged"]

    classDef selected fill:#0078D4,stroke:#005A9E,color:#fff
    classDef success fill:#0F766E,stroke:#115E59,color:#fff
    class B,V2 selected
    class SAVE success
```

Other notes under the same OP number retain their own messages, extraction results, and timestamps, even if their source messages differ from the selected note's message.

### Writeback decision flow

```mermaid
flowchart LR
    START["Request hospital save"] --> ENABLED{"Writeback enabled?"}
    ENABLED -->|No| BLOCK["Writeback blocked"]
    ENABLED -->|Yes| APPROVAL{"Approved V2 configuration,<br/>role and access verified?"}
    APPROVAL -->|No| BLOCK
    APPROVAL -->|Yes| TARGET{"Exact note and current<br/>source message verified?"}
    TARGET -->|No| STALE["Reject stale or invalid target"]
    TARGET -->|Yes| EXISTING{"Existing saved extraction?"}
    EXISTING -->|Identical| SAME["AlreadySaved<br/>Timestamp unchanged"]
    EXISTING -->|Conflicting| CONFLICT["Reject conflict"]
    EXISTING -->|None| WRITE["Execute exact-note V2<br/>Store full audit JSON and transaction timestamp"]
    WRITE --> PRE{"JSON and timestamp verified<br/>before commit?"}
    PRE -->|No| NO_COMMIT["Do not commit a failed verification"]
    PRE -->|Yes| COMMIT["Commit transaction"]
    COMMIT --> POST{"Persisted JSON and timestamp<br/>verified after commit?"}
    POST -->|Yes| SUCCESS["Verified successful save"]
    POST -->|No| INVESTIGATE["Post-commit verification failure<br/>Investigate persisted state"]

    classDef success fill:#0F766E,stroke:#115E59,color:#fff
    classDef blocked fill:#B91C1C,stroke:#991B1B,color:#fff
    classDef neutral fill:#475569,stroke:#334155,color:#fff
    class SUCCESS success
    class BLOCK,STALE,CONFLICT,NO_COMMIT,INVESTIGATE blocked
    class SAME neutral
```

This is a logical representation of the writeback safeguards, not a specification of their exact internal check order or error codes. A post-commit verification failure must not be interpreted as proof that the committed write was rolled back. The persisted state must be investigated using the approved operational process.

### Writeback guarantees

| Condition | Required behavior |
| --- | --- |
| Writeback disabled | No hospital write. |
| OP-wide V1 procedure configured | Reject writeback, including legacy single-row approval flags. |
| Valid new save | Persist full audit JSON to exactly one selected note. |
| Identical saved extraction | Return `AlreadySaved` without changing `updateddate`. |
| Existing conflicting extraction | Reject the writeback. |
| Stale source | Reject the writeback. |
| Other notes under the same OP number | Remain unchanged. |
| Source note message | Remains unchanged. |
| Timestamp for a successful new save | Set `updateddate` to the database transaction's `CURRENT_TIMESTAMP`. |
| Persistence verification | Check both the JSON value and timestamp before and after commit. |

In PostgreSQL, `CURRENT_TIMESTAMP` is the start time of the current transaction; it is not a separate wall-clock timestamp obtained after commit.

### DBA activation procedure

Do not enable hospital writeback until all required approvals and deployment checks have been completed.

1. Have the DBA deploy the approved [exact-note V2 procedure](backend/db/hospital-proposals/DEPLOY__ehis_exact_note_v2.sql).
2. Remove `PUBLIC` execution rights from the V2 procedure.
3. Have the DBA apply [least-privilege role hardening](backend/db/hospital-proposals/DBA__harden_l3_1080656_privileges.sql).
4. Verify the approved non-superuser read and write roles and the entitlement/read mapping.
5. Record the DBA approval reference and exact-note approval reference.
6. Record the SHA-256 of the deployed procedure definition using the approved verification process.
7. Populate the required settings using the [disabled configuration example](backend/db/hospital-proposals/STAGE21__configuration_DISABLED.example.json). Keep writeback disabled during configuration and verification.
8. Verify exact-note isolation, idempotency, source integrity, conflict rejection, and timestamp persistence in an approved test environment.
9. Enable writeback only after the required approvals and checks are complete.

If `HospitalWriteBack` is omitted, the `HospitalReadOnly` connection is reused for writeback. If `ExpectedWriteRole` is omitted, `ExpectedReadRole` is reused. These defaults do not remove the need for writeback approval, role verification, or appropriate database privileges.

### Required EHIS privileges

The example approved role is `l3_1080656`. It must be a non-superuser, have no broad table DML privileges, and retain only the approved application permissions described below.

| Database object | Permission | Scope |
| --- | --- | --- |
| `ehis.opemrnotes_nlp` | Column-level `SELECT` | `id`, `opnumber`, `message`, `createddate`, `updateddate`, `ai_extraction_fields` |
| `ehis.opemrnotes_nlp` | Column-level `UPDATE` | `ai_extraction_fields`, `updateddate` |
| `ehis.apollo_clinical_access` | `SELECT` | Approved entitlement mapping |
| `ehis.sp_get_opemrnotes_nlp` | `EXECUTE` | Approved note retrieval procedure |
| `ehis.sp_update_opemrnotes_nlp_ai_extraction_v2` | `EXECUTE` | Approved exact-note writeback procedure |

In particular, no broad table-level `INSERT`, `UPDATE`, or `DELETE` grants should be used to bypass the approved least-privilege configuration. The role must not have permission to modify the source `message` through the approved grants.

Use the DBA hardening script and deployment approval process rather than granting additional access to resolve application permission errors.

## Export formats and contracts

```mermaid
flowchart LR
    SOURCE["Original clinical source text"] --> PROJECTION["Validated extraction projection"]
    EVIDENCE["Validated evidence spans<br/>UTF-16 offset convention"] --> PROJECTION

    PROJECTION --> COMPACT["Compact JSON<br/>apollo.clinical.compact.v1"]
    PROJECTION --> FULL["Full audit JSON<br/>apollo.clinical-extraction.export.v1"]
    PROJECTION --> FHIR["FHIR R4"]
    PROJECTION --> CSV["CSV"]

    AUDIT["Execution provenance<br/>Metadata, tokens, attempts, snapshots"] --> FULL
    COMPACT -. "auditRef links to provenance" .-> AUDIT
    IDS["Matching stable UUIDv5 entity IDs"] --> FHIR
    IDS --> CSV
    FULL --> WRITEBACK["Approved exact-note EHIS writeback"]

    classDef export fill:#0F766E,stroke:#115E59,color:#fff
    class COMPACT,FULL,FHIR,CSV export
```

### Supported formats

| `format` parameter | Output | Purpose |
| --- | --- | --- |
| `json` | Compact JSON | Default download and lightweight consumption |
| `compact-json` | Compact JSON | Explicit compact representation |
| `audit-json` | Full audit JSON | Detailed execution provenance and approved EHIS writeback payload |
| `fhir` | FHIR R4 | Clinical interoperability |
| `csv` | CSV | Tabular analysis and reporting |

### Compact JSON

**Contract:** `apollo.clinical.compact.v1`

**Schema:** [clinical-extraction.compact.v1.schema.json](backend/contracts/exports/clinical-extraction.compact.v1.schema.json)

The compact representation stores the source text and UTF-16 offset convention once, retains validated evidence spans, and links to full execution provenance using `auditRef`.

### Full audit JSON

**Contract:** `apollo.clinical-extraction.export.v1`

**Schema:** [clinical-extraction.export.v1.schema.json](backend/contracts/exports/clinical-extraction.export.v1.schema.json)

The full audit representation retains full execution metadata, token usage, attempts, and persisted snapshots. This is the payload required for approved hospital writeback; the compact export is not a substitute for the full audit export.

### FHIR R4 and CSV

Both FHIR R4 and CSV are derived from the same validated extraction projection and use matching stable UUIDv5 entity IDs. Refer to the versioned export contracts and implementation for the precise representation of individual fields.

## Security and data integrity

```mermaid
flowchart LR
    subgraph CONFIG["Configuration and secrets"]
        direction LR
        SECRETS["Environment variables / local user-secrets / deployment secret store"]
        AUTH["Foundry authentication"]
        KEY["Persistent ledger encryption key"]
    end

    subgraph APP["Apollo application boundary"]
        CHECK{"Required Foundry<br/>configuration valid?"}
        API["Clinical extraction and workspace"]
        LEDGER["Ledger protection"]
        ACCESS["EHIS entitlement and role checks"]
        WRITE["Approved exact-note writeback"]
    end

    subgraph EXT["External data and AI boundaries"]
        FOUNDRY["Microsoft Foundry"]
        PG[("Platform PostgreSQL")]
        EHIS[("Hospital EHIS PostgreSQL")]
    end

    SECRETS --> CHECK
    AUTH --> CHECK
    CHECK -->|No| STOP["Startup blocked"]
    CHECK -->|Yes| API
    KEY --> LEDGER
    API -->|"Authenticated HTTPS"| FOUNDRY
    API --> LEDGER
    LEDGER --> PG
    API --> ACCESS
    ACCESS -->|"Read-only OP search / approved role"| EHIS
    ACCESS --> WRITE
    WRITE -->|"V2 only when approved and enabled"| EHIS

    classDef provider fill:#0078D4,stroke:#005A9E,color:#fff
    classDef blocked fill:#B91C1C,stroke:#991B1B,color:#fff
    class FOUNDRY provider
    class STOP blocked
```

| Control | Requirement |
| --- | --- |
| Secret management | Never commit credentials or encryption keys. |
| Foundry transport | Configure an HTTPS Azure resource endpoint. |
| Foundry authentication | Prefer Microsoft Entra ID; use API key mode only with a securely supplied key. |
| Provider enforcement | Microsoft Foundry only, with no local or fallback extraction engine. |
| Startup validation | Invalid required Foundry configuration prevents startup. |
| EHIS transport | Require `SSL Mode=VerifyFull` in Production. |
| EHIS authorization | Verified entitlement mapping and approved non-superuser role. |
| Ledger protection | Persistent `Security__LedgerEncryptionKey` outside Development. |
| Read isolation | OP note searches run in read-only transactions. |
| Write isolation | Approved V2 exact-note procedure only; disabled by default. |
| Source integrity | Do not mutate the clinical source message; reject stale sources. |
| Idempotency | Identical saves return `AlreadySaved` and retain the existing timestamp. |
| Conflict protection | Reject conflicting saved extractions. |

## Repository structure

The following is a focused map of the paths referenced by this README, not an exhaustive source tree.

```text
.
|-- AIExtraction.slnx
|-- Start-Apollo.ps1
|-- README.md
|-- frontend/
|   `-- dist/
|       `-- cx-review-ui/
|           `-- browser/                # Generated Angular build output
`-- backend/
    |-- Apollo.Backend.csproj
    |-- contracts/
    |   `-- exports/
    |       |-- clinical-extraction.compact.v1.schema.json
    |       `-- clinical-extraction.export.v1.schema.json
    |-- db/
    |   |-- platform/
    |   |   `-- migrations/
    |   `-- hospital-proposals/
    |       |-- DEPLOY__ehis_exact_note_v2.sql
    |       |-- DBA__harden_l3_1080656_privileges.sql
    |       `-- STAGE21__configuration_DISABLED.example.json
    `-- tests/
        `-- Apollo.Backend.Tests.csproj
```

Platform migrations are located in [`backend/db/platform/migrations/`](backend/db/platform/migrations/) and cover versions `V0009`–`V0013`. Hospital proposal scripts are separate from platform migrations and must be handled through the approved DBA process.

## Configuration

Supply secrets through environment variables, .NET user-secrets (`Apollo-AIExtraction-Local`) in `Development`, or your approved deployment secret store. Never commit credentials. .NET user-secrets are intended for local development, not as a production secret vault.

### Microsoft Foundry settings

| Setting | Purpose |
| --- | --- |
| `Foundry__Endpoint` | HTTPS Azure resource endpoint, either the resource root or `/openai/v1/`. |
| `Foundry__DeploymentName` | Deployed Microsoft Foundry model name. |
| `Foundry__TargetModel` | Expected model family for validation and execution provenance. |
| `Foundry__AuthenticationMode` | `EntraId` (preferred) or `ApiKey`. |
| `Foundry__ApiKey` | Secret required only when using `ApiKey` mode. |

Invalid required Foundry configuration prevents startup in every environment.

### Database, EHIS and ledger settings

| Setting | Purpose |
| --- | --- |
| `ConnectionStrings__Postgres` | Application platform database (`cx_platform`). |
| `ConnectionStrings__HospitalReadOnly` | Hospital EHIS database connection; `SSL Mode=VerifyFull` is required in Production. Reused for writeback when `HospitalWriteBack` is omitted. |
| `ClinicalWorkspace__Ehis__ExpectedReadRole` | Approved least-privilege non-superuser EHIS PostgreSQL role, for example `l3_1080656`. Reused as the expected write role when `ExpectedWriteRole` is omitted. |
| `Security__LedgerEncryptionKey` | Persistent secret required outside Development. |

Optional writeback settings are named `HospitalWriteBack` (a separate hospital writeback connection) and `ExpectedWriteRole` (a separate approved write role). Refer to the [disabled configuration example](backend/db/hospital-proposals/STAGE21__configuration_DISABLED.example.json) for their exact configuration hierarchy and all required approval and verification settings.

### Environment behavior

| Policy | Development | Production |
| --- | --- | --- |
| Extraction provider | Microsoft Foundry only | Microsoft Foundry only |
| Required Foundry configuration | Valid or startup is blocked | Valid or startup is blocked |
| Default EHIS source | `EhisProcedure` | `EhisProcedure` |
| Hospital writeback default | Disabled | Disabled |
| EHIS least-privilege role and entitlement mapping | Required for EHIS access | Required for EHIS access |
| EHIS TLS | Use approved environment configuration | `SSL Mode=VerifyFull` required |
| Persistent ledger encryption key | Development exception to the outside-Development requirement | Required |
| Secret storage | Environment variables or local user-secrets | Approved deployment secret store or securely injected environment variables |
| Default JSON download | Compact JSON | Compact JSON |

### Local configuration example

Set the non-secret Foundry settings in the PowerShell session used to launch the application:

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:Foundry__Endpoint = "https://<azure-resource-endpoint>"
$env:Foundry__DeploymentName = "<deployment-name>"
$env:Foundry__TargetModel = "<expected-model-family>"
$env:Foundry__AuthenticationMode = "EntraId"
$env:ClinicalWorkspace__Ehis__ExpectedReadRole = "<approved-ehis-role>"
```

The placeholders must be replaced with approved environment-specific values. The local identity used for Entra ID authentication must have the required access to the configured Foundry deployment.

For local Development, configure the platform and hospital connection strings through user-secrets. The following commands contain placeholders only:

```powershell
dotnet user-secrets set "ConnectionStrings:Postgres" `
  "<platform-connection-string>" `
  --id Apollo-AIExtraction-Local

dotnet user-secrets set "ConnectionStrings:HospitalReadOnly" `
  "<hospital-connection-string>" `
  --id Apollo-AIExtraction-Local
```

If API key authentication is required, set `Foundry__AuthenticationMode` to `ApiKey` and securely provide `Foundry__ApiKey` (or the equivalent `Foundry:ApiKey` configuration value through user-secrets in Development). Do not place actual API keys or connection strings in committed scripts or shared command logs.

Configure the approved EHIS entitlement mapping separately. Do not enable writeback merely to make a local extraction or review workflow functional.

## Getting started

### Prerequisites

- .NET 10 SDK.
- Node.js version supported by Angular 21 and the repository's frontend configuration.
- npm and PowerShell.
- PostgreSQL platform database and the required platform migrations.
- Access to a configured Microsoft Foundry deployment.
- Approved hospital EHIS connectivity, role, and entitlement mapping for clinical workspace operations.

### 1. Configure the environment

Complete the required [configuration](#configuration), including valid Foundry settings, the platform connection string, and the approved EHIS configuration where applicable. Hospital writeback should remain disabled unless separately authorized.

### 2. Build and test the frontend

Run from the repository root:

```powershell
cd frontend
npm ci
npm run build
npm test -- --watch=false
cd ..
```

### 3. Restore, build and test the backend

Run from the repository root:

```powershell
dotnet restore AIExtraction.slnx --locked-mode
dotnet build AIExtraction.slnx --no-restore
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore
```

### 4. Prepare the platform database

Apply the required platform migrations (`V0009`–`V0013`) under [`backend/db/platform/migrations/`](backend/db/platform/migrations/) using the approved database migration process.

Do not apply the hospital proposal scripts as ordinary platform migrations. Those scripts require separate EHIS DBA review, deployment, and approval.

### 5. Run locally

From the repository root:

```powershell
.\Start-Apollo.ps1
```

Valid Microsoft Foundry configuration is mandatory even for local Development. There is no offline or local model extraction fallback.

## Testing

### Frontend tests

```powershell
# Run from the repository root
cd frontend
npm test -- --watch=false
cd ..
```

### Backend tests

After restoring dependencies:

```powershell
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore
```

### Database integration tests

Database integration tests require an explicitly approved disposable loopback PostgreSQL database named `cx_audit_test*`, an explicit role and no connection `Options` override. Before fixture mutations, the harness verifies the actual database, role and database comment `apollo-disposable-synthetic-test-only`. A DBA/test-environment owner must set that marker only on a disposable synthetic database. Database naming alone is insufficient authorization. Provide its connection through `TEST_POSTGRES_CONNECTION` and set `APOLLO_TEST_DATABASE_DISPOSABLE=1` only after confirming these prerequisites. Never mark an application or hospital database disposable.

```powershell
$env:TEST_POSTGRES_CONNECTION = "<disposable-test-database-connection>"
$env:APOLLO_TEST_DATABASE_DISPOSABLE = "1" # Only after the disposable target/role/marker are verified.
dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore
```

> [!CAUTION]
> Never run disposable integration tests against a production database or hospital clinical database. Use synthetic or appropriately de-identified clinical fixtures and approved test infrastructure.

### Playwright browser tests

Browser tests additionally require:

```powershell
$env:APOLLO_WORKSPACE_BROWSER = "1"
```

Keep the disposable integration-test database configuration in place. Follow the repository's browser-test setup for any further requirements.

### Recommended regression coverage

This checklist describes the intended verification scenarios, not a claim that every scenario is already implemented or passing in the test suite.

| Area | Expected verification |
| --- | --- |
| Foundry routing | Every extraction entry point uses the configured Foundry deployment. |
| Provider failures | No alternative extraction provider or local engine is used. |
| Startup validation | Invalid required Foundry configuration blocks startup in Development and Production. |
| EHIS access | Approved roles, entitlement mapping, and read-only OP searches are enforced. |
| Empty EHIS source | No selectable encounters; no `wards.opnotes` fallback or automatic copy. |
| Note selection | The selected note ID maps to `ehis.opemrnotes_nlp.id`. |
| Evidence | Source evidence spans follow the UTF-16 offset convention and pass validation. |
| Compact export | Source text and offset convention are stored once; `auditRef` links to provenance. |
| Audit export | Full execution metadata, tokens, attempts, and persisted snapshots are retained. |
| FHIR and CSV | Matching stable UUIDv5 entity IDs are preserved. |
| Disabled writeback | Hospital records remain unchanged. |
| V1 rejection | OP-wide V1 is rejected, including legacy single-row approval flags. |
| Exact-note isolation | Only the selected OP number and note ID are targeted. |
| New save | Full audit JSON and transaction timestamp persist and are verified. |
| Idempotency | Identical extraction returns `AlreadySaved` without changing the timestamp. |
| Source integrity | Stale sources are rejected and source messages remain unchanged. |
| Conflict protection | Existing conflicting extractions are rejected. |
| Other notes | Notes under the same OP number retain their own data and timestamps. |

## Deployment

### Build and publish workflow

```mermaid
flowchart LR
    REPO["Source repository"] --> FRONT["Frontend: npm ci"]
    FRONT --> BUILD_FE["Angular build"]
    BUILD_FE --> TEST_FE["Frontend tests"]
    REPO --> RESTORE["Backend: locked-mode dotnet restore"]
    RESTORE --> BUILD_BE["Backend build"]
    BUILD_BE --> TEST_BE["Backend tests"]
    TEST_FE --> PUBLISH["dotnet publish -c Release"]
    TEST_BE --> PUBLISH
    PUBLISH --> PACKAGE["Published backend and Angular assets in wwwroot"]
    PACKAGE --> DEPLOY["Configure hosting, database and secrets"]
    MIGRATIONS["Approved platform migrations"] --> DEPLOY
    DEPLOY --> VALIDATE{"Required Foundry<br/>configuration valid?"}
    VALIDATE -->|No| BLOCK["Startup blocked"]
    VALIDATE -->|Yes| RUN["Application running"]

    classDef success fill:#0F766E,stroke:#115E59,color:#fff
    classDef blocked fill:#B91C1C,stroke:#991B1B,color:#fff
    class RUN success
    class BLOCK blocked
```

### Publish commands

Build Angular **before** publishing the backend. Run from the repository root:

```powershell
# Frontend
cd frontend
npm ci
npm run build
cd ..

# Backend
dotnet restore AIExtraction.slnx --locked-mode
dotnet publish backend/Apollo.Backend.csproj -c Release --no-restore -o "<output-dir>"
```

The backend publish bundles:

```text
frontend/dist/cx-review-ui/browser
```

into the published application's:

```text
wwwroot
```

The result is a deployable ASP.NET Core application containing the built Angular frontend. Run the required tests before publishing or promoting a release. Supply all required deployment configuration and secrets through the approved deployment process.

### Logical deployment topology

```mermaid
flowchart LR
    BROWSER["Clinical user's browser"]

    subgraph APPLICATION["Apollo application deployment - logical view"]
        API["ASP.NET Core .NET 10 API"]
        UI["Angular 21 assets in wwwroot"]
        WORKER["Signed-note worker responsibility"]
        API --- UI
    end

    subgraph SERVICES["External services and data stores"]
        AI["Microsoft Foundry"]
        PG[("PostgreSQL: cx_platform")]
        EHIS[("Hospital EHIS PostgreSQL")]
        SECRET["Approved secret store / environment configuration"]
    end

    BROWSER -->|"HTTPS in approved deployment"| API
    API -->|"HTTPS / configured deployment"| AI
    WORKER -->|"Same configured Foundry provider"| AI
    API --> PG
    API -->|"Verified TLS in Production"| EHIS
    SECRET --> API
    SECRET --> WORKER

    classDef provider fill:#0078D4,stroke:#005A9E,color:#fff
    classDef database fill:#336791,stroke:#244B69,color:#fff
    class AI provider
    class PG,EHIS database
```

This is a deployment-neutral logical view. The specific hosting service, network topology, and whether the signed-note worker runs in-process or separately must follow the actual deployment configuration.

## Production readiness checklist

The following is a recommended release checklist. Unchecked items represent verification tasks, not completed approvals.

### Application and deployment

- [ ] Angular production build completed.
- [ ] Backend build, frontend tests, and backend tests passed.
- [ ] Required platform migrations applied to the intended platform database.
- [ ] Angular assets included in the published application's `wwwroot`.
- [ ] Required environment-specific settings provided through the approved deployment process.

### Microsoft Foundry

- [ ] HTTPS endpoint configured and verified.
- [ ] Deployment name and expected model family verified.
- [ ] Entra ID or API key authentication verified.
- [ ] All extraction entry points use the configured Foundry deployment.
- [ ] No local model or fallback extraction engine is configured or used.
- [ ] Invalid required Foundry configuration prevents startup.

### Database and security

- [ ] Secrets are stored outside source control.
- [ ] Persistent ledger encryption key configured outside Development.
- [ ] Production EHIS connection uses `SSL Mode=VerifyFull`.
- [ ] Approved non-superuser EHIS role and privileges verified.
- [ ] Verified entitlement mapping configured.
- [ ] EHIS OP searches execute in read-only transactions.
- [ ] Clinical data handling and access are approved for the environment.

### Hospital writeback - only when required

- [ ] Writeback remains disabled until approval and verification are complete.
- [ ] Exact-note V2 procedure deployed and `PUBLIC` execution rights removed.
- [ ] DBA privilege hardening applied and verified.
- [ ] Read mapping, DBA approval, and exact-note approval references recorded.
- [ ] Deployed procedure definition SHA-256 recorded.
- [ ] Effective read and write roles and connections verified.
- [ ] OP-wide V1 and legacy single-row approval flags cannot bypass V2 enforcement.
- [ ] Exactly one selected note is updated during a successful new save.
- [ ] Full audit JSON and `updateddate` are verified before and after commit.
- [ ] Identical repeated saves return `AlreadySaved` and preserve the timestamp.
- [ ] Stale source and conflicting extraction rejection verified.
- [ ] Other notes under the same OP number and source messages remain unchanged.
- [ ] Writeback explicitly enabled only following the required approvals.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Application fails during startup | Verify the required Foundry endpoint, deployment, expected target model, and authentication configuration. |
| Foundry authentication fails | Verify the Entra ID identity's access or the securely supplied API key, depending on the configured mode. |
| Foundry extraction fails | Investigate the configured deployment and extraction error. Do not introduce a local or alternate provider fallback. |
| No selectable encounters | Check existing `ehis.opemrnotes_nlp` records, role privileges, and verified entitlement mapping. An empty table is a valid no-results condition. |
| Incorrect note selected | Verify the selected OP number and `opNoteId` mapping to `ehis.opemrnotes_nlp.id`. |
| EHIS connection fails | Check connectivity, credentials, certificate trust, and the required Production TLS mode. |
| EHIS permission denied | Have the DBA review the approved role and entitlement configuration; do not grant broad DML to bypass restrictions. |
| Writeback unavailable | Confirm whether writeback is explicitly enabled and approved. It is disabled by default. |
| V2 configuration rejected | Verify the deployed exact-note procedure, approved role, recorded approvals, and definition SHA-256 against the disabled configuration example. |
| `AlreadySaved` returned | An identical extraction is already stored; `updateddate` remains unchanged. |
| Stale source rejected | Retrieve the current selected note and perform a new extraction before requesting a save. |
| Conflicting extraction rejected | Review the existing saved extraction through the approved hospital workflow. Do not bypass conflict protection. |
| Post-commit verification fails | Investigate the persisted note, extraction JSON, and timestamp before any retry. A committed transaction cannot be undone by rolling it back afterward. |
| Database integration tests fail or are unavailable | Verify `TEST_POSTGRES_CONNECTION` points to a disposable `cx_audit_test*` database. |
| Browser tests are not enabled | Verify `APOLLO_WORKSPACE_BROWSER=1` and the required test database configuration. |
| Angular frontend missing after publishing | Build Angular first and verify `frontend/dist/cx-review-ui/browser` was included in `wwwroot`. |

## Architectural invariants

Preserve the following rules across future changes:

1. Microsoft Foundry is the sole extraction provider for every environment and extraction entry point.
2. No local model or fallback extraction engine is permitted.
3. Invalid required Foundry configuration prevents startup.
4. EHIS workspace retrieval defaults to `EhisProcedure`, with read-only OP searches and approved access.
5. An empty EHIS source produces no selectable encounters; no fallback or automatic copy is allowed.
6. The selected `opNoteId` maps to the existing `ehis.opemrnotes_nlp.id`; unrelated encounter identifiers require explicit DBA mapping.
7. Clinical evidence uses validated source spans and the UTF-16 offset convention.
8. Compact JSON links to full execution provenance through `auditRef`.
9. FHIR R4 and CSV use the same validated extraction projection and matching stable UUIDv5 entity IDs.
10. Hospital writeback is disabled by default and requires explicit approval.
11. Only the approved exact-note V2 procedure is permitted; OP-wide V1 and legacy approval bypasses are rejected.
12. A new hospital save persists the full audit export to exactly one selected note and stamps `updateddate` using transaction `CURRENT_TIMESTAMP`.
13. Source note messages and other notes under the same OP number remain unchanged.
14. Identical repeated saves return `AlreadySaved` and preserve the existing timestamp.
15. Stale sources and existing conflicting extractions are rejected.
16. Hospital database access follows least-privilege requirements and verified entitlement mapping.
17. Credentials and encryption keys must never be committed to the repository.

## Clinical data governance

Apollo supports structured clinical extraction and evidence traceability. The presence of an extracted recommendation or an evidence span does not by itself establish that the recommendation is clinically correct or appropriate for patient care.

Deployment and use should follow the organization's approved clinical review, information security, data protection, and hospital access policies. In particular:

- Review clinical extraction output according to the applicable clinical governance workflow.
- Use only approved Foundry deployments and approved environments for clinical data processing.
- Treat source notes, exported clinical data, audit snapshots, and EHIS writeback payloads as sensitive clinical information.
- Do not include patient-identifiable information, actual credentials, or production connection strings in repository examples, test fixtures, or shared troubleshooting logs.
- Apply appropriate access, retention, and export controls under organizational policy.
- Do not bypass exact-note validation, entitlement checks, or DBA approvals to make hospital writeback succeed.

---

**Apollo Clinical Extraction Platform** | Microsoft Foundry only | Evidence-linked clinical extraction | Versioned exports | Approved exact-note EHIS writeback

## Remediation integration and release gates

The active frontend is `PortalShell` plus the single lazy `ClinicalWorkspace` route. The older workbench (`app.ts`), login, dashboard and editor are reference implementations retained with tests; they are not active routes. Supported NER/safety APIs remain available through Foundry. Historical V1 SQL is retained for audit and compatibility analysis, but V1 cannot authorize application writeback. No database scripts or privileges were changed by this remediation.

### Institutional authentication and clinical subjects

No institutional production identity/session or subject-mapping contract is currently approved. Production clinical rollout remains blocked. Foundry's Entra ID support does not identify the hospital's clinician identity provider.

Standard ASP.NET Core JWT middleware supports `Security__Authority` (trusted HTTPS OIDC issuer/metadata authority), `Security__Audience`, `Security__AuthenticationScheme` (default `Bearer`) and `Security__SubjectClaim` (default immutable `sub`). Signatures, issuer, audience and lifetime are validated before mapping. Missing issuer/audience fails secure startup. The browser currently expects its clinical portal to provide the approved session/token integration; it does not implement an institutional login callback or store bearer credentials itself.

`IClinicalSubjectResolver` is the server-side extension point. Its default protected-configuration adapter uses `Security:ClinicalSubjectMapping:ApprovalReference` and `Mappings[]` entries with `Issuer`, immutable `Subject`, `ClinicalSubjectId` (approved UUID), `Role` and `Active`. These values must come from the institution; no deployment mappings or approvals are shipped. Missing, duplicate, inactive or unapproved entries deny clinical access. Only Doctor, ClinicalReviewer and Administrator mapping roles qualify. Token-supplied internal mapping claims are removed, and mapped roles come from the server adapter. For a different approved session system, register its standard ASP.NET authentication handler and bridge only verified identities through this resolver and DoctorEmr policy; review the cookie/bearer scheme selector with that integration.

The resolved UUID is passed to the existing EHIS `apollo_clinical_access` entitlement checks. This does not assume new hospital columns or relationships. `ClinicalWorkspace:Ehis:AccessView` can no longer be empty or `none`; a missing view fails closed. The separate standalone `IClinicalDataAccess` adapter still defaults to deny until institutionally implemented. Development local sessions remain Development/loopback gated, and Production rejects local Development-issued cookies before any session database lookup; Production must never run with Development as a workaround.

Staging acceptance requires real approved issuer/key rotation and audience checks, session creation/expiry/logout, mapping revocation/ambiguity, current EHIS assignment and cross-patient/exact-note denials, extraction/export/audit isolation, and the actual browser portal flow. Synthetic JWT tests do not establish institutional approval.

### Ledger persistence and worker activation

Outside Development, `Security__LedgerEncryptionKey` must be persistent secret material shared by authorized replicas: at least 32 UTF-8 bytes with adequate randomness (generate cryptographically, do not use a memorable phrase). Startup rejects blank, invalid or obviously weak primary keys. The existing AES-GCM v1 payload and SHA-256 key derivation are unchanged. The first entry in a semicolon/comma-separated key ring encrypts; retained secondary entries decrypt historical payloads, including previously accepted shorter keys. Deploy the old key as secondary during an approved rotation, verify old/new records and backup restore, and retain it until all required ciphertext is no longer needed. Loss of keys is loss of recoverability; never log keys or rotate by replacing them with ephemeral process values. Development-only connection-string fallback remains for compatibility.

Signed-note processing is restored but defaults to `Emr:Messaging:WorkerEnabled=false`. Explicit activation requires supported `Mode` (`Simulated` only in Development, or `AzureServiceBus`). Outside Development it also requires `ProcessingApproved=true` and a real `ApprovalReference`. Existing namespace/queue/connection or managed credential settings remain applicable. Do not enable processing until platform migrations, broker RBAC, duplicate handling, retry/dead-letter ownership, durable recovery and shutdown are qualified. The hosted service publishes the durable outbox and consumes through the existing Foundry-only consumer; it does not enable hospital writeback. A disabled worker does not resolve the database/broker loop dependencies.

### Clinical state, PDFs and export references

Partial results display an explicit clinical review warning and reasons, including withheld fields; an empty category does not prove clinical absence. Validation failures cannot be presented as completed. Session invalidation clears clinical source/results, pending requests and cached encounters; response revisions prevent an earlier user/session from refilling state.

`PdfProcessing` defaults are 20 MiB upload, 100 pages, 65,536 extracted characters, 20 seconds, 2 concurrent parses and a 256 MiB managed heap ceiling per parser (MaxManagedHeapBytes, configurable from 64 MiB to 1 GiB). Configure only within the validated bounds. Parsing requires a 64-bit runtime and runs in an owned subprocess over pipes, with no clinical temporary file. The worker verifies that its managed heap ceiling took effect before opening the PDF. Deadline/cancellation terminates that process before releasing capacity. Scanned/image-only PDFs require OCR outside this text-only path. OS/container memory ceilings and representative compressed-PDF load tests remain deployment prerequisites; the managed heap ceiling does not cap native allocations or total process working set. See the official [.NET GC heap-limit settings](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector#heap-hard-limit).

Compact and full audit JSON retain their existing schema versions and exact byte-hash semantics. Compact exports expose `X-Apollo-Audit-Exported-At` and `X-Apollo-Audit-Sha256`. Retrieve its matching full audit using `format=audit-json` plus `auditExportedAt` and `auditSha256`; the workspace carries these values automatically after a compact download. The server reconstructs and verifies the exact full-audit bytes before responding. If underlying review/audit state has changed, it returns 409 `AUDIT_REFERENCE_UNAVAILABLE`; download a fresh compact reference. Immutable historical artifact retention is a separate operational/storage requirement, not supplied by this timestamp anchor.

Privacy screening now recognizes supported Unicode name labels and scripts before any cloud call. It is finite heuristic screening, not a guarantee of de-identification for every language or free-form identifier. Clinical governance and approved external-processing policy remain required.

### Qualification and production publication

The `release-qualification` CI job owns a fresh pgvector service bound to loopback, marks it disposable, runs mandatory database/browser suites, publishes Angular with the backend and starts that actual Production artifact over ephemeral HTTPS with synthetic settings. Trust authentication in that ephemeral CI service is not a deployment configuration. `scripts/Assert-ReleaseQualification.ps1` rejects failed tests and skipped mandatory suites. Optional live Foundry/Service Bus/evaluation runs require separate authorization; their skips cannot qualify the database or browser gates.

For local isolated artifact checks, build Angular first, publish to a fresh directory, set `APOLLO_PUBLISH_ROOT` to it, and run `PublishedArtifactSmokeTests`. The smoke test uses a pinned ephemeral certificate and synthetic settings, clears inherited service configuration, and checks local readiness denial without contacting institutional databases, identity or inference services. `appsettings.Development.json` is excluded from publish. Run `node frontend/e2e/remediation-workspace-e2e.mjs` for a real Chromium UI check using synthetic routes; this does not replace the PostgreSQL-backed browser suite.

Phase 2 corrected the administrative runner to apply V0009 through V0013 with one transaction owner per migration. Reapplication and the untouched V0001-V0013 sequence passed on disposable PostgreSQL 18.7. No production migration was executed. Do not deploy by running administrative CLI flags against production. Read-only rollout still requires the approved identity, EHIS mapping/TLS/least-privilege, platform schema, Foundry governance, key persistence and operational acceptance evidence. Writeback remains disabled; direct-DML mutation boundaries and the exact-note V2 procedure require DBA remediation and independent approval.

```mermaid
flowchart LR
    ID["Approved institutional identity"] --> MAP["Verified issuer + immutable subject mapping"]
    MAP --> EHIS["EHIS entitlement to exact note"]
    EHIS --> F["Foundry-only extraction"]
    F --> V["Validated clinical projection"]
    V --> UI["Review warnings and authorized export"]
    V --> OFF["Hospital writeback disabled"]
```

Current evidence, unresolved dependencies and separate release decisions are recorded in [the remediation reports](docs/production-remediation/08_FINAL_PRODUCTION_READINESS.md).


## Phase 2 text-release qualification

Current release recommendation: **NO-GO**. The independent database release test proves that the shipped shared-role grants can directly update an unassigned synthetic EHIS note without the application or V2 routine. That failed assertion remains in the suite and the CI gate rejects it. Hospital SQL and privileges were not changed; institution-approved DBA remediation is required.

The final text-scope suite reports 450 tests: 432 passed, 1 failed, 17 skipped in both Debug and Release. All nine real PostgreSQL-backed Chromium scenarios pass, using synthetic authenticated principals and Foundry responses. Actual Foundry API-key and Entra authentication each passed one synthetic text inference, durable SQL persistence and replay with no second request. PostgreSQL backup/restore, fresh application-process ledger recovery and owned-server immediate-stop recovery also passed. These results do not establish institutional clinician authentication, production key custody, broker durability or clinical approval.

Phase 2 excludes PDF qualification and preserves its existing code/endpoints. Its explicit test filter is `FullyQualifiedName!~Pdf&DisplayName!~pdf: True&DisplayName!~isPdf: True`; the 12 excluded cases are outside this release scope, not infrastructure skips. The CI qualification service now targets PostgreSQL 18 with matching backup clients. Remote Linux CI and container persistence have not been executed locally.

Production readiness now checks approved subject-mapping configuration, required durable-store catalogs/migration versions and approved EHIS metadata without reading patient rows or sending inference. It fails closed for missing prerequisites. Same-database checks outside Development ignore credential/role differences and normalize loopback aliases; Development retains its existing explicit shared-clone compatibility. Real institutional host/proxy separation and approvals still require staging evidence.

See the [Phase 2 readiness audit](docs/production-qualification/01_PRODUCTION_READINESS_AUDIT.md), [per-test evidence](docs/production-qualification/PER_TEST_EVIDENCE.csv) and [release blockers](docs/production-qualification/06_REMAINING_BLOCKERS_AND_RELEASE_GATE.md). The separately copied and hash-checked candidate archive is a review artifact; it is not production-approved or deployed. Hospital writeback and automatic worker activation remain disabled.

## Phase 3 database security qualification

APOLLO-P0-002 is resolved in the disposable deployment contract. Its original assertion is unchanged. New V0014 installs a protected authenticated-database-principal binding, forced row-level policies, a constrained/pinned V2 definer and a trigger that rejects direct runtime output mutations. Runtime connections in these fixtures authenticate as actual constrained LOGIN roles; they no longer reuse an administrative login with a role option. Existing V0001-V0013 and hospital SQL proposals remain unchanged historical artifacts.

V0014 explicitly refuses unmarked, non-test or non-loopback targets. It is not an institution-approved hospital migration and is never run by application startup or the platform migration CLI. The old invoker-only deployment/hardening proposals do not satisfy the new authorization contract and must not be promoted as a Phase 3 deployment. Production source access requires the approved migration/guard fingerprints and controlled routine owner; missing prerequisites deny access.

Final Debug and Release text-scope suites each report 465 cases: 448 passed, zero failed, 17 optional skips. All 15 new adversarial SQL cases and all nine PostgreSQL-backed Chromium scenarios pass. Angular remains 104/104. Fresh migration/reapplication, encrypted ledger recovery and restart preservation of the database authorization boundary pass locally. Phase 3 makes no additional paid Foundry request and does not contact an institutional database or broker.

The current connection configuration does not implement an institutional multi-clinician database credential/delegation service. Distinct approved database-principal bindings and separate pools, actual institutional authentication, production key custody, broker durability, deployment privileges and clinical acceptance remain mandatory release dependencies. **Production stays NO-GO**, with writeback and worker defaults disabled. The guard defaults to Production promotion and rejects unresolved external gates; `LocalQualification` explicitly reports local evidence only.

See the [Phase 3 executive summary](docs/production-phase3/00_PHASE3_EXECUTIVE_SUMMARY.md), [database design](docs/production-phase3/03_DATABASE_AUTHORIZATION_DESIGN.md), [complete results](docs/production-phase3/08_COMPLETE_REGRESSION_RESULTS.md) and [remaining gates](docs/production-phase3/10_REMAINING_BLOCKERS_AND_RELEASE_GATE.md). All prior reports/raw evidence and PDF implementations/endpoints remain preserved.
