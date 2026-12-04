# Apollo Stage 19 — Structured export implementation

Verified on 1 December 2026. All generated examples and screenshots use the isolated synthetic PostgreSQL/HTTP harness. No live Foundry request was made for implementation or verification. The model label and token counts in browser examples come from the deterministic HTTP test double; they are not evidence of live model performance.

## Delivered behavior

The Extracted Results card has one compact green **Extract** button with JSON, FHIR and CSV options. Angular CDK Menu supplies keyboard navigation, focus restoration, outside-click closing, Escape and touch support. The menu is closed initially and aligns with the right side of the button. All five clinical accordions remain collapsed initially. Downloading includes their contents without opening them.

Downloads require a saved, source-bound result and server-granted export permission. Requests carry identifiers and source version/hash only. The frontend does not construct clinical export data. It prevents duplicate downloads, cancels obsolete requests after patient/OP changes, displays safe feedback and revokes object URLs.

## Implementation and source audit

The initial database audit found `provider_metadata`, `recommendations_json` and `recommendation_coverage_json` present, with migration V0011 installed. Four of 91 extraction rows contained recommendation bundles at that point. A later pre-migration check found 92 rows; local application activity occurred during development. V0012 retained all 92 rows and left their snapshot column null. No legacy clinical data were rewritten or inferred during migration.

The existing standard repository read can infer legacy terminology, provenance and investigation results. Exports use a separate `GetPersistedExportAsync` path that disables those read-time enrichments. Legacy JSONB and original relational fields are retained in `persistedData.storage`, including fields unknown to the current DTO. Unsupported categories remain **null**, with null category counts and explicit limitations. An empty array means that category was captured and has no items.

V0012 adds `extraction_runs.export_snapshot_json` and `clinical_export_audit`. New extraction saves write the exact response snapshot with the parent and child rows in the same transaction. The immutable snapshot is never reconstructed by an export request. Original JSON remains available in `persistedData.snapshot`; separately stored quarantine records and current entity-review audit records are included. Review corrections are not silently applied to immutable clinical facts.

Historical extraction IDs are supported when their complete persisted source binding matches. Records without an authoritative source identity cannot safely be associated with a patient/OP and are denied.

| Layer | Implementation |
|---|---|
| Canonical projection | `backend/Exports/ClinicalExportProjection.cs` |
| JSON Schema, FHIR and CSV serialization/consistency checks | `backend/Exports/ClinicalExportFormats.cs` |
| Authorization, policy, headers, limits and audit | `backend/Exports/ClinicalExportEndpoint.cs` |
| Persisted source and exact snapshot access | `backend/Storage/SqlExtractionRepository.cs` |
| Formal export schema | `backend/contracts/exports/clinical-extraction.export.v1.schema.json` |
| Additive migration | `backend/db/platform/migrations/V0012__structured_exports.sql` |
| Download API client and menu | `frontend/src/app/workspace/` |
| Backend acceptance tests | `backend/tests/Stage19ExportTests.cs` |
| Browser verification | `frontend/e2e/stage19-exports-e2e.mjs` |

## Canonical contract and validation

All formats follow: **authorized persisted extraction → canonical projection → schema/consistency validation → serialization → renewed authorization → audit → attachment**.

The contract version is `apollo.clinical-extraction.export.v1`. It includes source UHID/OP/note/hash/version, extraction and original completion status, export timestamp, actual saved execution provenance, all five categories, evidence, verification, coverage, validation findings, safety alerts, review records, quarantine data and limitations. Clinical assertions and machine verification are separate fields. `requiresClinicalReview` remains true; exports do not confer clinical approval.

Entity identifiers use RFC 4122 UUIDv5 names derived from extraction identity, category, canonical persisted attributes and a duplicate occurrence index. Source/payload integrity hashes use SHA-256. Relational row ordering does not change identities. Regimen attributes stay within one entity. Identical persisted duplicate items receive distinct stable occurrence identities and a review finding; they are not silently discarded.

JsonSchema.Net validates the embedded Draft 2020-12 schema before any format is returned. It enforces required properties, closed canonical object structures, category discriminators, category-specific name/instruction requirements, quantities, nullable fields, verification statuses, evidence offsets and UUID/date-time formats. Original storage/provenance objects deliberately retain unknown fields. Separate consistency checks enforce source binding, category counts, unique IDs, assertions and unchanged evidence.

Quantities use invariant decimal serialization only when the complete saved expression can be represented exactly. An explicit separately saved dose unit is retained. Product strength is never copied into dose. Expressions such as `125 mg/5 mL`, composite regimens and values exceeding exact decimal precision remain verbatim source text. Regimen components, attribute evidence and relationship links remain structured in `persistedAttributes`. No unit conversions or month-to-day conversions are performed. Missing canonical values use null, never UI underscores.

