# APOLLO STAGE 16 — INFERENCE IDEMPOTENCY, DURABLE STAGING & RETRY SAFETY

## 1. Distributed Systems Problem Statement

In an asynchronous Azure Service Bus architecture (`at-least-once` message delivery), setting `FoundryOptions.MaxRetries = 0` and `MaxEvidenceRepairRetries = 0` inside HTTP/workflow configuration **does not by itself guarantee single-call paid inference**. Four failure vectors can still multiply billable Microsoft Foundry requests:
1. **Database schema drift or transient DB outage *after* Foundry returns HTTP 200:** Previously, `v41` succeeded at Foundry, failed `SqlExtractionRepository.SaveExtractionAsync` (`42703`), abandoned the Service Bus message, and triggered **4 consecutive paid Foundry calls** across redeliveries.
2. **Duplicate Service Bus delivery / competing consumers** processing the same `(eventId, noteId, noteVersion, sourceSha256)` concurrently.
3. **Worker crash during an in-flight Foundry HTTP request** after the request left the socket but before the response was persisted (`UNKNOWN_OUTCOME`).
4. **Validation rejection (`AZURE_INVALID_EVIDENCE`):** Must transition to terminal failure (`422`) without retrying Foundry or silently falling back to `LocalOnnx`.

---

## 2. Durable Inference Execution Ledger Architecture

Implemented in [InferenceExecutionLedger.cs](file:///d:/AI%20Extraction/backend/Storage/InferenceExecutionLedger.cs) and integrated into [ExtractionWorkflow.cs](file:///d:/AI%20Extraction/backend/Clinical/ExtractionWorkflow.cs) and [EmrMessaging.cs](file:///d:/AI%20Extraction/backend/Emr/EmrMessaging.cs):

```mermaid
stateDiagram-v2
    [*] --> SchemaPreflight
    SchemaPreflight --> Blocked503: Schema drift (0 Foundry calls)
    SchemaPreflight --> ClaimExecution: Schema OK

    ClaimExecution --> CompletedCached: COMPLETED (return persisted extractionId, 0 calls)
    ClaimExecution --> ReplayStaged: RESPONSE_RECEIVED / PERSISTENCE_FAILED (decrypt staged payload, 0 calls)
    ClaimExecution --> Conflict409InFlight: IN_FLIGHT (active lease)
    ClaimExecution --> ManualReconciliation409: IN_FLIGHT lease expired or budget >= MaxFoundryCallsPerJob (0 calls)
    ClaimExecution --> InvokeFoundry: NEW claim (attempt 1 of 1)

    InvokeFoundry --> EncryptedStage: HTTP 200 JSON received
    InvokeFoundry --> TransportFailed: Pre-response transport error

    EncryptedStage --> ValidateFactLevel: AES-256-GCM staged in ledger (RESPONSE_RECEIVED)
    ValidateFactLevel --> PersistExtraction: Validated
    ValidateFactLevel --> ValidationFailed422: All entities ungrounded (VALIDATION_FAILED, terminal)

    PersistExtraction --> Completed: Saved + staged ciphertext wiped (COMPLETED)
    PersistExtraction --> PersistenceFailed503: DB write error (PERSISTENCE_FAILED, ciphertext retained for 0-call retry)
```

---

## 3. Security & Zero-PHI Staging Controls (`StagedPayloadProtector`)

To satisfy Non-Negotiable Rule #8 (*never disclose raw clinical notes, identifiers, model payloads, or credentials in logs*) while retaining received model responses across transient persistence failures:
- **Deterministic Execution Key:** `SHA-256("emr|{eventId}|{noteId}|v{noteVersion}|{sourceHash}|foundry|{promptVersion}")` — contains zero raw PHI.
- **Authenticated Encryption at Rest:** `StagedPayloadProtector` encrypts the serialized `FoundryCandidateExtraction` (`ClinicalCandidate` + token/model receipt) using **AES-256-GCM** (`nonce || tag || ciphertext`) with key material derived via SHA-256 from machine/application secret material and binds `executionKey` as Additional Authenticated Data (AAD) so ciphertext cannot be transplanted across jobs.
- **Automatic Purge on Completion:** `MarkCompletedAsync` sets `encrypted_candidate_payload = NULL` in `inference_execution_ledger` immediately once `extraction_runs` is committed, minimizing retention of staged model output.

---

## 4. Retry & Budget Audit Across All Layers

| Layer | Configuration / Mechanism | Paid Foundry Calls per Unique EMR Job | Behavior on Failure |
| :--- | :--- | :---: | :--- |
| **PostgreSQL Schema Preflight** | `repository.VerifySchemaCompatibilityAsync` runs *before* `ClaimOrRecoverExecutionAsync` / Foundry | **`0`** on drift | Throws `503 STORAGE_SCHEMA_INCOMPATIBLE` immediately |
| **Ledger Budget Gate** | `ExtractionOptions.MaxFoundryCallsPerJob = 1` enforced in `SqlInferenceExecutionLedger` | **`<= 1`** | Blocks with `FOUNDRY_CALL_BUDGET_EXHAUSTED` if `foundry_call_count >= 1` and no staged response exists |
| **Foundry HTTP Client** | `FoundryOptions.MaxRetries = 0` (`appsettings.json` & `appsettings.Development.json`) | **`1`** HTTP attempt | No automatic retry loop on HTTP 5xx/timeout |
| **Evidence Repair Loop** | `ExtractionOptions.MaxEvidenceRepairRetries = 0`; Stage 16 `MapResilient` repairs deterministically in-memory | **`0`** extra calls | Quarantines unsupported fields in-memory; throws terminal `422` if 100% hallucinated |
| **Post-Inference DB Failure** | `PERSISTENCE_FAILED` retains AES-256-GCM staged response in `inference_execution_ledger` | **`0`** on redelivery | Next Service Bus delivery decrypts staged candidate, persists to PostgreSQL, and marks `COMPLETED` (`RecoveredFromStagedResponse = true`) |
| **Mid-Call Worker Crash** | Expired `IN_FLIGHT` lease transitions to `UNKNOWN_OUTCOME` | **`0`** on redelivery | Throws `409 MANUAL_RECONCILIATION_REQUIRED`; `EmrConsumer` dead-letters without re-billing Foundry |

Verified offline in `Gate42` and `Gate43_And_Gate44_PostInferencePersistenceFailure_And_UnknownOutcomeCrash_NeverReInvokeFoundry` ([Stage16AdversarialAndResilienceTests.cs](file:///d:/AI%20Extraction/backend/tests/Stage16AdversarialAndResilienceTests.cs)).
