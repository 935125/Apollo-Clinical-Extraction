# Security and privacy audit

Baseline and execution results are in reports 01 and 07. Full finding fields are in report 02. **Security approval is blocked.** No hospital connection, live cloud request, or real-patient test was performed.

## Authentication and authorization

The default API policy requires validated JWT identity and appropriate roles outside Development/demo mode. JwtBearer requires HTTPS metadata, issuer/audience/lifetime/signing-key validation, signed tokens, expiration, raw claim mapping, and 30-second clock skew (ClinicalApiSecurity.cs:32–60). Cookie sessions are HttpOnly, SameSite=Strict, non-sliding, and revalidated against server-side sessions on every request (EmrAuth.cs:40–56, 147–150). Passwords are hashed with PasswordHasher; sign-in uses a dummy hash for absent accounts, row locking, per-account lockout and an IP limit. These are useful implemented controls, not evidence of institutional identity integration.

APOLLO-P1-001 blocks Production: session issuance is Development-only while the clinical workspace explicitly requires the local cookie scheme. The frontend has no routed login or bearer-token integration. No supported institutional callback/exchange or clinical subject mapping is implemented. The standalone IClinicalDataAccess adapter intentionally denies all access; collection history/search is also deliberately blocked outside demo mode. Fail-closed denial protects records but does not deliver a usable production workflow.

Most EMR record access joins encounter assignment; workspace source retrieval uses its own EHIS entitlement mapping. APOLLO-P0-001 is the exception: an empty/none AccessView bypasses that subject boundary. Do not treat this as acceptable because a shared database login is least privileged: that login cannot identify which clinician is entitled to a given patient. Both read and procedure boundaries must require the reviewed mapping.

APOLLO-P0-002 concerns direct hospital output mutation under the proposed runtime grants. Restricting UPDATE to two columns protects the source message, but does not enforce who can change which output, stale-source validation, or conflict preservation. P2-001 additionally identifies residual column/inherited/V1 grants omitted by the hardening script.

Offline security tests passed for forged/expired/wrong-audience bearer rejection, role checks, per-record adapter denial, rate limiting and origin controls. SecureApiFactory uses synthetic static signing keys and replaces entitlement/storage services; these results do not qualify institutional identity or the actual hospital views. PostgreSQL assignment/isolation tests were skipped.

## Transport, CSRF and browser handling

- Non-demo middleware uses HSTS and HTTPS redirection, then rejects remaining plaintext requests. CORS uses explicit origins despite the policy's AllowAll name; it does not use AllowAnyOrigin.
- Cookie mutation routes validate antiforgery tokens; PDF routes that disable framework antiforgery still receive the explicit doctor/EMR filter where applicable. Bearer authorization does not depend on browser cookies.
- Responses receive no-store, nosniff and no-referrer headers. Export handlers also set private/no-cache and use UUID-only download names.
- No unsafe HTML binding, sanitization bypass, localStorage/sessionStorage token storage, or clinical browser logging was found in the source pattern review. This is not a browser penetration-test result.
- Workspace revision tokens and subscription cancellation prevent ordinary delayed responses from changing a newly selected patient. P2-004 remains: 401/session expiry does not clear already displayed clinical text/results.
- Trusted-proxy/forwarded-header configuration, external TLS termination, certificate renewal, host filtering, browser CSP/frame protection and production network rules are not supplied or rehearsed. The host has no explicit UseForwardedHeaders configuration. A TLS-terminating deployment must prove the application receives a trusted HTTPS scheme; do not silently remove HTTPS enforcement.

## Data protection and AI egress

Staged provider responses use AES-256-GCM with random nonce, an authentication tag and execution-key AAD. Key-ring rotation support exists (InferenceExecutionLedger.cs:177–246). APOLLO-P1-002 defeats persistence when key material is non-null but empty/whitespace/delimiters. Production startup and cross-instance decryption must reject that case.

The ledger's encryption does not mean all clinical storage is application-encrypted: note_text, relational attributes, immutable export snapshots and EMR attachments are stored in ordinary database columns. Disk/database encryption, access policies, backup encryption, key escrow, retention, purge and restore controls need hospital evidence. No blanket encryption-at-rest or regulatory compliance claim is made.

ZeroLeakageValidator runs before inference for real/unverified notes, and workspace cloud processing additionally requires CloudProcessingApproved plus CloudApprovalReference. Development synthetic exceptions require backend-verified provenance and explicit opt-ins. Those provenance gates are materially better than trusting a client isSynthetic flag. However, P2-010 documents the finite English/ASCII-oriented name detector; a clean regex scan cannot certify de-identification. Approved data-processing scope, language coverage, regional processing, retention and clinician/privacy sign-off remain external release requirements.

Foundry requests use a redirect-disabled handler and HTTPS Azure host/path allowlist, preventing arbitrary endpoint configuration and credential-bearing redirects. Clinical notes are sent as untrusted user messages; strict schema and independent source grounding constrain output. No tools, shell, SQL or credential values are supplied to the model. Prompt instructions alone do not establish clinical safety; see report 05.

