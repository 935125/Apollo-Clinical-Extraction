# Prioritized remediation plan

No fixes are included in this audit. Estimates below are engineering effort ranges for implementation/review/targeted verification, not delivery promises; hospital change windows, procurement, approvals, clinician annotation and identity integration can dominate calendar time. Re-estimate after agreeing the institution's supported release scope and target schema.

## Stage 1 — Critical production blockers

**Issues:** P0-001 and P0-002. **Owners:** backend/security architect and hospital DBA, with clinical governance.

Affected files: EhisRecommendationSource.cs, ClinicalExtractionWriteBack.cs, EhisClinicalExtractionStoredProcedureWriter.cs, DEPLOY__ehis_exact_note_v2.sql, DBA__harden_l3_1080656_privileges.sql, disabled configuration example and exact-note/authorization integration tests.

Make entitlement mapping mandatory and fail closed if absent. Design a database-enforced mutation boundary that preserves exact-note, source, conflict and timestamp controls even when using application credentials directly. Keep writeback disabled. A SECURITY DEFINER redesign would conflict with the current rejected metadata contract and therefore needs a jointly reviewed implementation/permission change, not a flag flip.

Dependencies: approved source/subject mapping, disposable clone, DBA decision on ownership/role/RLS/trigger/routine design. Effort: **3–7 engineer-days plus 1–3 DBA review/rehearsal days**. Regression risk: **high**, because the controls govern patient isolation and hospital mutation.

Acceptance: unassigned subjects and missing views fail at application and database boundaries; direct application-role SQL cannot bypass conflict/source/row constraints; V1/public/inherited routes are refused; controlled synthetic V2 saves and retries retain exact-note isolation. No hospital activation yet.

## Stage 2 — High-severity security and functional defects

**Issues:** P1-001 through P1-006. **Owners:** identity/backend/clinical integration engineers and DBA.

Affected files: EmrAuth.cs, EmrEndpoints.cs, ClinicalApiSecurity.cs, ClinicalDataAccess.cs, Program.cs, InferenceExecutionLedger.cs, ClinicalWorkspace frontend/session client, EhisRecommendationSource.cs, EmrAdmin.cs, EmrMessaging.cs, associated tests/migrations and deployment configuration.

Implement the institution's production authentication/session and subject mapping. Validate persistent encryption keys at startup and rehearse rotation. Fix text/jsonb envelope handling while preserving raw hospital messages. Correct migration transaction ownership and ordering including V0013. Restore the actual hosted signed-note pipeline or explicitly retire it from release scope.

Dependencies: Stage 1 identity contract; institutional OIDC/session design; approved migration starting versions; signed-note privacy/broker scope. Effort: **7–16 engineer-days**, with identity/broker external coordination unestimated. Regression risk: **high** for authorization, encryption recovery and migrations; **medium** for source-envelope parsing.

Acceptance: a fresh Production clinician session works using approved middleware; unauthorized access still fails; blank keys fail startup and valid keys decrypt across restarts/replicas; EhisRecommendationTextTests and database raw-message counterparts pass; actual CLI fresh/upgrade/failure recovery reaches V0013; a supported worker drains synthetic durable events through Foundry only with restart/idempotency/poison-case coverage.

## Stage 3 — Reliability and performance risks

**Issues:** P2-001 through P2-011, ordered by clinical/privacy and production workflow impact. **Owners:** DBA, backend, frontend, security/privacy and SRE.

Affected files: privilege/rollback scripts; PostgresConnectionPolicy.cs; EhisRecommendationSource.cs; OpenApiEndpoints.cs; SqlExtractionRepository.cs; PdfTextReconstructor.cs; Program.cs PDF handler; ClinicalWorkspace component/template; EmrApi/session interceptor; export endpoint/formats/compact reference; Compose; writeback outcome storage/reconciliation and telemetry.

First eliminate residual effective privilege assumptions and native-signature lifecycle mismatch. Expose actionable partial clinical state, clear all patient-bearing state on session expiry, strengthen database identity/readiness, bound/cancel PDF parsing and persist/reconcile writeback outcomes. Repair container persistence if Compose is in scope. Qualify multilingual privacy screening and define a verifiable compact/full audit reference.

Dependencies: Stage 1 database design; Stage 2 session/key/migration path; privacy data-processing policy; operational outcome/reconciliation requirements. Effort: **6–14 engineer-days plus clinical/DBA review**. Regression risk: **medium to high**, especially around output persistence, parsing/source offsets and exports.

