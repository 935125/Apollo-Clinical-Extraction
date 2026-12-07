# APOLLO-P0-002 root cause

**Confirmed before remediation; PASS only in the remediated local deployment contract.** Institutionally deployed database authorization is still NOT VERIFIED.

The previous hardening proposal revoked broad DML but granted UPDATE on ai_extraction_fields and updateddate to the shared role. V2 ran as SECURITY INVOKER, so it needed those rights; the application also used SELECT FOR UPDATE before CALL. Neither column ACLs nor application/procedure checks prevented that same role from issuing an UPDATE directly. No row-level policy authenticated a clinical subject at the database boundary. A caller UUID and an optional entitlement-view check could not establish that identity independently.

The unchanged reproduction removed entitlement for synthetic note 3, connected as the fixture role and directly set output/timestamp. It changed one row with no application/procedure guard. Source text and unrelated rows stayed intact, which did not make the unauthorized mutation safe. Evidence: [failed reproduction](raw/phase2-reproduction.trx), `raw/reproduction-evidence/direct-dml-boundary.json`, and the preserved original [test](../../backend/tests/Phase2DatabaseBoundaryTests.cs).

The old fixture also authenticated with administrative credentials and an initial role option, checking only current_user. A connection could not be accepted as an independently constrained clinician login on that basis. Phase 3 fixtures now authenticate as actual nonprivileged LOGIN roles, require current_user=SESSION_USER, and prove SET ROLE/SESSION AUTHORIZATION restrictions. Loopback trust is explicitly not Production authentication proof.

The chosen correction combines database-principal binding, forced RLS, a narrowly owned/pinned definer and a trigger that prevents runtime direct output mutation. Merely switching V2 to SECURITY DEFINER would have left an untrusted p_subject and ownership/search_path/EXECUTE hazards; the new boundary verifies all of those relevant controls. Caller GUCs and temporary objects are not identity.

Actual final receipts show direct unauthorized writes affect zero rows or raise 42501 with unchanged before/after SHA-256. Direct writes to an entitled row raise 42501; authorized V2 returns Saved/one row. Both application and V2 can be bypassed by the raw SQL probes without bypassing the database controls. Revocation locks, pool reuse, source/audit integrity and constrained-role checks pass. See [adversarial verification](05_ADVERSARIAL_SQL_VERIFICATION.md) and [design/limits](03_DATABASE_AUTHORIZATION_DESIGN.md).

The historical hospital proposal scripts remain unchanged. The new V0014 refuses institutional targets and is not a production deployment approval. Actual hospital effective ACLs, owner/membership/default privilege policy, view definition/locking and authenticated subject delegation need independent DBA/institutional acceptance before this issue can be closed for Production.
