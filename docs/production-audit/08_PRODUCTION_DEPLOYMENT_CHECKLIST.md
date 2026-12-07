# Production deployment checklist

**Current state: NOT APPROVED.** Both release scenarios are blocked. This checklist is a review artifact, not permission to deploy or enable hospital writes. No deployment, live migrations, hospital access or writeback test was performed.

## Mandatory gate assessment

| Gate | Current evidence | Writeback disabled | Writeback enabled |
|---|---|---|---|
| No unresolved P0 | P0-001 affects reads; P0-002 affects mutation boundary | FAIL: entitlement bypass | FAIL: both P0 findings |
| No release-blocking P1 | Seven findings, including production identity and source regression | FAIL | FAIL |
| Release builds | Backend Release and Angular production builds pass | PASS for this Windows candidate | PASS packaging only |
| Required tests | Backend 1 failure/109 skipped; frontend 97 passed | FAIL | FAIL |
| Production configuration validated | Default values inspected, actual deployment identity/secrets absent | UNVERIFIED | UNVERIFIED |
| Foundry-only routing | Source/offline tests; one runtime extractor, no fallback found | Offline PASS; live qualification missing | Same |
| No critical known dependency advisories | NuGet and npm scans report none | PASS for scanned locked versions/date | Same |
| No exposed real credentials | Targeted current/history scan; no confirmed real credential found | Partial evidence; security attestation required | Same |
| Clinical source/PHI protected | Source checks, privacy detector and no-store; entitlement/privacy gaps | FAIL / unqualified | FAIL / unqualified |
| Effective authorization/entitlement | Optional view bypass; production session missing | FAIL | FAIL |
| Migrations verified | Source only; CLI transaction/ordering gaps | FAIL / unexecuted | FAIL / unexecuted |
| Export contracts | Offline schema/parity tests pass; V0013 integration skipped; transient auditRef checksum | Partial | Partial |
| UTF-16 evidence | Offline synthetic validators/exports pass | Offline PASS; hospital/browser missing | Same |
| Clinical safety regressions | Several synthetic rules pass; live/held-out evaluation absent | UNQUALIFIED | UNQUALIFIED |
| Monitoring adequate | Aggregate telemetry exists; readiness/reconciliation/deployment gaps | UNVERIFIED | UNVERIFIED |
| Backup/restoration verified | No restore evidence supplied/executed | UNVERIFIED | UNVERIFIED |
| Deployment/rollback validated | Static publish inspected; no host/DB/proxy rehearsal | UNVERIFIED | UNVERIFIED |
| Formal clinical/security/ops/DBA approvals | None supplied | MISSING | MISSING plus exact-note business/DBA approval |
| Hospital writeback remains disabled unless qualified | Default false | REQUIRED: retain disabled | Activation prohibited until every V2 condition passes |

PASS means only the specifically stated check passed. It does not convert a partial row or a missing operational check into approval.

## Artifact and build preparation

- [x] Record clean baseline branch/commit; preserve existing changes.
- [x] Inspect scripts/test side effects before executing.
- [x] Locked NuGet restore and npm ci; retain lockfiles unchanged.
- [x] Build backend Debug/Release and Angular production.
- [x] Inspect actual framework-dependent Release publish and wwwroot asset inclusion.
- [ ] Fix the failed backend test and rerun affected tests, then the required qualification suites.
- [ ] Build in the actual target CI/OS/runtime image; record immutable artifact and dependency hashes/SBOM.
- [ ] Gate backend publication on a freshly successful frontend build; fail on missing/stale assets.
- [ ] Verify client-side navigation, static content types, unknown API 404 behavior and release caching against the actual host.
- [ ] Keep development defaults/test data/secrets out of active Production configuration; explicitly select Production and review appsettings.Development.json publication policy.
- [ ] Confirm .NET 10 ASP.NET runtime support/patching, process/service identity and restricted filesystem permissions.

Expected build/publish sequence, after fixes and in an approved build environment:

~~~powershell
Set-Location frontend
npm ci
npm run build
npm test -- --watch=false
Set-Location ..
dotnet restore AIExtraction.slnx --locked-mode
dotnet build AIExtraction.slnx -c Release --no-restore
dotnet test backend/tests/Apollo.Backend.Tests.csproj -c Release --no-build
dotnet publish backend/Apollo.Backend.csproj -c Release --no-restore -o "<isolated-output-dir>"
~~~

A release job must additionally provision and verify the disposable database/browser environment. The commands above alone currently skip those mandatory suites. Do not use audit workarounds that disable NuGet advisory checking, suppress compiler warnings or weaken tests.

## Identity, privacy and configuration

