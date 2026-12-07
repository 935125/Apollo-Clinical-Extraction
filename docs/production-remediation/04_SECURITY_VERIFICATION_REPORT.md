# Security verification report

Application controls improved and isolated regressions pass. Production security approval remains pending. Hospital writeback is disabled; no database schema/procedure/role/ownership changes, live patient queries, external clinical inference or production operations occurred.

## Identity, entitlement and sessions

Standard ASP.NET Core JWT middleware validates issuer, audience, signature and expiration over HTTPS metadata. Configurable scheme and immutable subject claim are wired into the existing cookie/bearer selector and DoctorEmr policy. Missing trust configuration prevents secure-mode startup. Email/name-based subject configuration is rejected. There is no assumed hospital Entra tenant or invented institutional issuer/audience.

The protected configuration resolver requires one active, approved exact issuer/immutable-subject mapping to an opaque clinical UUID and allowed clinical role. It counts duplicates before filtering inactive rows, strips token-provided internal mapping claims and uses server-approved roles. Missing, ambiguous, inactive and unapproved mappings deny clinical access. The standalone clinical-record adapter still denies by default. No browser identity header, OP number, username, email or database credential establishes patient entitlement.

The existing EHIS subject/UHID/OP/exact-note interface remains in place. Empty/none or invalid access-view names can no longer disable it. A missing database view fails closed. Database-enforced mandatory entitlement and direct-DML restrictions remain separate unresolved DBA requirements.

Production cannot use Development login/bootstrap or local Development-issued cookies, including a correctly protected cookie. Cookie rejection happens before database validation. Existing Development workflows and CSRF middleware remain. Angular invalidation clears clinical data and pending work; old-session responses and 401s cannot refill or clear a later session. Real institutional SSO, refresh/logout/revocation and browser portal integration are not yet implemented/approved end to end.

## Ledger and processing resources

Outside Development, a hosted validator rejects missing, blank, malformed or obviously weak persistent primary keys. It never includes material in diagnostics. The existing AES-GCM v1 envelope, nonce/tag/AAD and SHA-256 derivation remain unchanged. Secondary historical keys remain decryptable. Tests verify ciphertext corruption/wrong key/wrong execution identity and recovery in a separate test process. No real encrypted production records or backup/replica recovery were tested; secret custody and rotation are operational blockers.

PDFs are admitted before parsing, validated for size/magic and passed over pipes to an owned subprocess. Page/text/output/concurrency/deadline limits reject unsupported input rather than truncate. Cancellation/timeout kills the owned process tree and awaits termination before releasing capacity. No caller path or clinical temporary file is used. The 64-bit worker applies and checks a default 256 MiB managed-heap limit; valid parsing also passed with 64 MiB. Inherited per-object-heap settings are removed so they cannot override that ceiling. This GC setting limits managed heap, not native allocations or total process working set; OS memory isolation and adversarial load qualification remain pending. The environment setting uses hexadecimal bytes as specified in [Microsoft's GC configuration documentation](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector#heap-hard-limit).

The signed-note worker remains explicitly disabled by default. Production activation requires institutional processing approval and a supported broker. Existing outbox/consumer idempotency, bounded retry and Foundry routing are reused. Broker settlement, multi-instance leases and durable crash recovery require real infrastructure tests.

## Privacy, exports and publication

Unicode name/label screening blocks recognized fictional multilingual identities before the provider call; supported Hindi/Tamil/Unicode cases and eponym/clinical negatives pass, including MR imaging. Case folding is confined to salutations so ordinary lower-case clinical terms do not become title-cased name matches. Source text and evidence offsets are not transformed. This finite heuristic is not comprehensive de-identification. A separately approved multilingual corpus and cloud-processing policy remain necessary.

Compact-to-audit references retain the exact existing SHA-256 definition and both JSON schemas. The authorized audit endpoint verifies reconstructed full-audit UTF-8 bytes against the requested reference; tampering produces explicit rejection. Cross-subject reference access remains denied. State changes return 409 instead of mismatched bytes; historical immutable byte retention is not implemented by this anchor.

Public Angular assets are served after HTTPS/security-header checks and before authentication so Production can load the UI; API routes retain authorization. Actual artifact checks prove clinical 401 and unknown API 404. Development settings, tests, tools, DB files and environment files are absent from publish. No TLS-verification bypass was added; the smoke client's ephemeral certificate is pinned only in its isolated test process.

## Actual security evidence

Security grouping in the final Release TRX: **56 total, 51 passed, 0 failed, 5 skipped**. It includes Stage6, new identity/access/database-safety/privacy/key suites, existing synthetic privacy and Foundry-only security tests. These overlapping groups are not additive to the complete suite. All 39 cases across the new remediation suites plus artifact smoke passed. The qualification script rejects missing prerequisites and actual mandatory skips.

NuGet direct/transitive advisory scan: exit 0, no vulnerable packages reported. npm audit: exit 0, 0 vulnerabilities. No dependency manifests or lockfiles changed. Scans report known advisories at execution time, not a guarantee against all vulnerabilities. Diff review found no added production credentials, authentication bypass, alternate runtime extraction provider or enabled hospital writer.
