# Production package and integrity

**PASS for the local review package; Production promotion BLOCKED.** A separately copied candidate was produced only after complete local SQL/browser qualification passed. It is framework-dependent .NET 10 with the Angular production bundle, not a self-contained runtime or deployed service.

The candidate has 55 files. All file hashes were captured, the actual copied process passed two checks, every hash remained unchanged, and its backend DLL matches the application assembly in the complete Release regression output. All 38 runtime assembly entries declared in deps.json are present. Root settings/runtime files, all Angular JS/CSS/index/logo/favicon assets and host files were inventoried. Development settings, test assemblies/providers, nested tools/database files and private certificates are absent. The backend includes Development routes for compatibility; those shortcuts return 403 in Production, rather than being enabled or silently removed.

| Actual copied-process check | Result |
|---|---|
| Pinned ephemeral localhost HTTPS / liveness | 200 |
| Angular root, referenced JavaScript and SPA deep link | 200 |
| Unknown API route | 404 |
| Anonymous clinical identity route | 401 |
| Production Development-session route | 403 |
| no-store / nosniff / no-referrer headers | Asserted |
| Missing institutional/store prerequisites | Readiness 503, liveness remains available |
| Missing trust / audience / persistent key | Three actual invalid process starts exit nonzero |

Evidence: [candidate TRX](raw/candidate-artifact.trx), [complete inventory](raw/qualification-manifest.json), [integrity receipt](raw/candidate-integrity.json). The hosts clear inherited service configuration, use explicit synthetic trust/provider/key settings and pinned ephemeral TLS, and do not contact institutional services or execute inference. No real deployment certificate, identity authority or key custody is thereby approved.

[Review candidate ZIP](../../dist/phase3-evidence/20261207-072449/Apollo-Phase3-local-review-candidate.zip) SHA-256:

`535bdd837944e58f0726a5692c2c73898a97a801ff22926c34f6e7947c2b827c`

The ZIP contains exactly the 55 inventoried application files. Use this copied artifact for review, not an intermediate MSBuild output directory. The final V0014 script SHA-256 is `d41523288b94491262384339db6179600fbf9e93b4e572eb6c9d3d9e084158d1`; it is separate disposable-contract evidence and is not an institutional deployment script or automatic startup migration.

## Release guard

The guard defaults to ProductionPromotion. LocalQualification is explicit and only reports local evidence. It requires all 448 mandatory exact test IDs, rejects failures/unexpected skips/duplicate or absent required cases, compares every candidate file with the manifest, requires declared runtime/frontend assets, matches the tested backend assembly and requires the V0014 receipt/checksum. The manifest is bound to the exact qualifying TRX. The 30 actual guard cases reject omission of each original/new security control, skipped security, bad assembly/file/dependency inventories, missing/wrong migration evidence, unavailable external evidence and failed-test candidate creation. The missing-dependency test uses a separate synthetic copy and removes Npgsql from both disk and the claimed inventory; declared dependencies still force denial. The original candidate is never mutated.

[Final guard receipts](raw/guard-verification-results.json) prove local PASS and Production/writeback BLOCKED. No synthetic PASS institution approval was supplied. External gates require PASS, approval reference and a fingerprinted evidence file; the release authority must validate authenticity, scope, currency and binding to the real deployment. JSON presence/hash checks are not an identity of the institution or a replacement for approval. No deployment is performed by these scripts.

The CI source now creates/preserves the candidate manifest, runs local validation, then fails promotion on the unresolved [external gates](PRODUCTION_GATES.json). Workflow YAML/PowerShell parse verification is local only. Hosted Linux CI, branch protection, container persistence/upgrade, production TLS/readiness and institutional migration execution are **NOT VERIFIED**. Docker is unavailable locally; no volume was moved. The final promotion must revalidate actual deployment configuration, including separate explicit writeback approval if enabled. Current packaged worker/writeback defaults remain disabled.
