# Remaining blockers and release gate

**NO-GO for Production with writeback disabled. NO-GO for Production with writeback enabled.** APOLLO-P0-002's local PASS does not close institution deployment, identity, key or clinical gates.

| Required gate | Classification | Exact remaining dependency |
|---|---|---|
| Local database mutation boundary | PASS | Final actual constrained-login SQL tests, original unchanged assertion, source/audit fingerprints and V0014 restart persistence. Scope is the disposable contract only. |
| Approved clinician identity/session integration | BLOCKED | Official IdP/issuer/JWKS/audience/scheme/immutable claim, refresh/logout/revocation/rotation, CSRF/cookie deployment and real portal acceptance. Do not infer clinician Entra from Foundry. |
| Clinical-subject/database-principal bridge | BLOCKED | Approved immutable issuer/subject mapping, role matrix, exact encounter entitlement lifecycle, credential/delegation issuer and revocation, distinct principal pools and actual staging acceptance. Current static connection configuration is not that service. A shared mapped login cannot authorize every clinician. |
| Institutional database deployment | NOT VERIFIED | Explicit access approval; distinct actual connections/TLS; role owners/memberships/effective column/table/PUBLIC/default privileges; approved row-lockable view; exact procedure/policy/trigger/migration hashes and DBA deployment/rollback plan. Local V0014 deliberately refuses hospital targets. |
| Production encryption key custody | BLOCKED | Approved key service/access model, recovery owners, historical retention/rotation, secret audit and real multi-host/replica restore acceptance. Synthetic local recovery does not satisfy this gate. |
| Foundry Production service identity/lifecycle | NOT VERIFIED | Intended deployment managed/service identity or approved API-key custody, refresh/rotation/outage/quotas. Phase 2 current CLI/API-key requests are historical scoped evidence; Phase 3 did not repeat paid inference. |
| Complete broker durability | BLOCKED | Dedicated approved disposable Service Bus queue/permissions and real publish/settlement/dead-letter/lock-expiry/unavailability/worker-restart acceptance. SQL/mock broker cases do not substitute. |
| Clinical application/workflow qualification | BLOCKED | Independently annotated approved corpus, clinician review, medication/investigation/evidence/RxNorm/LOINC/uncertainty validation, privacy sensitivity/specificity and workflow signoff. No extraction behavior was changed to manufacture a pass. |
| Hosted/deployment readiness | NOT VERIFIED | Hosted CI and enforced repository policy, real HTTPS/identity/provider/readiness and container/volume/restore/operations acceptance. Local process checks cannot approve the target hospital environment. |
| Writeback activation | BLOCKED | All preceding gates plus explicit institution authorization and actual deployed exact-note/security boundary tests. Unknown-commit receipt/reconciliation acceptance remains; no blind retry or activation occurred. |
| Immutable historical audit artifact retention | NOT VERIFIED | Approve operational/versioned artifact retention if artifacts must remain retrievable after review changes. Existing reference/hash/stale-conflict safeguards were preserved, not relabeled as immutable storage. |
| PDF | OUT OF SCOPE | Exact Phase 2 exclusion retained; no PDF implementation/removal/qualification work. |

[PRODUCTION_GATES.json](PRODUCTION_GATES.json) contains only BLOCKED/NOT VERIFIED entries. The default guard rejects it; it is not a request for permission or fabricated approval. Local qualification uses an explicit different scope and cannot yield an institutional GO.

## Required acceptance sequence

1. DBA/security reviews the local architecture and supplies an institution-approved subject/credential/view/routine/migration contract. Do not execute the disposable script or old invoker-only proposal against the hospital. Independently verify actual constrained identities, ownership/ACL/defaults, RLS/trigger/routine fingerprints, no caller GUC identity, revocation/rollback/concurrency and protected source/audit history in approved staging.
2. Integrate the official authentication and clinical/database subject bridge, per-role policies and separate pools. Verify complete portal/session/JWKS/entitlement lifecycle and stale-browser/export isolation against the institution's actual contract.
3. Complete the key-custody checklist and approved real broker lifecycle. Validate intended Foundry deployment authentication separately without unbounded or unapproved paid tests.
4. Obtain clinical/privacy/workflow acceptance and hosted/deployment/operations evidence. Approve writeback separately only if explicitly requested and accepted.
5. Re-run all mandatory gates against the exact release assembly/migration/configuration and verify SHA256SUMS, candidate ZIP/inventory and signed/current institution evidence. Only the release authority can approve deployment. No deployment/commit/push is performed here.

The locally authorized remediation and verification are complete. External gates remain BLOCKED/NOT VERIFIED; the application is not declared Production-ready.
