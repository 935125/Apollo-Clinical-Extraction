# Independent adversarial SQL verification

**PASS in the disposable deployment contract; actual institutional deployment NOT VERIFIED.** Final Debug and Release each execute all 15 new security methods and all 103 mandatory disposable SQL cases with zero failures/skips. Actual constrained database LOGINs run the attack commands. Administrative connections only arrange/inspect the uniquely owned synthetic fixtures; no tested runtime identity is an owner, superuser or privileged member.

The unchanged critical test first failed before remediation, then passed with V0014 installed. See [original reproduction](raw/phase2-reproduction.trx), [final Release](raw/qualification-release.trx), [exact case records](PER_TEST_EVIDENCE.csv), and [sanitized individual SQL receipts](raw/qualification-release-evidence/adversarial-sql/). The fresh native catalog is in [effective-security-catalog.json](raw/effective-security-catalog.json); it records roles, owners, direct column/table ACLs, memberships, PUBLIC/default privileges, policies, routine security modes/search_path and definition hashes.

| Adversarial boundary | Actual result | Evidence |
|---|---|---|
| Authorized exact-note V2 commit | Saved, affected_rows=1; source, neighbors and original platform audit/output hash preserved | `authorized-v2-commit.json`; passing authorized workflow/precision cases |
| Direct output UPDATE on an entitled note | 42501; trigger rejects routine bypass | `entitled-direct-overwrite.json` |
| Unassigned/revoked/cross-encounter/cross-clinician UPDATE | Zero rows where RLS filters scope; before/after fingerprints equal | Original critical assertion; `revoked-encounter-update.json`, `cross-clinician-1.json`, `cross-clinician-3.json` |
| Cross-clinician note and entitlement-view SELECT | Zero foreign rows under both actual logins | `CrossClinicianSelectViewAndUpdate_AreFilteredUnderSeparateActualLogins` |
| INSERT / DELETE / TRUNCATE | 42501; no clinical row changes | `direct-insert.json`, `direct-delete.json`, `direct-truncate.json` |
| Source UPDATE, including after an erroneous extra column grant | 42501, unchanged source/record hashes | `source-column-update.json`, `source-trigger-defense-after-erroneous-grant.json` |
| Missing/inactive principal and ambiguous/revoked entitlement | Zero writable rows; missing binding also returns no source rows | `missing-principal-update.json`, `inactive-principal-update.json`, `ambiguous-entitlement-update.json` |
| Caller GUC, temporary object/search_path and p_subject spoof | Direct CALL returns Rejected/0; state unchanged | `identity-context-spoof.json` |
| SET ROLE to writer/owner/guard/other clinician, SESSION AUTHORIZATION and self-granted membership | 42501 | `set-role-*.json`, `set-role-other-clinician.json`, `set-session-authorization.json`, `grant-privileged-membership.json` |
| Disable RLS/trigger, replication trigger bypass and row_security=off | 42501; state unchanged | `disable-rls.json`, `disable-trigger.json`, `replication-trigger-bypass.json`, `row-security-off-bypass.json` |
| Binding/receipt mutation and protected-schema function creation | 42501 | `change-binding.json`, `change-migration-receipt.json`, `create-shadow-function.json` |
| Pool reuse and identity leakage | Same physical backend reused; caller GUC reset; bound login unchanged; subsequent revocation observed | `connection-pool-reuse.json` |
| Authorized write then transaction rollback | Routine initially reports 1; complete note-table fingerprint returns exactly to before value | `approved-rollback.json` |
| Concurrent entitlement/principal revocation | Both attempts time out 55P03 while approved transaction holds FOR SHARE; after rollback/revocation next V2 call rejects 0 | `concurrent-entitlement-revocation.json`; passing method also asserts protected-principal lock |
| Missing entitlement view | 42P01, fail closed; no restoration of optional-view bypass | `missing-view-direct-sql.json` |
| Force RLS owner behavior, memberships and PUBLIC EXECUTE | Owner subject to policies; runtime memberships=0; owner/guard/writer NOLOGIN/nonprivileged; no installed routine PUBLIC EXECUTE | `effective-role-and-rls-catalog.json`, native catalog |
| Migration version/control drift and checksum mismatch | Application rejects missing V0014/disabled RLS/disabled guard; reapply with wrong checksum fails P0001 | `application-denial-*.json`, `migration-checksum-mismatch.json` |
| Migration reapplication | Three applications, one immutable version receipt, unchanged clinical data and pinned routine | `v0014-reapplication.json` |
| Fresh original migrations + final V0014 install/reapply | All original 13 scripts and final security script exit 0 on a second empty owned database | `raw/final-bootstrap-results.json` |
| Migration scope mistakes | Native psql 42501 on wildcard-like database name and unmarked newly owned database | `raw/final-native-sql-results.json`, denial logs |
| Native independent runtime UPDATE | Actual psql 42501 before and after server recovery | `raw/final-native-denied-update.log`, `raw/post-restart-denied-update.log` |
| Crash/restart preservation | New server start time; committed source/migration/binding/RLS state preserved; direct DML still denied; cluster stopped | `raw/postgres-restart-receipt.json` |

SQLSTATE NULL in a zero-row receipt means PostgreSQL completed the statement and RLS filtered all targets. For exception receipts, PostgreSQL does not return an affected-row count: the probe's retained 0 is its initialized client value, not an invented server ROW_COUNT. Unchanged complete-record SHA-256 establishes no mutation. Saved/1 and zero-row successful statements report actual routine/command counts.

One actual entitled-note denial records SQLSTATE `42501` and equal before/after SHA-256 `97f00362ff90b1562167c6f1e5df53fea0f1cf691cf0837dc189ec3e727cbf93`. One foreign-note UPDATE completes with SQLSTATE NULL and affected rows `0`, with equal before/after SHA-256 `9a0c96bea5f241bdb3181a020c08f2505a29ee773c7dfb7967de6b70ef4f8dcc`. Other actual values remain in their individual receipts; no fixed hash has been substituted across fixtures.

## Scope and limits

Authenticated PostgreSQL role OIDs are trusted local context; caller GUCs/UUIDs are not. Trust authentication on the isolated loopback cluster does not prove institutional credential security. The current static connection configuration is not a multi-clinician credential issuer. Production binding/delegation and separate pools remain BLOCKED.

The contract uses the known five-column entitlement view and an updatable/row-lockable local view implementation. Locks serialize deletion/update of existing matching entitlement and principal rows with the approved transaction. Institutional view shapes, phantom/duplicate insertion policy, higher isolation behavior, latency/lock ordering and operational revocation semantics require DBA acceptance; these tests do not claim arbitrary hospital views or failover topologies are supported. A privileged administrator can change/disable PostgreSQL protections and is outside the constrained-runtime threat boundary.

Only local synthetic contracts changed. Historical hospital SQL remains unmodified and is not retrospectively qualified. The fixture migration is explicitly restricted and cannot be promoted as an approved hospital deployment.
