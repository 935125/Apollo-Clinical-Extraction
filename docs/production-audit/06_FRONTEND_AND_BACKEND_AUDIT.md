# Frontend and backend audit

## Implemented application map

~~~mermaid
flowchart LR
  BROWSER["Browser: PortalShell"] --> ROUTE["Single lazy ClinicalWorkspace route"]
  ROUTE --> API["WorkspaceApi / EmrApi<br/>CSRF + cookie interceptor"]
  API --> HOST["ASP.NET Core minimal APIs"]
  HOST --> AUTH["JWT or local cookie<br/>role and record checks"]
  AUTH --> SOURCE["IRecommendationSource<br/>EHIS default; explicit legacy Wards"]
  SOURCE --> HDB["Separate hospital database"]
  AUTH --> WF["ExtractionWorkflow"]
  WF --> FOUNDRY["Foundry only"]
  WF --> STORE["SqlExtractionRepository"]
  WF --> LEDGER["Encrypted inference ledger"]
  STORE --> PDB["Platform PostgreSQL"]
  LEDGER --> PDB
  HOST --> EXPORT["Canonical export + audit"]
  EXPORT --> PDB
  HOST --> WRITE["Governed V2 write service"]
  WRITE --> HDB
  SIGN["Signed-note/outbox API"] --> PDB
  PDB -. "Worker disabled" .-> WF
~~~

One web project contains the modules; tests reference it, with no reverse project dependency. The application registers singleton durable repositories/ledger, validator, safety/feedback services, source adapter and writeback service, a typed HttpClient extractor, transient workflow, and a hosted provider-startup validator. A second hosted messaging service is registered but is inactive. There is no independently deployed worker/infrastructure definition in this repository.

Middleware order is exception handler → correlation UUID normalization → routing/CORS → transport/security headers/authentication/rate limit/authorization/record access → endpoints/static hosting. Unrecognized API/system routes return JSON 404 through the SPA fallback when built frontend assets exist. Default static files and hashed bundles are included in the published artifact.

## Backend findings and strengths

The P1 production authentication, key-material, source-envelope, worker and migration defects are detailed in report 02. P2 findings cover narrow readiness, credential-based database identity checks, unbounded PDF parsing and missing durable hospital-save reconciliation.

Request values are generally bound and validated: text and reconstructed PDF characters have a 65,536 limit, request bodies 25 MiB, PDFs 20 MiB, OP numbers preserve strings/leading zeros and count Unicode scalar values server-side. Source lookup uses exact note identity, not a guessed external encounter ID. Some nullable/malformed minimal-API requests receive framework errors rather than a common domain envelope; no confirmed wrong-success defect was found from that alone.

Cancellation propagates through workflow, provider HTTP and database commands. Some post-inference ledger writes deliberately use CancellationToken.None to preserve recovery evidence after caller cancellation. PDF reconstruction is synchronous/cannot be interrupted and occurs before extraction admission control (P2-007). No active async void, blocking .Result/.Wait inference path, unbounded retry loop, or generic application-side automatic fallback was identified by pattern/caller review. Broad catches were inspected in context: driver/clinical exceptions are converted to safe codes, synthetic diagnostic writes do not block completion, and the empty broker-shutdown catches are inside commented inactive code.

Concurrency controls include four extraction slots, four export slots, per-principal/IP rate limiting, a provider circuit breaker, durable inference leases/fencing, parent-row locks for review versions and exact hospital note locks for writeback. These are per-instance capacity controls, not a measured hospital-wide service limit. Connection settings cap individual pools; multiple role/options/connection strings can create multiple pools. No production load/soak, pool-exhaustion or deadlock test was executed.

SqlExtractionRepository semantic search first finds similar parent IDs then loads full records individually, creating an N+1 query pattern for the bounded result set. The default and clamped limits reduce exposure, but no plan/latency measurement establishes whether this is material at hospital scale. ActiveLearningFeedbackService retains feedback and exemplars in process collections; its current secure API access is fail-closed without an institutional adapter. Retention/quotas should be reviewed before enabling that feature. These are performance/feature-scope observations, not separately counted measured outages.

Error boundaries prefer safe error codes, UUID correlation IDs and exception type names over clinical bodies. Unknown writeback outcomes use nullable committed; successful postcommit verification failures do not claim rollback. The hospital outcome is not durable (P2-008). Application/source safeguards cannot prove absence of extra hospital triggers, table rules or inherited permissions.

## Frontend behavior

Angular 21, strict TypeScript/templates, standalone components, signals and HttpClient are used. Main bootstraps PortalShell; only ClinicalWorkspace is normally routed. The older workbench, login, dashboard/editor and restricted views are not reached from the shipped route table. They remain heavily represented in unit tests (P3-001). The production build emitted a 75.94 kB lazy workspace chunk and 275.14 kB initial bundle with no budget warning.