## Secrets and supply chain

| Evidence inspected | Result and limit |
|---|---|
| Current tracked text | Pattern scan of the inventoried repository found password-variable references and synthetic fixture credentials; no confirmed real provider token/private key was identified |
| Reachable Git history | 1,288 matching textual blobs scanned from 2,880 reachable objects; HEAD has 51 commits. 33 candidate blob/type hits; recognizable token/private-key patterns had no hits |
| Historical candidate triage | Deleted clipboard script uses runtime DPAPI retrieval; rehearsal credentials are variable references/negative test values; seven historical Postman password literals have demo/synthetic markers. Remaining connection-password hits include code references and historical report examples; validity is not remotely checked |
| Development user-secrets | Correct Apollo-AIExtraction-Local store exists; setting names/presence inspected without printing values. Foundry/database/approval settings are present; no conclusion that their values are valid or production-approved |
| Current Compose | Contains an explicitly development sample database password, deliberately not reproduced here; must not be used as a deployment secret |
| NuGet locked dependency scan | Exit 0; no vulnerable direct/transitive packages reported for either project |
| npm locked dependency scan | Exit 0; zero known vulnerabilities across the reported tree |
| CI dependencies | checkout/setup-dotnet/setup-node use major-version action tags; no attested production artifact/SBOM/signing or dependency-update policy is shown |

These are targeted scans, not a guarantee that history, binaries, organizational secret stores or all encoded credentials are clean. No candidate credentials were tested against a service. A security owner must attest current secret scope and rotate any actual exposed/reused demo credentials. Deleted historical audit reports are not accepted as fresh verification of this candidate.

## Configuration matrix

Precedence follows ASP.NET Core defaults; the Development .env provider is inserted below user-secrets/process environment/CLI by LocalDevelopmentConfiguration.cs. The Windows launcher chooses a Development environment by default and rejects conflicting DOTNET_ENVIRONMENT/ASPNETCORE_ENVIRONMENT. It is not a production launcher.

