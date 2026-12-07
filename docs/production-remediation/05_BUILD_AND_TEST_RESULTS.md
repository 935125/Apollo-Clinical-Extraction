# Build and test results

7 December 2026, Windows x64. SDK 10.0.403/runtime 10.0.14, Node 24.12.0/npm 11.6.2. Raw logs, baseline/final TRX and isolated publish directories are under `%TEMP%\apollo-remediation-20261207`; structured counts/fingerprints are retained in `verification-evidence.json`. All final backend logs were refreshed after the PDF heap-limit and MR-imaging privacy false-positive corrections. The last run adds `-p:BaseOutputPath=dist/` to backend clean/restore/build/test/publish commands, using separate ignored backend/test output folders because a running local Development server locked the default Debug executable. That server was left running; its configuration was not read or changed.

| Command / suite | Exit | Total | Passed | Failed | Skipped | Result / limitation |
|---|---:|---:|---:|---:|---:|---|
| dotnet clean AIExtraction.slnx -c Debug / Release | 0 each | n/a | n/a | n/a | n/a | Build outputs cleaned; no repository/data deletion |
| dotnet restore AIExtraction.slnx --locked-mode | 0 | n/a | n/a | n/a | n/a | Both projects restored |
| dotnet build AIExtraction.slnx --no-restore | 0 | n/a | n/a | n/a | n/a | Debug: 0 warnings, 0 errors |
| dotnet build AIExtraction.slnx -c Release --no-restore | 0 | n/a | n/a | n/a | n/a | Release: 0 warnings, 0 errors |
| Backend full Debug, --no-build | 0 | 451 | 342 | 0 | 109 | Includes actual Production artifact test |
| Backend full Release, --no-build | 0 | 451 | 342 | 0 | 109 | Includes actual Production artifact test |
| New remediation suites + artifact (subset of Release) | 0 | 39 | 39 | 0 | 0 | Isolated code/process verification |
| Security grouping (subset of Release) | 0 | 56 | 51 | 0 | 5 | Stage6, new identity/access/key/privacy/database-safety and existing privacy/Foundry security |
| Export grouping (subset of Release) | 0 | 40 | 37 | 0 | 3 | Compact, Stage19 and exact audit reference; SQL cases skipped |
| Database integration (subset of each full run) | not enabled | 83 | 0 | 0 | 83 | No approved disposable TEST_POSTGRES_CONNECTION |
| PostgreSQL-backed browser (subset of each full run) | not enabled | 9 | 0 | 0 | 9 | Database prerequisite absent; no false pass |
| Optional live/archived/evaluation/setup (subset) | not enabled | 17 | 0 | 0 | 17 | Explicit opt-ins/approved data/services absent |
| npm ci --offline=false --fetch-retries=0 --fetch-timeout=15000 | 0 | n/a | n/a | n/a | n/a | Locked installation; explicit override for workstation offline default |
| npm run build | 0 | n/a | n/a | n/a | n/a | Initial 275.88 kB; workspace lazy chunk 78.91 kB |
| npm test -- --watch=false | 0 | 104 | 104 | 0 | 0 | Four files; baseline jsdom Window.confirm diagnostic remains |
| Isolated Chromium production-bundle safety scenario | 0 | 1 | 1 | 0 | 0 | Actual browser with synthetic route handlers; partial/empty/401 DOM cleanup |
| Production publish | 0 | n/a | n/a | n/a | n/a | Fresh external temporary directory, Angular built first |
| Published HTTPS smoke (within each full backend run) | 0 | 1 | 1 | 0 | 0 | Liveness, HTML, JS, SPA deep link, API authorization and 404 |
| Release-gate negative checks | 0 | 2 | 2 | 0 | 0 | Script rejects missing prerequisites and actual TRX containing mandatory skips |
| NuGet vulnerable direct/transitive package scan | 0 | n/a | n/a | n/a | n/a | No known vulnerable packages reported |
| npm audit --json --offline=false | 0 | n/a | n/a | n/a | n/a | 0 known vulnerabilities |
| git diff --check | 0 | n/a | n/a | n/a | n/a | No whitespace errors; Git line-ending normalization notices are not compiler warnings |

Subset test groups overlap; do not sum them. The browser/guard scenario counts describe standalone invocations, not additional xUnit cases. Full suite total is 451 per configuration, not 902 unique tests.

Baseline backend: 406 total / 296 passed / 1 failed / 109 skipped. Final: 451 / 342 / 0 / 109. Baseline Angular: 97 passed across three files; final 104 across four. Original compiler errors/warnings were both zero and remain zero. The baseline failing text-envelope assertion now passes. One previously passing unsafe metadata-as-clinical-text theory was replaced with explicit rejection coverage, and one skipped no-entitlement success test was replaced with a fail-closed case; 46 newly named cases pass.

Intermediate verification found a new MR-imaging name-screen false positive, test harness compile/import mistakes and obsolete selectors; they were corrected before final runs. The first actual Production artifact smoke failed because public JS assets were blocked by fallback authorization. The middleware correction passed targeted security checks, publication and both final complete suites. An intermediate default-output rebuild also failed with Windows file-lock copy warnings/errors while the Development server was running; isolated output folders resolved that environmental conflict. The isolated-output artifact inspection exposed nested old build trees with Development settings; explicit project exclusions and recursive artifact assertions corrected this additional packaging defect. Final builds have zero warnings/errors. Intermediate failures are not represented as successful evidence.

No live hospital/Foundry/Service Bus opt-ins were enabled. No local bundled PostgreSQL cluster was started. No production connection, migration or seed command was executed. CI configuration and syntax-reviewed SQL/browser tests are not claimed as executed CI qualification. The 92 mandatory database/browser skips remain release blockers; the guard intentionally rejects this local TRX as full qualification evidence.
