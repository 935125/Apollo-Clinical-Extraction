# Database and EHIS audit

**Database integrity qualification is incomplete; writeback must remain disabled.** No PostgreSQL, EHIS or hospital metadata connection was opened. TEST_POSTGRES_CONNECTION was absent. No migration, seed, procedure deployment, privilege change, writeback, truncate or drop was run. Findings below are source analysis unless report 07 explicitly records an executed test.

## Actual storage architecture

The primary application repository stores extraction_runs, extracted_medications, extracted_investigations, oov_quarantine_items, entity_review_audit, inference_execution_ledger, clinical_export_audit and EMR tables in the current schema, normally public. V0001 also defines an older cx/terminology/audit schema model; the current SqlExtractionRepository is not an implementation of all those older tables or the corresponding OpenAPI design contracts.

EmrStore uses ConnectionStrings:Emr or falls back to Postgres. EHIS uses HospitalReadOnly. HospitalWriteBack falls back to HospitalReadOnly; ExpectedWriteRole falls back to ExpectedReadRole. Both fallbacks are implemented explicitly in ClinicalExtractionWriteBack.cs:51–61; they are not authorization exemptions. The effective hospital read and write roles must still be non-superuser/non-BYPASSRLS and match configuration.

Npgsql connections/transactions/readers are generally disposed with await using. Commands bind clinical values as parameters. Dynamic schema/view identifiers pass a strict lowercase identifier allowlist; generated cursor/schema/role names are internal. Native ID/timestamp casts are restricted to validated catalog types. No confirmed user-controlled SQL concatenation defect was found in the reviewed execution paths.

PostgresConnectionPolicy requires verified TLS on remote hosts and disables parameter/detail logging, caps pools at 64, and caps normal timeouts. Development can explicitly opt down hospital TLS to Require; Production cannot use that opt-down. Loopback remains exempt. Per-connection-string pools and differing Options values must be included in capacity/identity planning.

## Migration coverage and risks

| Version | Implementation reviewed | Assessment / execution |
|---|---|---|
| V0001 | Older cx/terminology/audit domain, roles, constraints, audit partition helper | Not the active repository schema; no fresh execution or partition-maintenance rehearsal |
| V0002 | Active parent/medication/investigation persistence; pgvector extension and FKs | Source reviewed; admin extension/ownership prerequisites unverified |
| V0003 | OOV quarantine persistence | Source reviewed; no integration execution |
| V0004 | 64-dimensional vector index, safety alerts, active-learning table | Source reviewed; HNSW/build cost not measured |
| V0005 | Text/PDF source/persistence fields | Source reviewed |
| V0006 | Provider provenance JSON | Source reviewed |
| V0007 | cx_runtime creation and active-schema grants | Explicit public schema assumptions; no actual runtime privilege attestation |
| V0008 | Append-only entity-review audit, version index and grants | Real concurrency/rollback tests exist but skipped |
| V0009 | EMR users, assignments, immutable versions/attachments/security events, outbox and links | Trigger/grant model reviewed; requires preceding active extraction schema |
| V0010 | Recovery columns, migration ledger, inference execution ledger/indexes/role grants | SQL owns BEGIN/COMMIT; conflicts with CLI transaction ownership (P1-006) |
| V0011 | Recommendation bundles and coverage JSON; version record | Additive, null-versus-empty semantics documented |
| V0012 | Immutable-export snapshot column; export-audit table and append-only runtime grants | Original format constraint excludes compact-json/audit-json |
| V0013 | Replaces export-audit format constraint; version record | Required for all advertised downloads; CLI omits it (P1-005) |

No destructive DROP TABLE/data rewrite was identified in these platform upgrade scripts; V0013 does drop/recreate a constraint and can lock the audit table. That does not establish safe execution time or upgrade compatibility. No supported starting-version matrix, database dump, fresh restore or failed-upgrade rehearsal was provided.

The CLI embeds only V0009–V0013, and actually executes only through V0012. It assumes an existing baseline. Running it is not a complete fresh database bootstrap. V0010's inner COMMIT can break the runner's claimed outer atomicity. Recovery must be rehearsed before treating the CLI as a supported production migration command. Docker entrypoint scripts run on first database initialization only; they are not an upgrade runner.

SqlExtractionRepository.SchemaDdl is a separate test/AutoMigrate schema implementation, not the ordered release migration history. Production configuration disables AutoMigrate, correctly preventing normal automatic DDL. Tests that use SchemaDdl do not prove the actual fresh/upgrade migration sequence.