- [ ] Implement/qualify the institutional session/subject mapping used by DoctorEmr; test fresh login, expiry, logout, revocation, least privilege and concurrent users.
- [ ] Mandatory EHIS entitlement view and exact-note checks; no empty/none authorization mode.
- [ ] Supply approved production secrets through the deployment secret store, never a copied user-secrets file or source-controlled connection string.
- [ ] Reject absent/empty/whitespace/weak/delimiter-only ledger keys at startup; prove persistent cross-instance encryption and rotation.
- [ ] Approve Foundry endpoint/deployment/target model/identity, tenant, quota, region, network egress and AI data-processing scope.
- [ ] Qualify synthetic/de-identified clinical cases on the approved deployment with bounded explicitly approved requests.
- [ ] Approve multilingual identifier/clinical handling and human-review workflow.
- [ ] Validate allowed origins/hosts, HTTPS, certificate trust/renewal, reverse-proxy scheme and trusted forwarded headers; retain transport enforcement.
- [ ] Define authentication Data Protection/session-key persistence for restart/scale-out.
- [ ] Confirm no PHI in operational logs, URLs/access logs or browser caches under the actual reverse proxy. Query-based patient identifiers need host-level access-log review.
- [ ] Approve clinical data/attachment/export/ledger retention, encryption at rest, audit access and log retention.

## Platform and EHIS database readiness

- [ ] Prove platform and hospital store separation independently of username/Options; attest actual server/database identity.
- [ ] Keep Persistence:AutoMigrate=false; execute platform migrations with the approved migration identity, not runtime credentials.
- [ ] Rehearse supported starting-version upgrades and full fresh initialization including prerequisite versions; repair CLI transaction ownership and include V0013.
- [ ] Record migration versions/checksums, ownership, role/grant state and lock/time budget.
- [ ] Validate schema types/constraints/indexes/pgvector compatibility, query plans, pool limits and storage growth.
- [ ] Test runtime DDL refusal, audit immutability and backup permissions.
- [ ] Require read-only EHIS transactions, exact existing row IDs, required view/procedure shape and empty-result handling.
- [ ] Validate ReadOnly/WriteBack role fallback behavior only against the approved source store.
- [ ] If using Compose, repair/pin the PostgreSQL 18 data layout and prove named-volume persistence; do not reuse development passwords/network exposure.
- [ ] Run all database tests only on separately approved cx_audit_test*; verify actual identity before any fixture mutation.

## Additional activation gates for writeback

All remain unchecked; source implementation is not hospital deployment evidence.

- [ ] Remove direct-DML bypass or enforce equivalent mandatory database controls without weakening source protection.
- [ ] Hospital DBA/business approvals and references cover exact-note V2, allowed payload and partial-data policy.
- [ ] Deployed V2 definition, native signature, pinned SHA-256, SECURITY INVOKER/current approved design and safe search_path are verified.
- [ ] V1 cannot execute through PUBLIC, direct grants, memberships or ownership; legacy single-row flags cannot reactivate it.
- [ ] Effective allowed SELECT columns are exactly the six approved columns; UPDATE semantics are enforced for output/timestamp only.
- [ ] Inspect memberships, SET ROLE, ownership, schema CREATE, procedure alteration, inherited/PUBLIC grants and all overloads.
- [ ] Exact OP/note targeting, sibling notes/source-message preservation, stale-source rejection and conflicting JSON protection pass.
- [ ] Identical repeated saves return AlreadySaved and preserve updateddate; new saves use transaction CURRENT_TIMESTAMP at target precision.
- [ ] JSON and timestamp readback pass before and after commit; injected precommit failures roll back.
- [ ] Postcommit/network/cancellation failures remain committed/uncertain as appropriate, with durable authorized reconciliation.
- [ ] Concurrent browser/worker saves, source changes, entitlement revocation, duplicate sessions and transaction retry cases pass.
- [ ] Hardening and rollback scripts support the exact deployed native types.
- [ ] Rollback rehearsed with writeback disabled first; never call rollback proof that previously committed hospital output disappeared.

## Operations, recovery and rollout

- [ ] Define readiness per configured workflow; include required platform schema/ledger/audit and EHIS; keep liveness independent.
- [ ] Connect metrics/logs/traces to approved monitoring; alert on Foundry failure/quota, database/EHIS outage, source-validation rejection, stale/conflicting saves, unknown commit, ledger reconciliation and undrained signed-note jobs.
- [ ] Qualify signed-note worker recovery or formally remove it from the released scope.
- [ ] Set SLOs and measure synthetic load/soak, parsing limits, pool saturation, queue recovery and graceful shutdown.
- [ ] Retain previous immutable application/frontend artifacts and compatible database schema plan.
- [ ] Back up platform database and key material; actually restore to an isolated environment and record RPO/RTO. Hospital backups/restoration are DBA-owned.
- [ ] Rehearse failed/partial migration and application rollback without destructive schema assumptions.
- [ ] Deploy to an approved staging environment with writeback disabled, perform smoke tests and obtain named release-owner approval.
- [ ] Define canary/rolling strategy, health draining, in-flight cancellation and old/new schema compatibility; no zero-downtime claim is currently supported.
- [ ] Obtain final clinical, privacy/security, DBA, operations/SRE and release-manager signatures with evidence references.

Start-Apollo.ps1 is Development-only. It can start a bundled local cluster and background dev services, probes ports and avoids stopping existing processes. Its missing bundled binaries/data and port-only checks do not define a production installation or recovery strategy. It was read, not used to start services.

