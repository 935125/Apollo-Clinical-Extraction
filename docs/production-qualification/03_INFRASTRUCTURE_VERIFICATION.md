# Genuine infrastructure verification

7 December 2026. Classification is scoped to the tested layer: **VERIFIED** means actual infrastructure passed, **SYNTHETICALLY VERIFIED** means isolated adapters/test inputs passed, **NOT VERIFIED** means unavailable/not executed, and **FAILED** means an executed control failed. Synthetic data does not turn a real PostgreSQL/browser/service execution into a mocked infrastructure claim; synthetic identity/provider dependencies remain explicit.

## PostgreSQL and EHIS

A new PostgreSQL 18.7/pgvector cluster was initialized under the Phase 2 temporary evidence root and bound only to `127.0.0.1` on a dynamically selected port. The actual server data directory was checked before creating databases. The dedicated `cx_audit_test_phase2` database has the disposable marker and explicit admin/runtime test roles. Local trust authentication is confined to this synthetic loopback cluster; it does not qualify Production database authentication or TLS.

| Boundary | Result | Evidence / limitation |
|---|---|---|
| Connectivity, actual database/role identity and fixture safety | VERIFIED | Server/catalog queries, explicit disposable marker and existing safety tests; no configured hospital connection used |
| Plain-text/JSONB retrieval, source bytes/hash/version and exact note | VERIFIED on contract clones | Existing real SQL cases passed; original clinical text/raw messages preserved |
| Subject/patient/OP isolation, missing/revoked entitlement | VERIFIED at tested SQL/API layers | Existing assignment/view and cross-subject tests passed; institutional lifecycle/active-column contract is unavailable and no columns were invented |
| V2 signatures/types, selected-row update, conflict/stale source, rollback, timestamps/concurrency | VERIFIED on shipped synthetic contract clones | Existing exact-note suites pass with real PostgreSQL; actual institutional deployed routine/hash/grants are NOT VERIFIED |
| Direct-DML authorization independent of application | FAILED | Required probe updates one unassigned synthetic row; APOLLO-P0-002 remains a critical release blocker |
| V0001-V0013 bootstrap | VERIFIED | All 13 untouched scripts exit 0 on a separate empty disposable database |
| Administrative migration/reapply | VERIFIED | Fixed runner applies through V0013 without nested transactions; existing rows/constraints supported by SQL regression cases |
| Owned PostgreSQL crash/restart | VERIFIED | Immediate stop, WAL recovery and unchanged committed application-migration hash/count; cluster stopped after verification |
| Institutional EHIS connectivity, privileges and approvals | NOT VERIFIED | Explicit institutional approval/contract absent; no institutional records or metadata endpoint contacted |

The final mandatory disposable SQL subset has 88 cases: 87 passed and the independent direct-DML control failed. Nine additional real PostgreSQL-backed browser cases passed. Optional institutional metadata and retained external-fixture setup remain separately skipped. This proves clone behavior, not deployment approval.

## Foundry live authentication and text extraction

The newly authorized probes use the actual configured service through the unchanged Foundry adapter/workflow, strict privacy/clinical/schema validation, real disposable PostgreSQL and durable execution ledger. They set zero retries/repairs and a hard one-request limit per authentication mode. Replaying the same persisted execution makes no additional HTTP request. No raw credentials or patient identifiers were recorded.

| Authentication | Provider/deployment/model | HTTP status | Request ID | HTTP header latency | Requests |
|---|---|---:|---|---:|---:|
| API key | MicrosoftFoundry / gpt-6.1-sol / gpt-6.1-sol-2026-09-29 | 200 | b35e98d1-16c3-4bc8-b784-3d1fb6aae8f7 | 4,235.37 ms | 1 |
| Entra | MicrosoftFoundry / gpt-6.1-sol / gpt-6.1-sol-2026-09-29 | 200 | bd6124b1-52f8-493c-8117-05228db22d4c | 4,748.82 ms | 1 |

Both returned accepted medication/investigation projections, saved them to PostgreSQL and replayed without another request. Classification: **VERIFIED for these live service/authentication/text-persistence paths**. Entra used the available existing Azure CLI identity; it does not identify the hospital clinician IdP or prove the intended deployment service identity. Token refresh across expiry, actual service throttling/outage injection and independent clinical accuracy were not forced with extra paid calls. Their isolated transport/validation tests remain SYNTHETICALLY VERIFIED.

See `LIVE_FOUNDRY_RECEIPTS.json`. Only two live inference requests were made. Broad regression leaves the opt-in live case skipped to prevent repetition; both separately retained live runs passed.

## Worker and ledger durability

Real SQL tests verified durable outbox insertion/claims, idempotent processing, concurrent delivery, persisted completion and recovery from staged response after a persistence failure, with test Foundry/broker adapters. Some legacy crash/clock checks use in-memory components; those are not promoted to genuine crash/broker evidence.

A new real ledger test stages an AES-GCM v1 payload, performs native pg_dump/pg_restore to a fresh disposable database, checks identical ciphertext, rejects the wrong key and opens it with a retained secondary key in a fresh application process. A second ledger instance is blocked by the acquired lease. No new inference occurs. Classification: VERIFIED for this actual SQL/backup/process boundary using explicit synthetic keys.

Complete Azure Service Bus send/receive/settlement/dead-letter/startup/shutdown durability remains **NOT VERIFIED**. The configured queue is not a dedicated `apollo-audit-*` test queue and no approved disposable broker contract was supplied. No real queue was created, consumed or changed. Production key loading/custody, secret-manager configuration, approved historical records and multi-host replicas remain NOT VERIFIED despite successful synthetic-key recovery.