The required-column preflight counts 17 columns, without a complete type/constraint/version/ledger/export/EMR check, then caches success. P2-005 explains why readiness can overstate capability. Index plans, connection-pool saturation, storage growth, lock contention, large JSONB behavior, vacuum/retention and backup recovery remain unmeasured.

## Persistence, ledger and audit

SaveExtractionAsync inserts a new parent and child/quarantine rows in one transaction; no parent UPSERT overwriting an existing extraction is used. Export snapshots are stored with the extraction. GetPersistedExportAsync uses RepeatableRead and preserves original snapshot/storage JSON, including unknown persisted fields. Reviews are audit facts rather than instructions to silently rewrite the original extraction.

The inference ledger uses deterministic execution identity, an advisory transaction lock, row locking, lease-owner fencing, encrypted staged payloads, explicit unknown-outcome/manual-reconciliation states and bounded logical provider calls. This is a substantial recovery design, but its real concurrency/restart behavior was not executed. P1-002 permits ephemeral encryption if the configured key is blank. Runtime ledger rows remain mutable by the runtime role as needed for state transitions; this is not an independently tamper-proof audit ledger.

Entity-review version allocation locks the parent before MAX+1, with a unique version index, reducing first-review races. Export audit grants are append-only for the named runtime role. Owners, inherited roles, backups and admin access can still change records; organizational audit integrity cannot be inferred from these grants alone.

## EHIS read boundary

EhisRecommendationSource opens RepeatableRead and explicitly SET TRANSACTION READ ONLY before metadata/clinical reads. It checks the configured role, superuser/BYPASSRLS, excessive source DML, required table columns/types, and a valid unique ID index. Note loading verifies a single expected cursor shape, exact OP/ID, no duplicate cursor identities, actual table message/timestamp equality and a store fingerprint. The selected opNoteId is the existing EHIS row id; it is not derived from an external encounter identifier. Empty results do not manufacture a selectable note.

Both JSON settings files default SourceKind to EhisProcedure. An explicitly configured Wards adapter remains in the DI switch; no automatic fallback from EHIS to wards.opnotes or automatic EHIS record copying was found. The Wards path needs its own reviewed entitlement mapping and is not a substitute for an empty EHIS result.

P0-001 invalidates the mandatory authorization guarantee when AccessView is empty/none. OP lookup then uses the shared procedure without subject binding, and Load skips entitlement checks. P2-006 invalidates the strict platform/hospital database isolation guard when only the role changes. P1-003 is the executed failure in text-column JSON-envelope interpretation. Table shapes and connection credential equality cannot independently certify the hospital source identity.

## Exact-note V2 requirement traceability

Statuses below distinguish implemented checks from demonstrated database outcomes. Every database row-isolation/concurrency/transaction result remains **not executed** in this audit.

