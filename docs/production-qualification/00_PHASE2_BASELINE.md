# Phase 2 baseline

7 December 2026. Baseline commit: `51517814d8ea836762819821cb2b2a604d70c064` on main. Phase 1 changes remain uncommitted: 34 modified tracked files and 40 untracked files, including the 11 original audit reports and 29 remediation files. None were reverted. A pre-change SHA-256 inventory of all 269 tracked/nonignored files and Git status is retained in the Phase 2 temporary evidence directory identified by `%TEMP%\apollo-phase2-root.txt`.

The complete existing repository inventory and prior audit/remediation reports were reviewed, with focused reinspection of authentication, EHIS authorization, migration SQL/runner, worker/outbox, persistence/ledger, export/browser tests, configuration and deployment entry points. Existing PDF implementations are preserved and excluded from this release qualification.

Before application source changes: locked restore and Debug/Release builds passed using `-p:BaseOutputPath=dist/` to avoid a running Development server's output locks. The text-release regression filter is `FullyQualifiedName!~Pdf&DisplayName!~pdf: True&DisplayName!~isPdf: True`. This is an explicit PDF scope exclusion, not infrastructure-skipped tests or suppression of a failing assertion.

| Initial check | Actual result | Classification / limitation |
|---|---|---|
| Backend Release text-scope regression | 439 total, 332 passed, 0 failed, 107 skipped | Synthetic API/storage/identity verification plus actual local artifact process checks; SQL/browser/live prerequisites initially absent |
| Frontend initial npm ci | Failed with Windows EPERM unlinking esbuild held by the running Development server | Environment failure; subsequent initial build/tests/browser could not find removed dependencies |
| Dependency restoration | npm install restored the existing graph; package-lock SHA unchanged | No dependency upgrade or manifest edit; running user processes retained |
| Frontend restored production build | Exit 0 | Actual Angular build |
| Frontend restored unit tests | 104 passed, 0 failed, 0 skipped | Isolated Angular testing |
| Existing restored Chromium safety scenario | Exit 0 | Real browser with synthetic route handlers, not EHIS qualification |

All initial failures and restored runs are retained separately. No tests or Production configuration were changed to obtain these results.

Infrastructure discovery found PostgreSQL 18.7 portable binaries and pgvector. Phase 2 provisions a brand-new loopback-only temporary cluster, verifies its actual data directory before creating `cx_audit_test_phase2`, marks it disposable, and uses only generated fixture schemas/roles and synthetic records. This is separate from both configured platform and hospital connections. It is not institutional deployment or Production authentication qualification.

Local protected configuration contains Foundry API-key settings but no institutional Security authority/audience/mapping contract. No credentials or configured clinical records were printed or accessed. Foundry live testing will be limited to the newly authorized synthetic probe. Dedicated test Service Bus configuration and approved institutional identity remain dependencies until evidence proves otherwise.

Outstanding starting items: genuine SQL and PostgreSQL-backed browser execution; exact-note/direct-DML boundaries; migration ordering/transaction ownership; physical database separation/readiness; durable SQL worker/recovery and key restore; actual Foundry authentication; official identity/subject mapping and portal lifecycle; clinical corpus/governance acceptance; immutable export reference and actual browser download checks; fresh Production publication. Detailed Phase 1 blockers remain historical evidence, not a claim that Phase 2 has already verified them.
