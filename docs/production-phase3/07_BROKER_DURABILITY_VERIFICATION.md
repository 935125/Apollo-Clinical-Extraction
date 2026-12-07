# Broker durability verification

7 December 2026. Real Azure Service Bus lifecycle qualification is **BLOCKED**: there is no approved dedicated disposable test queue/permission contract. No queue was provisioned, consumed or changed, and Phase 3 made no paid Foundry calls.

## What was reviewed and executed

[EmrMessaging](../../backend/Emr/EmrMessaging.cs) publishes durable claimed outbox events and records acknowledgement/backoff in SQL. Consumer completion follows validated persistence and durable linkage; duplicates use event IDs/advisory locks/processed-message records. Permanent failures dead-letter, transient failures retry, and immutable note-version/hash references are validated. Processor shutdown has a bounded cancellation path. [SignedNoteProcessing](../../backend/Emr/SignedNoteProcessing.cs) retains disabled-by-default processing and rejects Production simulation/unapproved activation.

| Boundary | Actual local evidence | Status / limit |
|---|---|---|
| SQL outbox insertion, claims/leases, retries and immutable source version | Existing Stage9/Stage16 and EMR PostgreSQL cases in final TRXs | PASS for actual PostgreSQL; broker/provider doubles where exercised |
| Concurrent/duplicate consumer processing and durable completion | Existing PostgreSQL idempotency, recovery and persistence-failure cases | PASS for SQL; not broker settlement/lock-expiry proof |
| Worker publication, transient retry, recovery and shutdown | `RemediationWorkerTests.HostedWorkerPublishesRetriesRecoversAndStopsWithoutExternalServices` | PASS, simulated broker/outbox/consumer |
| Duplicate simulated delivery | `RemediationWorkerTests.DuplicateSimulatedDeliveriesHaveOnePendingItem` | PASS, in-memory simulation |
| Disabled worker and Production activation guard | `RemediationWorkerTests.DisabledWorkerDoesNotResolveDatabaseOrBrokerAndProductionRequiresApproval` | PASS, isolated configuration/host test |
| Encrypted staged response restored to a new DB and fresh app process | `Phase2LedgerRecoveryTests` plus native receipt | PASS for real SQL/process; no new inference; no real broker |
| Owned PostgreSQL immediate-stop/restart with committed authorization state | `raw/postgres-restart-receipt.json` | PASS for one local server; not a worker/broker crash experiment |
| Actual Service Bus send/receive, message lock/renewal/expiration, settlement, dead-letter, unavailable broker and worker restart | `Stage9RealServiceBusSmokeTests` remains explicitly skipped | BLOCKED/NOT VERIFIED; no approved disposable queue supplied |

See [complete results](08_COMPLETE_REGRESSION_RESULTS.md), [exact per-test records](PER_TEST_EVIDENCE.csv), and [final Release TRX](raw/qualification-release.trx). Synthetic broker tests have not been relabeled as genuine Service Bus evidence. The existing opt-in broker smoke test is also not, by itself, a complete fault-lifecycle acceptance plan.

## Required approved integration exercise

Operations must supply an isolated `apollo-audit-*` queue/namespace, approved sender/receiver/dead-letter identities and test ownership. Use synthetic immutable note references; keep inference stubbed or explicitly budget-authorized separately. Exercise publication acknowledgement loss, duplicate redelivery, persistence failure before settlement, worker termination/restart, message-lock expiration/renewal loss, retry/backoff, poison schemas, dead-letter inspection, broker outage and concurrent replicas. Verify durable SQL completion before settlement, preserved source/version hashes, no blind replay after unknown paid-call outcomes and recovery without duplicate clinical persistence.

Record actual broker message IDs, delivery counts, settlement outcomes, SQL lifecycle/lease states and restart logs. Only the release authority may accept that evidence. Worker activation and hospital writeback remain false in the packaged defaults; local simulation does not satisfy this mandatory Production gate.
