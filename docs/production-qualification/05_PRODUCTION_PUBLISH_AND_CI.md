# Production artifact, CI and dependency verification

The final copied candidate is a framework-dependent .NET Release application containing the Angular production bundle. Its exact directory, ZIP path/SHA-256, every file hash and tested assembly match are recorded in `verification-evidence.json`. It is a review candidate, not a deployed or Production-approved application.

Clean Debug/Release builds and locked restore pass with zero warnings/errors. Angular production build and clean isolated npm ci pass, and dependency manifests/lockfiles are unchanged. NuGet direct/transitive advisory scan and npm audit exit 0 with no known vulnerabilities reported. Known-advisory absence is not a claim of universal security.

## Actual candidate checks

The candidate has 55 files, including runtime dependencies, built HTML/JS/CSS/logo/favicon, `appsettings.json` and host configuration. Required Npgsql/Azure Identity/JWT assemblies and assets were inventoried. No Development settings, nested bin/obj/dist trees, tests, tools, database-source files, logs or `.env` were included. Existing embedded schemas/migrations remain for compatibility and do not authorize database execution.

Two actual process tests run the copied candidate with inherited service configuration cleared, Production environment, synthetic trust/Foundry/key settings, writeback/worker disabled and an ephemeral pinned localhost HTTPS certificate. No institutional database, identity or inference service is contacted.

| Check | Actual result |
|---|---|
| HTTPS liveness | 200 |
| Root Angular HTML and referenced JavaScript | 200 |
| SPA deep link | 200 HTML |
| Unknown API route | 404 |
| Unauthenticated clinical profile | 401 |
| Production dev-session endpoint | 403; Development shortcut disabled |
| Security response headers | no-store, nosniff, no-referrer asserted |
| Readiness without clinical/store prerequisites | 503; liveness remains available |
| Missing trusted authority | Actual process exits nonzero with expected configuration error |
| Missing audience | Actual process exits nonzero with expected configuration error |
| Missing persistent ledger key | Actual process exits nonzero with expected key-validation error |
| Missing signing keys / future not-before | Standard JWT handler denies 401 in isolated Production-like tests; institutional JWKS/key rotation remains unverified |

Development-only routes are denied in Production, not removed from the supported application. No test authentication provider is compiled/registered as a Production provider. Test-generated keys/certificates are explicit synthetic process inputs, not a runtime ephemeral-key fallback.

## Candidate integrity and staging limitation

An earlier publish staging folder was later observed incomplete after subsequent tool/build work, although startup checks had passed earlier. The exact mutating operation was not conclusively established. That folder is not retained as the promotion artifact.

The final publication uses fresh staging and a separate complete candidate copy outside subsequent build-output tracking. Its backend DLL hash matches the application assembly used in the complete real-SQL regression; its assets match the final Angular output. Every candidate file hash was captured before and after the two actual startup tests and remained identical. The ZIP is created from that inventory and hashed. Promotion must use that verified immutable artifact after all release blockers are cleared, not an intermediate output folder.

Workspace review copies are retained in the ignored `dist/production-qualification/20261207-114750/` directory: [candidate ZIP](../../dist/production-qualification/20261207-114750/Apollo-text-release-candidate.zip) and [raw evidence ZIP](../../dist/production-qualification/20261207-114750/Qualification-raw-evidence.zip). The latter contains 52 selected raw files plus their hash manifest; database data files, credentials, recovery-key inputs and private certificates are excluded. Both archive hashes are recorded under `localReviewArtifacts` in `verification-evidence.json`. The candidate SHA-256 is `4b2ab714ac8e80a889936d0e105029c1c646d5d322d69d1901a60940fd33c0c4`.

## CI status

The release job now targets pgvector/PostgreSQL 18, matching the native qualification and the baseline SQL's PostgreSQL 18 features. Matching pg_dump/pg_restore clients are configured through the [official PostgreSQL Ubuntu repository procedure](https://www.postgresql.org/download/linux/ubuntu/). The workflow parses as YAML; hosted Linux execution is **NOT VERIFIED** because no commit/push/remote dispatch was performed.

The job runs the explicit text-release filter. It provisions only its disposable loopback service, marker and synthetic role, builds Angular/backend, publishes, executes mandatory SQL/browser/process tests and retains evidence. The guard runs even after a prior failure, rejects failed/unexpected-skipped tests, requires the named independent direct-DML control, and requires the recovery/migration/readiness/startup suites. Two actual negative checks demonstrate rejection of the real failed SQL control and a partial result file omitting it. The current candidate fails release qualification; the guard does not waive that failure.

The repository's separate PostgreSQL 18 Compose mount remains an unresolved infrastructure compatibility item. The official image changed its volume/PGDATA layout in version 18; see [the official image documentation](https://hub.docker.com/_/postgres?tab=description). Docker is unavailable locally, and silently remapping an existing volume risks its data. No container was deployed or existing volume moved; an owner-approved backup/migration/restore exercise is required.
