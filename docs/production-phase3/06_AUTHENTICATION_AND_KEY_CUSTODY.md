# Authentication and production key custody

7 December 2026. Institutional integration and key custody are **BLOCKED**. Local security components are tested with synthetic trust, identities and keys; no institutional authority, clinician mapping or approval was invented.

## Authentication assessment

The existing standard ASP.NET Core JWT handler validates signatures, HTTPS metadata, issuer, audience, expiry and not-before. The protected issuer/immutable-subject resolver rejects missing, ambiguous or inactive mappings and strips unapproved role elevation. Development cookies/local sign-in remain isolated from Production; CSRF, secure cookie and session checks are preserved. Evidence: `RemediationIdentityTests`, `Phase2IdentityBoundaryTests`, `Stage6SecurityTests`, SQL session cases and the nine browser cases in [the final Release TRX](raw/qualification-release.trx) and [per-test evidence](PER_TEST_EVIDENCE.csv).

Doctor-only draft/edit/sign routes retain their explicit role checks; workspace/export routes retain DoctorEmr plus exact clinical-subject/record scope. No new authentication handler is registered in Production. Full institutional per-role acceptance, the legacy-policy role vocabulary, portal logout/refresh/revocation, real JWKS rotation and encounter synchronization remain **NOT VERIFIED**; the synthetic tests do not approve them. Relevant sources: [JWT/middleware](../../backend/Security/ClinicalApiSecurity.cs), [session/CSRF](../../backend/Emr/EmrAuth.cs), [mapping](../../backend/Security/ClinicalSubjectMapping.cs), and [route checks](../../backend/Emr/EmrEndpoints.cs).

The new local SQL contract additionally binds SESSION_USER's role OID to an active clinical subject. `p_subject` must match this protected binding, and the current five-column entitlement view must authorize the exact OP/note. Runtime cannot write the binding or SET ROLE to another clinician/writer/owner. This is **not** an institutional OIDC-to-database bridge. The current connection configuration supplies one login per configured connection; an institution-approved credential/delegation adapter and separate pools for different clinical principals are required before a multi-clinician Production rollout. Never reuse a single mapped login as authorization for every hospital clinician. Local loopback trust authentication proves PostgreSQL authorization mechanics, not Production credential authentication/TLS.

Required institutional contract: approved IdP/issuer/metadata/JWKS and rotation; audience/scheme/immutable claim; token/session delivery and lifetime; CSRF/origin/cookie deployment; official issuer-subject-to-clinical-subject mappings and roles; entitlement synchronization/revocation; authenticated database-principal provisioning, credential revocation and pool separation; per-role, patient/OP/note, export, logout and stale-browser staging acceptance. Foundry's Entra service authentication does not identify the clinician IdP. The institution must provide these inputs and acceptance evidence.

## Local encryption and recovery evidence

The ledger continues AES-GCM historical v1 ciphertext compatibility and primary-plus-secondary key decryption. Outside Development, missing/invalid persistent keys deny startup; there is no random-key fallback. Historical Development passphrase compatibility remains scoped to Development. Key material remains a protected configuration/secret-provider input and is not written to application defaults or packaged settings. Relevant code: [key validation](../../backend/Security/LedgerKeyConfiguration.cs), [ledger encryption](../../backend/Storage/InferenceExecutionLedger.cs).

`RemediationLedgerKeyTests`, `Phase2LedgerRecoveryTests` and `Phase2ProductionStartupTests` rerun historical/rotation, wrong-key, actual missing-key startup, encrypted SQL dump/restore and separate-application-process recovery. The native pg_dump/pg_restore test preserves ciphertext SHA-256 and uses explicit synthetic keys; private recovery-key inputs are deleted in finally. Receipts are retained under `raw/qualification-release-evidence/ledger-backup-*/receipt.json` and the corresponding Debug directory. Some isolated host/key cases remain synthetic; genuine SQL/process recovery does not establish a second physical host or institutional secret-manager custody.

Existing captured-log/privacy regressions reject source/clinical detail leakage. New database denials return generic messages and fingerprints/SQLSTATEs, with no plaintext source in adversarial receipts. Raw test logs contain synthetic test names and fixtures only. This is tested local behavior; deployment log access, scrubbing and retention remain owner acceptance items.

## Production key-custody acceptance checklist

- Security owner approves the key-management service, strong generated primary key, key identifiers and deployment identities; do not place actual keys in source, reports, ZIPs or command lines.
- Operations proves least-privilege secret access for the intended host identities and separates application configuration administration from key custody and recovery approval.
- Retain historical secondary keys under an approved retention policy; test old records before retiring any key. Prove rotation of new encryption to the primary without losing historical decryption.
- Two separately deployed hosts/replicas load the approved ring, decrypt controlled historical ciphertext, reject an incorrect ring and preserve exact audit bytes without new inference.
- Backup owners demonstrate encrypted database backup/restore plus independent key recovery, with explicit RPO/RTO, escrow/recovery ownership and audit events. Never bundle the recovery keys with the database backup.
- Prove startup/readiness denial for missing/unavailable keys and safe handling of secret-service outages, access revocation and restart.
- Approve audit access, rotation/change records, incident recovery, plaintext-log scanning and retention; retain signed/fingerprinted acceptance evidence.

All institutional checklist items remain **BLOCKED/NOT VERIFIED**. See [production gates](PRODUCTION_GATES.json); no PASS approval manifest has been fabricated.
