# Remediation baseline — 7 December 2026

Baseline commit: 51517814d8ea836762819821cb2b2a604d70c064, branch main. No tracked modifications existed. Eleven untracked Markdown reports under docs/production-audit were existing user work and are preserved. No AGENTS.md was found in repository discovery.

Repository discovery and the preceding audit trace two .NET 10 projects, an Angular 21 single-workspace application, minimal API registrations in Program/Emr/Workspace, PostgreSQL platform storage and a separate EHIS adapter, one registered Foundry extractor, a dormant signed-note hosted worker, and canonical compact/audit/FHIR/CSV export implementations. Detailed baseline paths, fingerprints, configuration and risks remain in docs/production-audit/11_AUDIT_COVERAGE_AND_TRACEABILITY.md. Relevant source, scripts, contracts, migrations, CI and audit findings were reviewed before edits. No hospital/prod service was contacted.

## Fresh baseline execution before source changes

| Command | Exit | Actual result |
|---|---:|---|
| dotnet --info | 0 | SDK 10.0.403, runtime 10.0.14 |
| dotnet restore AIExtraction.slnx --locked-mode | 0 | Both projects restored |
| dotnet build AIExtraction.slnx --no-restore | 0 | 0 warnings/errors |
| dotnet build AIExtraction.slnx -c Release --no-restore | 0 | 0 warnings/errors |
| dotnet test backend/tests/Apollo.Backend.Tests.csproj --no-restore | 1 | 406 total: 296 passed, 1 failed, 109 skipped |
| node --version / npm --version | 0 | Node 24.12.0 / npm 11.6.2 |
| npm ci (explicit online/prefer-offline install, no automatic fixes) | 0 | Locked installation succeeded |
| npm run build | 0 | Production build succeeded, initial 275.14 kB; workspace chunk 75.94 kB |
| npm test -- --watch=false | 0 | 97 tests across 3 files passed; existing jsdom Window.confirm diagnostic |

Failing baseline: EhisRecommendationTextTests.NoteEnvelope_ReturnsOnlyEnteredText(isJsonb: False), expected entered clinical text but received a serialized note envelope. No assertions were changed to hide it.

Execution ran outside sandbox subprocess restrictions. TEST_POSTGRES_CONNECTION, APOLLO_WORKSPACE_BROWSER, live Foundry/metadata/Service Bus and special fixture/evaluation opt-ins were absent or explicitly removed. Tests use isolated synthetic handlers/storage; database tests were not enabled. Evidence is retained under the temporary apollo-remediation-20261207 directory with baseline logs/TRX. No production database, hospital writeback, migration/seed or live inference was run.

Baseline dependencies are unchanged. The immediately preceding audit reported zero known NuGet/npm vulnerabilities; fresh scans will be repeated after remediation. Baseline publish was successful in that audit; a fresh post-change artifact is required here.

## Independently confirmed starting problems

- AccessView empty/none bypasses EHIS subject entitlement in application reads/writes (P0-001).
- Production session/clinical mapping integration is absent; the user confirms no approved institutional contract is available (P1-001). Implement secure extension points; institutional qualification remains blocked.
- Ledger key registration accepts blank key material and the protector uses an ephemeral process key (P1-002).
- Text-column note envelopes fail the executed regression (P1-003).
- Broker DI and hosted processing are unconditionally disabled (P1-004).
- Partial clinical status is deliberately hidden; session expiry leaves clinical state displayed (P2-003/004).
- PDF parsing lacks early page/text/time/admission bounds (P2-007).
- Privacy name patterns are ASCII/English oriented (P2-010).
- Compact audit references hash per-download volatile timestamps, so separate audit downloads cannot reproduce the hash (P2-011).
- CI lacks required disposable database/browser qualification and publish gates (P1-007).

Hospital direct-DML boundaries, effective privileges/signatures, platform SQL changes and production operations are explicitly excluded. They remain blockers even after application controls improve. No workstream will be called fully verified solely from a compilation or mock test.
