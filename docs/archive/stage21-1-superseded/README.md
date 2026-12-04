# Superseded Stage 21.1 Root Reports (Preserved Verbatim)

> **STATUS: SUPERSEDED ARCHIVE — DO NOT USE FOR RELEASE OR ACTIVATION DECISIONS.**

The three files in this folder were archived verbatim from the repository root with their original filenames and byte-identical contents preserved for audit traceability:

| Archived File | SHA-256 | Reason Superseded |
|---|---|---|
| `APOLLO_STAGE21_1_FINAL_HONEST_REPORT.md` | `c9ca390f37d552f9ebf723aa8e5067ed14fa43544ec38a84c6a5f9a3a6662cc3` | Incorrectly reported the `.NET 10` build environment as blocked due to a transient shell NuGet error and cited an older `12:28` TRX (`synthetic-cloud-gate.trx`, 31 tests). |
| `STAGE_21_1_COMPLETION_SUMMARY.md` | `04ae61397a2bb6e04df360d5e06c0afc3ef5ef568348d2708ec2be1baa882137` | Superseded interim summary lacking post-build Stage 21/21.1 TRX and assembly provenance. |
| `STAGE_21_1_HONEST_FINAL_STATUS.md` | `86eec20c83507b2fc9ad5f734c1bd87c751ccbe1818356a98478088197e8ef12` | Superseded interim status report preceding reconciliation of the verified `17:56` full regression run. |

## Authoritative Stage 21 / 21.1 Verification Evidence

Refer instead to:

- [APOLLO_STAGE21_1_VERIFIED_HANDOFF.md](../../APOLLO_STAGE21_1_VERIFIED_HANDOFF.md) — Authoritative reconciled Stage 21 / 21.1 provenance & handoff (**Classification: OFFLINE ENGINEERING VERIFIED — HOSPITAL PRODUCTION ACTIVATION BLOCKED**)
- [APOLLO_STAGE21_EHIS_PROCEDURE_INTEGRATION.md](../../APOLLO_STAGE21_EHIS_PROCEDURE_INTEGRATION.md) — Stage 21 EHIS stored-procedure integration engineering report
- [APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md](../../APOLLO_STAGE21_DBA_EXACT_NOTE_V2_PROPOSAL.md) — Formal DBA review proposal for `sp_update_opemrnotes_nlp_ai_extraction_v2`
- [stage21-full-regression.trx](../../stage21-evidence/trx/stage21-full-regression.trx) — Latest authoritative full offline regression TRX (`477 total, 463 passed, 0 failed, 14 skipped`)
