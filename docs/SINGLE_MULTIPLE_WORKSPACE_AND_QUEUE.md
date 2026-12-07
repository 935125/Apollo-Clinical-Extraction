# Apollo Clinical Extraction — Single / Multiple Note Workspace & Incoming Queue

## Frontend Routes

| Route | Component | Purpose |
|---|---|---|
| `/` (and `/single-note`) | `ClinicalWorkspace` | Existing Single Note workspace (masked UHID, OP search, read-only recommendations, Extract Note, 5 clinical categories, exports, validation, hospital write-back receipts) with a right-aligned **Single \| Multiple** header toggle. Accepts optional `?opNumber=<op>&opNoteId=<id>&from=multiple` to open an exact note from Multiple Notes mode without raw UHID in the URL. |
| `/multiple-notes` | `IncomingRecommendations` | Live database-backed incoming clinical recommendations queue with the same right-aligned **Single \| Multiple** header toggle, real DB status indicator, `Last 1 hour` / `Last 5 hours` / `Last 24 hours` / `Custom range` filtering, parameterized search, server-side pagination, Refresh, and exact-identity **Open** action. |
| `/**` | Redirect to `/` | Prevents dead routes. |

## Backend API Endpoints

All routes are mapped under `/api/v1/emr/clinical-workspace` and enforce existing `DoctorEmr` authentication/authorization and `ClinicalDataAccessBoundary`. Queue endpoints are **strictly read-only**: they never invoke Microsoft Foundry and never invoke any hospital write procedure.

### `GET /api/v1/emr/clinical-workspace/incoming-recommendations` (alias: `/api/v1/emr/clinical-workspace/queue`)

- **Query parameters:**
  - `windowHours` (optional integer, default `1`, bounded by `MaxRangeDays * 24`): backend computes `toUtc = nowUtc` and `fromUtc = toUtc - windowHours` in UTC.
  - `from` / `to` (optional ISO-8601 / RFC 3339 timestamps with offset or `Z`): custom UTC-normalized time window (`from <= to`, span `<= MaxRangeDays`).
  - `search` (optional string, max `128` chars): parameterized backend search over authorized fields (`uhid`, `opnumber`, `opnote_id`, message text) with escaped `%`, `_`, and `\` wildcards.
  - `page` (default `1`, max `10000`) & `pageSize` (default `25`, max `100`), or `limit` (1–100) & `offset` (0–100000).
- **Caller subject:** Derived exclusively from authenticated `EmrAuth.Doctor(http.User)`. Client-supplied subject parameters are ignored.
- **Timestamp filtering:** Uses database creation/receipt timestamp (`createddate` on EHIS `opemrnotes_nlp`, never `updateddate`).
- **Response fields:** `items` (`identity { sourceSystem, opNumber, opNoteId }`, `maskedUhid`, `opNumber`, `encounterId`, `notePreview`, `receivedAtUtc`), `page`, `pageSize`, `limit`, `offset`, `totalCount`, `totalPages`, `windowHours`, `fromUtc`, `toUtc`, `retrievedAtUtc`, `sourceSystem`, `databaseStatus`.
- **Error codes:**
  - `400 INVALID_TIME_RANGE` / `TIME_RANGE_TOO_LARGE` / `INVALID_SEARCH_TERM` / `INVALID_PAGINATION` / `INVALID_PAGE_SIZE`
  - `401` (unauthenticated)
  - `503 INCOMING_QUEUE_NOT_CONFIGURED` (`"The approved incoming-recommendations query is not configured."`)
  - `503 DATABASE_UNAVAILABLE` (`"Unable to retrieve recommendations. Please refresh or contact support."`)

### `GET /api/v1/emr/clinical-workspace/source-health`

- Performs a read-only catalog/connectivity probe without querying patient rows, calling Foundry, or writing data.
- Returns `{ status: "Connected" | "ConfigurationRequired" | "Unavailable", sourceKind, queueConfigured, checkedAtUtc, detail }`.

## Configuration Keys (Disabled by Default)

Default `backend/appsettings.json` preserves `ClinicalWorkspace:SourceKind = "EhisProcedure"` and keeps all approval and write-back flags disabled (`false`):

```json
"ClinicalWorkspace": {
  "SourceKind": "EhisProcedure",
  "Ehis": {
    "Schema": "ehis",
    "AccessView": "apollo_clinical_access",
    "MappingApproved": false,
    "ProcedureReadOnlyApproved": false,
    "ApprovalReference": "",
    "ExpectedReadRole": "",
    "ListProcedure": "",
    "ListProcedureApproved": false,
    "ListProcedureApprovalReference": "",
    "ListProcedureSha256": ""
  },
  "IncomingQueue": {
    "MaxPageSize": 100,
    "DefaultPageSize": 25,
    "MaxRangeDays": 31
  }
}
```

### DBA-Review SQL Proposal (Not Auto-Deployed)

- Proposal file: `backend/db/hospital-proposals/PROPOSED__ehis_sp_list_opemrnotes_nlp_REVIEW_ONLY.sql`
- Example disabled configuration: `backend/db/hospital-proposals/STAGE23__incoming_queue_configuration_DISABLED.example.json`
- Key review items before hospital deployment:
  1. Confirm `ehis.opemrnotes_nlp.createddate` column type and timezone convention (`timestamptz` vs UTC `timestamp` vs `Asia/Kolkata` local timestamp).
  2. Confirm `ehis.apollo_clinical_access` schema and deduplicated entitlement join (`GROUP BY opnumber, opnote_id`).
  3. Confirm composite index `idx_opemrnotes_nlp_createddate_id (createddate DESC, id DESC)` and inspect `EXPLAIN (ANALYZE, BUFFERS)`.
  4. Execute `REVOKE ALL ... FROM PUBLIC` and `GRANT EXECUTE` solely to the approved low-privilege read role.
  5. Record the deployed routine's `pg_get_functiondef` SHA-256 into `ClinicalWorkspace:Ehis:ListProcedureSha256` and set `ListProcedureApproved = true` only after written DBA sign-off.