The active workspace cancels previous subscriptions and increments a revision on OP/UHID/note changes. It clears patient/source/results/receipts/export state and verifies returned source identity before displaying it. A delayed response with an obsolete revision is ignored. Result identity checks include UHID, OP number, note ID, source hash and source version. Exports capture the current source/extraction and discard stale callbacks; object URLs are revoked. These controls materially address cross-patient request races. Their synthetic unit tests passed; no actual browser/database race test ran.

Submission is locked while in flight/after initial submission; retries reuse the same source identity and server execution ledger. Hospital-only retry does not invoke the LLM and is offered only for specified confirmed-uncommitted failures. The UI does not permit blind automatic retry of committed=null. Normal extraction can automatically attempt writeback when activated; there is no separate per-save confirmation dialog. Activation governance is therefore distinct from a clinician clicking a dedicated save action.

P2-003: partial verification is rendered as Completed and detailed medication quarantine/removed-fact reasons are absent. There is a clinical-review caption and unresolved Other instructions, so this is concealment of specific review detail rather than a claim that all warnings are hidden. P2-004: session expiry retains sensitive DOM/state. P2-008: /result cannot recover the hospital save receipt after refresh/response loss. P1-001: the default production screen cannot bootstrap an authorized session.

Template interpolation does not use unsafe innerHTML or sanitizer bypasses. No browser storage of clinical records/tokens was found. Accessible labels, keyboard-native controls, accordion aria-expanded/controls, table headers, alert/status regions and responsive layout rules exist. Full keyboard/focus, mobile, screen-reader, contrast and real-browser download behavior require execution; passing jsdom tests is not accessibility certification.

## API and contract consistency

| Contract / claim | Current implementation |
|---|---|
| Workspace source identity | Five-tuple binding consistently carried by client and checked by server |
| Default JSON | Compact schema, with audit-json separately available |
| Full audit / hospital payload | Canonical full audit schema, preserved stored provenance |
| Clinical review | Audit decisions are appended; original snapshot is not silently overwritten |
| Signed-note background service | Documented as a workflow; no active registered publisher/consumer |
| Production sign-in | Institutional authority/audience configure JWT validation, not a workspace session exchange |
| Checked-in platform-api.v1.yaml | Earlier design includes review-queue, processing-details, writeback-operations and terminology routes absent from current endpoint registrations |
| Checked-in emr-integration.v1.yaml / emr-simulator SQL | Design/reference integration objects, not a shipped hospital HTTP service |
| Development OpenAPI | Handwritten partial spec, not generated endpoint/DTO parity; describes asynchronous Service Bus behavior that is inactive |
| README platform migration description | Required V0009–V0013 are additions; a fresh database also requires preceding migrations, and the CLI stops at V0012 |
| Production TLS claim | Remote connections require VerifyFull; loopback is exempt in code |
| Exact-note guarantees | Strong controlled-path checks; optional entitlement/direct output grants prevent unconditional safety guarantee |

These legacy/design artifacts are not accepted as proof of implemented endpoints. Track the drift with P3-001 and the underlying worker/authentication/migration findings. The README was not edited.

## Reliability and operational observations

Application liveness has several always-healthy aliases; deployment must use /health/ready for readiness, and that route must be expanded as described in P2-005. Provider readiness checks configuration only, not live Foundry authorization, which is accurately disclosed. No real dependency outage was induced.

ClinicalObservability exposes bounded aggregate counters and recent latency percentiles and creates a .NET Meter. No exporter/collector, hospital SLOs, alert routing, durable writeback-event telemetry, dashboards, log-retention policy or incident runbook is deployed here. Aggregate public metrics/routing are PHI-free by implementation intent, but externally exposing deployment/model/configuration diagnostics should be explicitly reviewed.

Published files include appsettings.Development.json with local-demo defaults. It contains no committed production secret, and explicit Production ignores it, but environment selection/file permissions must be checked in deployment. No production service/container/reverse-proxy definition, key-persistence policy, backup/restore automation or validated rollback artifact was supplied. A successful isolated publish demonstrates packaging, not a supported hospital hosting environment.

## Validation outcome

Debug/Release build and publish pass with zero compilation warnings/errors. Angular build and 97 unit tests pass; backend has one failed regression and 109 skipped cases. Requirements needing real PostgreSQL, hospital procedures, browser layout, institutional authentication, live model behavior, clinical sign-off or workload measurements remain unqualified. The complete executed/blocked matrix is in reports 07 and 11.