Evidence is rechecked against the authorized source using zero-based, end-exclusive UTF-16 offsets. Missing/mismatched evidence produces review status rather than repaired quotes or invented positions. Additional, attribute and regimen-component evidence references are checked too. Original verification and stored attributes remain available separately.

## FHIR R4 mapping and limits

The exporter creates an actual R4 collection Bundle using stable `urn:uuid:` references. It does not reuse the older generic FHIR mapper.

| Saved meaning | Export representation |
|---|---|
| Patient association | Patient with documented UHID identifier only |
| Exact canonical projection and source identity | DocumentReference with JSON attachment and source-identity extension |
| Source-verified continued/current medication | MedicationStatement, without asserting a signed prescription |
| Historical medication | MedicationStatement with unknown status, rather than invented course completion |
| Documented stop/hold | MedicationStatement stopped/on-hold when source verification supports it |
| MRI report reviewed | DiagnosticReport, status unknown, without invented result or new request |
| Verified follow-up, care and miscellaneous recommendation | Draft CarePlan proposal, with original condition/evidence/attributes |
| Unsafe/ambiguous native mapping, allergy assertion or unestablished order intent | Basic describing a machine extraction assertion requiring interpretation, with an explicit semantic mapping limitation |
| Export activity | Provenance identifying serialization by the platform; no invented clinician attestation |

Every entity carries its full canonical entity JSON and an actual reference to the source DocumentReference. The attachment retains the complete canonical projection. No Procedure, fabricated Observation, unconditional S1 intervention or executable request is created by this mapping. Missing patient demographics, encounter dates, order signing and clinician approval are omitted.

Firely `Hl7.Fhir.R4` 6.4.0 parses and validates the R4 model, primitive formats, required fields, types and model-expressible resource constraints. Additional checks resolve every reference, reject duplicate resource identities and compare the complete exported entity set with the canonical projection. This is **structural R4 validation plus local consistency checks**, not full FHIRPath/profile/terminology-server validation or national interoperability certification. Custom extension/identifier URIs use the documented private `https://apollo.example/` namespace; an institution should govern that namespace and publish extension definitions before external interoperability deployment.

FHIR retains data through extensions and the canonical attachment; this is not a claim that all original clinical meaning has a native FHIR resource equivalent. Proposal mappings do not establish that a recommendation was ordered or carried out. The original source interpretation and partial verification remain visible.

