# Database authorization design

7 December 2026. Design recorded after reproducing the unchanged Phase 2 failure and before implementing remediation. Implementation and verification results will be recorded separately.

The disposable contract currently grants output-column UPDATE to a shared role, has no row policies, and accepts a caller UUID in the V2 routine. Column ACLs protect source fields but do not bind a mutation to a clinician. A caller-set GUC or SET ROLE on an administrative connection cannot establish that binding.

| Approach | Assessment |
|---|---|
| Revoke all UPDATE and expose one definer routine | Strong routine boundary, but the current application explicitly locks the note with SELECT FOR UPDATE before calling V2. Removing every UPDATE privilege prevents that supported lock workflow. A separate lock API would increase scope. Identity binding would still be required. |
| Row-level security alone | Enforces note scope independently of the application, but would still permit an authorized principal to bypass V2 and replace its output directly. Privileged owners/BYPASSRLS and insecure policy helpers require separate controls. |
| Restricted column ACLs + forced RLS + controlled V2 + mutation trigger | Selected for the disposable contract. Preserve the lock and exact-note interface. RLS constrains reads/locks/mutations; the trigger rejects direct runtime mutations, including on an entitled note. Only the separately owned, pinned V2 routine may update output. |

The trusted local binding is a protected server-side table mapping the authenticated PostgreSQL SESSION_USER role OID to one active clinical subject. It does not use current_user, p_subject, HTTP headers, usernames supplied in SQL, or caller-controlled session settings as identity. Runtime connections must actually authenticate as constrained LOGIN roles; tests will replace the previous administrative-login/role-options fixture shortcut. Connection pools remain bound to a single login. Production must supply institution-approved credential issuance, distinct clinical-principal connections and revocation; a shared multi-clinician login is incompatible with this contract and remains blocked.

The table owner, policy-helper owner and V2 owner are separate NOLOGIN, non-superuser, non-BYPASSRLS roles. Runtime roles have no membership in them. FORCE ROW LEVEL SECURITY subjects the table owner to policies; a genuine superuser can still administer/bypass PostgreSQL protections and is outside the runtime threat boundary. Helpers use fully qualified objects, a fixed pg_catalog/pg_temp search_path and revoked PUBLIC EXECUTE. Runtime cannot create objects in the protected schema or change policies, bindings, migration receipts or triggers.

The V2 routine retains native ID/timestamp types, exact source/version/conflict checks and transaction receipts. It must match the bound subject and exactly one existing ehis.apollo_clinical_access contract row. It locks the protected principal and matching entitlement rows until transaction completion, making revocation wait for an already authorized transaction; revocation committed first must deny the next operation. No undocumented active flags or hospital relationships are assumed. The local view must support row locking; unsupported institutional view definitions require a DBA-approved equivalent and must fail closed.

V0014 will be a new explicitly disposable hospital-contract migration, not a platform auto-migration. It will refuse unmarked/non-test databases, retain historical SQL unchanged, apply transactionally, record its checksum and support reapplication without changing clinical/audit data. No institutional database will be contacted or altered.

PostgreSQL behavior underlying this design is documented in [row security](https://www.postgresql.org/docs/18/ddl-rowsecurity.html), [safe definer functions](https://www.postgresql.org/docs/18/sql-createfunction.html), and [role/session identity](https://www.postgresql.org/docs/18/functions-info.html). Local tests must independently establish the actual claimed boundary; these references do not establish institutional approval.