| Setting | Required | Development | Production | Validation | Security risk / issue |
|---|---|---|---|---|---|
| DOTNET_ENVIRONMENT / ASPNETCORE_ENVIRONMENT | Explicit for deployment | Launcher defaults Development | Must explicitly select Production | Launcher rejects conflicting values | Development configuration must never be a workaround for missing production login |
| Security:LocalDemoMode | No | true in Development JSON | false; IsDemo also checks environment | Loopback-only middleware | Correctly limited by environment |
| Security:Authority | Outside demo | Can be absent in demo | HTTPS authority required | Startup URI validation; JWT validation | Does not implement workspace cookie login (P1-001) |
| Security:Audience | Outside demo | Can be absent in demo | Required | Nonblank at startup | Institutional role/subject mapping unqualified |
| Security:AllowedOrigins | Deployment review | Local origins listed | Hospital origin must be supplied | Origin and CORS checks | Deployment value unverified |
| Security:RequestsPerMinute | No | 240 default | 240 unless overridden | Limiter constructor; no complete options validation | Capacity/abuse suitability unmeasured |
| Security:LedgerEncryptionKey | Persistent outside Development | Falls back to platform connection string if null | Null throws on lazy resolution | Blank/delimiter key incorrectly accepted | P1-002; persistent secret must be independent and validated |
| Security:SyntheticData:* | Only synthetic testing | Multiple explicit opt-ins | Defaults false; environment disallows synthetic exemption | Backend provenance/allowlist gate | Do not authorize real records as fixtures |
| Foundry:Endpoint | Yes | Blank in files; local secret needed | Deployment secret/config needed | Hosted startup: HTTPS, Azure host, root or /openai/v1 | Endpoint syntax verified offline; live egress not probed |
| Foundry:DeploymentName | Yes (or legacy alias) | Blank baseline | Required deployment value | EffectiveDeployment and startup | Alias Deployment remains supported |
| Foundry:TargetModel | Yes | gpt-6.1-sol default | Same baseline, operator must confirm | Startup nonblank; response model match | Actual model not live verified |
| Foundry:AuthenticationMode | Yes/effective default | EntraId default | EntraId or ApiKey | Startup mode/key presence | Credential authorization not live verified |
| Foundry:ApiKey | For ApiKey mode | User-secrets supported | Approved secret store | Nonblank for ApiKey | Never expose in client/config artifacts |
| Foundry:ManagedIdentityClientId / TokenScope | Deployment-specific | DefaultAzureCredential chain | Identity/scopes must be approved | Actual credential/token resolution deferred | SDK default credential chain is not an organizational identity attestation |
| Foundry:TimeoutSeconds | Yes/effective default | 90 seconds override | 45 seconds baseline | Finite, >0, <=300 | End-to-end clinical request budget must be rehearsed |
| Foundry:MaxRetries | No | 0 | 2 | Runtime clamp 0–4 | Retries share per-invocation deadline; no fallback |
| Foundry:MaxCompletionTokens | No | 16000 baseline | 16000 baseline | 256–64000 | Clinical/context capacity unmeasured |
| Extraction:Provider | Sole accepted value | MicrosoftFoundry by default | MicrosoftFoundry only | Hosted startup and workflow reject others | Offline enforcement passes |
| Extraction:ValidationMode | No | FactLevelResilient | Same effective default | Strict explicitly selects strict branch | Partial findings need visible review (P2-003) |
| Extraction:MaxFoundryCallsPerJob / LedgerLeaseSeconds | No | 1 / 180 | Same defaults | Workflow clamps and extends lease | Actual HTTP retries are distinct from logical ledger invocation budget |
| Extraction:PauseAllExtractions / DisableCloudInference | No | false | false | Evaluated before work | Runtime changes require IOptions/config restart behavior to be understood |
| ConnectionStrings:Postgres | Yes | Local secret | Runtime least-privilege secret | SQL repository normalizes TLS/timeouts | No production connection tested |
| ConnectionStrings:Emr | Optional | Falls back to Postgres | Must preserve platform identity if used | EmrStore normalization | Migration CLI follows this connection too |
| ConnectionStrings:HospitalReadOnly | For EHIS | Local secret | Approved separate EHIS store | Read transaction/role/schema verification | P2-006 identity comparison weakness |
| ConnectionStrings:HospitalWriteBack | Optional, if enabled | Falls back to HospitalReadOnly | Same fallback | Save verifies source store and role | Shared account still needs controlled DB mutation boundary (P0-002) |
| ClinicalWorkspace:SourceKind | Yes/effective default | EhisProcedure | EhisProcedure | DI switch; explicit Wards still supported | No automatic fallback found; legacy source remains reachable only by explicit configuration |
| ClinicalWorkspace:DisableCertificateVerificationInDevelopment | No | true override | Cannot take effect outside Development | Environment-gated TLS opt-down | Dev intentionally uses Require; remote Production VerifyFull enforced |
| ClinicalWorkspace:Ehis:Schema / AccessView | EHIS | ehis / apollo_clinical_access | Required approved mapping | Identifier allowlist, but view may be disabled | P0-001 |
| ClinicalWorkspace:Ehis:MappingApproved / ProcedureReadOnlyApproved / ApprovalReference | EHIS | false/blank in files | Explicit institutional values | Approved() at access time | String reference is not proof that approval occurred |
| ClinicalWorkspace:Ehis:ExpectedReadRole | EHIS | Blank in files | Required restricted role | Exact current_user, no superuser/BYPASSRLS | Membership/ownership require DBA evidence |
| ClinicalWorkspace:CloudProcessingApproved / CloudApprovalReference | Real cloud processing | false/blank baseline | Both needed for workspace | Before inference | Institutional privacy approval unverified |
| ClinicalWorkspace:WriteBack:Enabled | No | false | false | Capabilities gate | Must remain false during qualification |
| ClinicalWorkspace:WriteBack:Procedure | If enabled | V2 unqualified name | Same | Exact approved name; V1 refused | Schema is separately validated configuration |
| ClinicalWorkspace:WriteBack:DbaApprovalReference / ExactNoteContractApprovalReference | If enabled | Blank | Required nonblank | Capability gate | Recorded references need external approval evidence |
| ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256 | If enabled | Blank | 64 hex chars | Metadata hash checked before CALL | Installed procedure and approval not inspected live |
| ClinicalWorkspace:WriteBack:ExpectedWriteRole | Optional | Falls back to read role | Same | Exact current_user and DML checks | P2-001 residual capabilities |
| ClinicalWorkspace:WriteBack:AllowPartiallyVerified | No | false | false | Canonical verification policy | Any override requires clinical acceptance |
| ClinicalWorkspace:Export:* | Review | Enabled; partial false, synthetic partial exception | Enabled; partial false | Source binding, limits, validation, audit | Max source 2M configured vs 65,536 extraction ceiling |
| Persistence:AutoMigrate | No | false | false | Explicit repository flag | Migration scripts must be run separately by approved migration identity |
| Emr:Messaging:* | For worker feature | Disabled in JSON | Configuration cannot activate current worker | Worker returns immediately | P1-004 |

Remote PostgreSQL connections require VerifyFull through PostgresConnectionPolicy; loopback is exempt even in Production. Therefore the README's blanket Production TLS statement needs qualification for a loopback proxy topology. No production topology was provided.

## Required security sign-off evidence

Implement production authentication and both P0 boundaries; validate persistent keys; execute real disposable-database entitlement/privilege tests; verify TLS/proxy/session-key persistence and scale-out; approve AI processing/privacy/retention; attest secret inventory and backup protection; and record clinical, privacy, security and DBA approval. None is inferred from a passing build or from an approval-reference string.