Acceptance: mandatory workflow readiness predicts actual functionality; independent roles cannot mask database identity; bounded parser tests meet agreed resource ceilings; partial/expired sessions behave visibly and safely; interrupted saves are reconcilable without re-inference; paired audit artifacts verify checksums; supported native signatures and effective role matrices pass; named-volume persistence and multilingual privacy scope are demonstrated.

Do not substitute unsupported performance numbers for measurements. Only optimize N+1 search or in-memory feedback retention further if supported feature scope and measurement justify it.

## Stage 4 — Testing and regression coverage

**Issue:** P1-007 and all finding-specific regression requirements. **Owners:** QA automation, clinical evaluation leads and DevSecOps.

Affected files: .github/workflows/ci.yml, backend/tests/*, frontend workspace/session specs, frontend/e2e scripts, disposable schema/role fixtures and release-artifact smoke tooling.

Create a mandatory release qualification job using an approved verified cx_audit_test* database and offline Foundry stubs. Run real migration CLI/fresh/upgrade paths, authorization, exact-note native-type/concurrency/commit-fault scenarios and actual browser flows. Fail on skipped mandatory cases or missing qualification prerequisites. Preserve separate explicitly approved live synthetic deployment/clinical evaluation jobs.

Dependencies: Stages 1–3 behavior fixed; disposable PostgreSQL/pgvector and browser infrastructure; clinically independent annotations and accepted safety thresholds. Effort: **4–9 engineer-days**, excluding clinical annotation/governance time. Regression risk: **medium**; fixture isolation and cleanup must be reviewed before any execution.

Acceptance: failed backend test fixed; all mandatory synthetic/database/browser cases execute and pass; unexpected skips fail CI; no real hospital/test target confusion; no live provider/broker calls without their explicit opt-ins; release artifact is built from fresh frontend output and tested on the target OS/runtime. Historical report replay is not accepted as current-model qualification.

## Stage 5 — Deployment and operational readiness

**Scope:** all unresolved gates in report 08. **Owners:** SRE/DevSecOps, security, DBA and release manager.

Affected artifacts: production hosting/reverse-proxy/service configuration, secret injection and key persistence, deployment pipeline, backup/restore/rollback runbooks, observability dashboards/alerts, release/DBA approval records. Most are currently external/missing rather than files that can safely be guessed.

Dependencies: Stages 1–4 acceptance, production identity/network design, clinical/privacy approval and hospital change process. Effort: **3–7 engineer-days** plus external staging/change-window coordination. Regression risk: **high operational impact**; rehearse in isolated/staging environments first.

Acceptance: target-runtime publish/host smoke test; HTTPS/origin/proxy correctness; least-privilege identities and secrets validated; platform backup actually restored with key material; failed deployment/migration rollback rehearsed; clinical dependency/outcome alerts reach responsible operators; approved load/soak/RPO/RTO/SLO evidence; all required signatures obtained. Qualify writeback-disabled first; activation remains a separate change with all V2 gates.

## Stage 6 — Maintainability and documentation improvements

**Issue:** P3-001 plus documentation consequences of fixed root causes. **Owners:** component maintainers.

Affected files: inactive frontend App/login/dashboard/editor and tests, historical V1 adapter, old design OpenAPI/migration references, generated Development OpenAPI, README diagrams/configuration tables and developer launch documentation.

Archive/remove unsupported workflow generations or label their reference-only scope. Generate/validate endpoint contracts against actual routes. Update the README's worker, authentication, migration, TLS and unconditional writeback claims to the verified final behavior. Preserve the default disabled-writeback examples.

Dependencies: agreed supported scope and final implementation from earlier stages. Effort: **1–3 engineer-days**. Regression risk: **low to medium**, primarily route/test/import cleanup.

Acceptance: every advertised route/configuration/workflow maps to executable code and a relevant test; no documentation implies active background processing or production login that is not delivered; regression coverage focuses on active clinical workflow. No source/documentation cleanup was performed during this audit.

## Re-audit and decision ownership

Close each issue with a reviewed change, meaningful regression result, applicable operational evidence and named acceptance where a P2/P3 risk is retained. Rerun only affected tests while developing, then the complete mandatory release suite for the final candidate. Recalculate the evidence score, but never let a score override a P0, release-blocking P1, failed mandatory case or missing formal approval. The current decision remains NO-GO.