| # | Requirement | Source evidence | Assessment |
|---|---|---|---|
| 1 | Disabled by default everywhere | appsettings.json:21–29; disabled Stage21 example | Implemented default false; operator overrides unverified |
| 2 | Explicit activation approval | ClinicalExtractionWriteBack.cs:65–79 | Nonblank references/flags required; actual approvals not supplied |
| 3 | Only approved V2 | ClinicalExtractionWriteBack.cs:67–79; writer:33–35 | Exact routine name required; configured schema separately validated |
| 4 | Reject OP-wide V1 | Capabilities and writer | Implemented; no automatic V1 fallback |
| 5 | Legacy flags cannot enable V1 | Eligibility expression excludes V1 entirely | Implemented; offline capability tests pass |
| 6 | Exact OP + existing note ID | Save:202–208; procedure:92–95, 117–126 | Row uniqueness and row-count checks; integration skipped |
| 7 | Full audit schema | Save:132–138; procedure:82–88 | Canonical schema validation before write; compact JSON not substituted |
| 8 | Source message unchanged | Procedure UPDATE sets output/timestamp only; Save readback checks text | Implemented application/procedure path; role source-mutation checks exist |
| 9 | Sibling notes unchanged | WHERE id AND opnumber; unique id | Tests exist; no executed proof; direct-DML bypass remains |
| 10 | Stale source rejected | Save:210–223; procedure:109–110 | Message and observed updateddate checked after lock |
| 11 | Conflicts preserved | Save:225–229; procedure:114–115 | Controlled path refuses existing different JSON; P0-002 bypasses DB guarantee |
| 12 | Identical => AlreadySaved | Save:225–235; procedure:112–113 | Application ignores only generated exportedAt for equality then sends existing document |
| 13 | Repeat preserves timestamp | AlreadySaved branch performs no UPDATE | Real timestamp/idempotency tests skipped |
| 14 | New save CURRENT_TIMESTAMP | Save:173–187; procedure:117–119 | Type/precision-aware expected transaction timestamp |
| 15 | Verify JSON/timestamp precommit | Save:237–239 | Mismatch returns before commit; disposal rolls back active transaction |
| 16 | Verify JSON/timestamp postcommit | Save:240–245 | Implemented; postcommit visibility/mutation races require rehearsal |
| 17 | Precommit failure prevents commit | Early return before CommitAsync | Fault-injection tests exist; skipped |
| 18 | Postcommit failure not called rollback | Save returns SaveConflict with committed=true | Correctly distinguishes already committed outcome |
| 19 | Installed SHA-256 | writer:38–63 | Definition fingerprint checked before CALL, including schema/signature |
| 20 | DBA + exact-note references | Capabilities:70–79 | Presence enforced; governance evidence external |
| 21 | Read/write roles | source:154–160; Save:164–197 | Exact current_user and source-column boundaries; residual memberships need DBA review |
| 22 | No PUBLIC V2 execution | writer ACL inspection:40–46; deployment:132 | Implemented check; actual ACL unverified |
| 23 | App cannot bypass controlled writer | Direct output UPDATE grants; no enforcement trigger/RLS shipped | **Failed by source: P0-002** |
| 24 | Honest committed/rejected/uncertain response | Save:240–254; receipt committed nullable | Correct response model; cancellation/response loss cannot recover durable receipt (P2-008) |

A cancellation during or after commit propagates to a disconnected client; this is not evidence of rollback. Network errors before commit initiation differ from errors after commit initiation; the implementation sets committed=null immediately before CommitAsync and true only after return. Operators must reconcile uncertain outcomes without assuming either success or rollback.

## Privilege scripts and concurrency

The proposed role is limited to SELECT on six approved columns and UPDATE on two output columns, plus access-view SELECT and read/V2 EXECUTE. The source/writer reject excessive source-column updates, INSERT/DELETE/TRUNCATE and superuser/BYPASSRLS. These checks do not replace full membership/ownership/SET ROLE auditing.

P2-001: table revocation does not remove separately granted column privileges, direct V1 grants or inherited capability; postvalidation occurs after COMMIT and does not atomically enforce all expected privileges. P2-002: hardening/rollback assume integer/timestamp while deployment uses %TYPE and runtime supports more types. The rollback script removes a routine, not committed clinical output; disabling app writeback and restoring data are different operations.

The controlled save path locks the exact note before source/conflict checks and rechecks entitlement after acquiring the lock; the procedure repeats the row lock and checks. This should serialize normal concurrent writes to the same note, but no simultaneous-save, source-drift, revocation, commit-loss, trigger-side-effect or timestamp-precision test was executed. Additional hospital triggers, RLS, rules, schema ownership and deployed procedure definitions remain unknown.

## Required disposable-database qualification

Use a separately approved disposable database named cx_audit_test*. Before **any** CREATE/ALTER/GRANT/INSERT/UPDATE/TRUNCATE/DROP, query actual current_database(), server identity and current_user and attest the target. The existing fixture checks the configured database prefix before creating a random schema; a DBA should also verify actual server identity, especially with aliases/proxies. Never point TEST_POSTGRES_CONNECTION at the application or hospital database.

Execute full fresh/upgrade migrations, the actual CLI, role/preexisting-grant tests, exact-note isolation/conflict/staleness/idempotency/timestamp/concurrency cases, malformed procedure/hash/PUBLIC/overload rejection, precommit rollback and postcommit uncertainty, response-loss reconciliation, backup restore and failed-deployment recovery. Then have the hospital DBA separately attest deployed read procedure, entitlement view, V2 fingerprint, effective roles and source-store separation before any activation.

Primary references: [PostgreSQL privilege semantics](https://www.postgresql.org/docs/18/ddl-priv.html), [official PostgreSQL container layout](https://github.com/docker-library/docs/blob/master/postgres/README.md), and [pgvector image base](https://github.com/pgvector/pgvector/blob/master/Dockerfile). These support interpretation; they are not hospital verification.