References: [HL7 R4 Bundle](https://hl7.org/fhir/R4/bundle.html), [MedicationStatement](https://hl7.org/fhir/R4/medicationstatement.html), [Basic scope and limitations](https://hl7.org/fhir/R4/basic.html), [Firely model validation](https://docs.fire.ly/projects/Firely-NET-SDK/en/latest/validation/poco-validation.html), [JsonSchema.Net](https://docs.json-everything.net/schema/basics/).

## CSV contract

The UTF-8 BOM CSV uses RFC 4180 quoting, doubled quotes and CRLF records. It preserves Unicode and embedded line breaks. Cells beginning with formula-significant characters, including whitespace-prefixed formulas and leading control characters, are prefixed with an apostrophe. Original content is retained in canonical entity JSON.

The consistent 25-column schema includes extraction/UHID/OP/note/category/entity identity, name/instruction, strength/dose/route/frequency/duration/timing/condition, assertion, verification, evidence quote/offsets, source hash/version, record type, canonical entity JSON and export manifest JSON. Null clinical values produce empty cells. Every `clinical_entity` row represents exactly one saved item; multiple regimen attributes do not produce extra rows.

The first clinical row carries the export manifest; later rows leave that column empty to keep file growth linear in the number of entities. The manifest retains category support/counts, provenance, coverage, audit findings and original storage. For the otherwise unrepresentable zero-item case, the explicitly documented alternative is one `export_metadata` record with empty clinical columns and the manifest. It is not a clinical recommendation. Consumers must select `Record Type=clinical_entity` when counting recommendations. This preserves the distinction between unsupported legacy categories and confirmed empty categories in an empty CSV.

The framework TextFieldParser independently parses every generated CSV before delivery and verifies entity identities, assertions, verification, evidence and the canonical records. An output byte budget during row generation prevents oversized results from accumulating without bounds in memory.

## Endpoint, policy and deployment

`GET /api/v1/emr/clinical-workspace/export?extractionId=...&format=json|fhir|csv&uhid=...&opNumber=...&opNoteId=...&sourceHash=...&sourceVersion=...`

The endpoint requires DoctorEmr authentication, an allowed clinical role, export enabled, current subject assignment to the exact source, matching persisted source identity/hash/version, matching extraction identity and saved source text when present. Source access/version is checked again after generation. Guessing an extraction ID or borrowing an ID for another authorized note returns 404. Changed source content returns 409.

`ClinicalWorkspace:Export:Enabled` defaults true. `AllowPartiallyVerified` defaults **false**, including in Development; only the isolated acceptance harness explicitly enables it. Institutions must approve that policy before enabling partial exports. All partial statuses, quarantined attributes and review findings are retained when policy allows them. The tests do not change institutional cloud-processing authorization.

Limits default to 2,000,000 source characters, 32 MiB output and four simultaneous generations. Excess capacity returns 429; configured size limits return 413. Audit persistence failure returns no download. Audit rows contain export/extraction/subject IDs, format, timestamp, source hash, verification, byte count and payload digest; no export body, UHID or evidence text is written to the audit table.

Attachments use extraction UUID filenames with JSON, `fhir.json` or CSV suffixes. Responses use their appropriate MIME types, `Cache-Control: no-store, private`, `Pragma: no-cache` and `X-Content-Type-Options: nosniff`. Export code has no inference dependency, inserts no extraction run and modifies no clinical/source record.

V0012 is embedded in the existing explicit `--emr-migrate` path and was applied locally. It follows the established `cx_admin` schema-owner / `cx_runtime` split and grants runtime INSERT-only access to export audit records. A PostgreSQL acceptance test verifies INSERT permission and absence of UPDATE/DELETE/TRUNCATE permission. The updated local backend uses isolated Stage 19 artifacts on ports 5000/8000 with background messaging disabled. The synthetic source was rechecked through the real authenticated backend: all 15 UHIDs and 53 OP notes remained accessible; denied lookups remained denied. The new export route also passed real authenticated invalid-format, unrelated-extraction, changed-source and no-store checks. No extraction was submitted by those verifications.

## Verification and evidence

| Check | Result |
|---|---|
| Backend Debug and Release | Pass, zero build warnings/errors |
| Final Stage 19 tests including browser | 34 passed, zero failures/skips |
| Recommendation cases within export tests | All 25 Stage 18 source fixtures rendered through all three formats |
| Angular unit tests | 78 passed across three files |
| Angular production bundle | Pass |
| Full offline backend regression | 427 passed, 1 pre-existing failure, 9 gated skips; 437 total |
| Real PostgreSQL | Snapshot/legacy/unknown-field round trips, audit, immutable extraction count and authorization pass in isolated schemas |
| Browser | 37 checks pass; real JSON/FHIR/CSV downloads, closed accordions, keyboard/focus, outside/Escape, mobile touch and repeated downloads |
| Export inference | Zero additional Foundry/ONNX calls; one stub extraction creates the browser fixture |
| Existing local synthetic data | 15 UHIDs / 53 OP notes verified, zero extraction submissions |

The full regression run preceded the final small legacy-ID, exact-decimal, explicit-dose-unit, reference, CSV manifest and audit-permission refinements. The final 34-test acceptance run covers those refinements. Full-regression output is in `backend/tests/TestResults/stage19-regression.trx`; final acceptance is `stage19-final.trx`.

The unchanged failure is `Evaluation.AuditRemediationTests.TerminologyVerification_DistinguishesFiveClassificationStates` at line 282: the test expects an exact base-ingredient match for prednisolone acetate, while the validator returns `partial_match`. This conflict already existed before Stage 19. The validator and unrelated test expectation were not weakened to make the run green.

A narrowly scoped investigation-validation correction recognizes an explicit entity-local `report reviewed` phrase as historical report review rather than a future investigation. It adds no result or finding and changes no saved extraction. The mandatory fixture covers this correction.

Before full regression, existing documentation/evidence was copied to ignored `backend/artifacts/stage19/pre-regression-20261201-145822/docs`. Four historical benchmark reports were regenerated by existing tests and remain reviewable in the worktree. No pre-existing staged/untracked work was reset or deleted.

Evidence:

- [Desktop menu](stage19-evidence/01-export-menu-desktop.png)
- [Mobile menu](stage19-evidence/02-export-menu-mobile.png)
- [Synthetic JSON](stage19-evidence/synthetic-mandatory.json)
- [Synthetic FHIR R4 Bundle](stage19-evidence/synthetic-mandatory.fhir.json)
- [Synthetic CSV](stage19-evidence/synthetic-mandatory.csv)
- [Browser assertions](stage19-evidence/browser-checks.json)
- [Browser log](stage19-evidence/playwright.log)
- [Verification summary](stage19-evidence/verification-summary.json)
- [Local route verification](stage19-evidence/local-route-verification.json)

The mandatory note produces **1 medication, 1 reviewed investigation, 0 follow-ups, 3 care instructions and 1 conditional Other instruction**. GABAPIN retains 300 mg strength, twice-daily frequency and one-month duration, with no invented dose/route. Reviewed MRI has no invented finding. The S1 root block remains conditional and under consideration. Terminology quarantine and incomplete coverage remain explicit; they are not hidden to make the example look fully verified.

Remaining deployment qualifications: institutional source mapping/cloud approval and partial-export policy must remain governed by the existing safeguards; missing historical facts cannot be recovered by exporting; FHIR profile/terminology certification is outside the implemented structural validation. No production readiness or live GPT accuracy claim is made from these offline tests.
