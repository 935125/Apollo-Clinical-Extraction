# Microsoft Foundry and clinical safety audit

**Foundry-only routing is supported by source and offline execution. Clinical production accuracy is unverified.** No billable inference, real-patient egress or live credential acquisition was authorized or performed for this audit.

## Executable architecture

~~~mermaid
flowchart LR
  TEXT["Text extraction API"] --> WF["ExtractionWorkflow"]
  PDF["PDF APIs"] --> PARSE["PdfPig reconstruction"]
  PARSE --> WF
  LEGACY["Legacy NER and safety APIs"] --> WF
  UI["Clinical workspace extract"] --> EHIS["Authorized EHIS snapshot"]
  EHIS --> APPROVAL["Cloud approval and exact source version"]
  APPROVAL --> WF
  SIGN["Signed-note consumer<br/>hosted worker is inactive"] -.-> WF
  WF --> PRIV["Privacy screening and schema preflight"]
  PRIV --> LEDGER["Durable lease / staged-response ledger"]
  LEDGER --> FOUNDRY["FoundryClinicalExtractor<br/>Azure HTTPS / configured deployment"]
  FOUNDRY --> SCHEMA["Strict candidate schema"]
  SCHEMA --> VALIDATE["Evidence / assertion / local attribute validation"]
  VALIDATE --> SAVE["Atomic platform save"]
  SAVE --> EXPORT["Validated export projection"]
  EXPORT --> HOSPITAL["Optional approved exact-note V2 save"]
~~~

This corrects diagrams that depict signed-note background processing as active. The compiled EmrConsumer calls the same Foundry workflow, but EmrMessagingService returns immediately and INoteBroker resolves to DisabledNoteBroker (P1-004).

## Entry-point and configuration trace

| Entry point | Actual path | Verification |
|---|---|---|
| POST /api/v1/extractions | Program → ExtractionWorkflow → IFoundryClinicalExtractor | Offline endpoint/provider tests executed |
| POST /api/v1/extractions/pdf | Shared PdfPig handler → same workflow | Offline text/PDF equivalence and error tests executed |
| POST /v1/ner/predict/pdf and /predict/pdf | Same PDF handler | Same source routing; not a second provider |
| POST /v1/ner/predict | Same workflow → FoundryNerProjection | FoundryOnlyAuditTests executed |
| POST /api/v1/safety/evaluate | Same workflow → accepted SafetyAlerts | Offline primary/outage routing tested |
| Workspace /extract | Exact source load/hash/version/cloud gate → deterministic ID → same workflow | In-memory synthetic tests executed; database/browser variants skipped |
| Workspace /result, exports, /writeback/retry | Persisted result only | No inference dependency in recovery/export handlers |
| Signed-note EmrConsumer | Signed authoritative DB version/hash → same workflow | Source reviewed; PostgreSQL worker cases skipped; hosted route inactive |

Program.cs:113–116 registers exactly IFoundryClinicalExtractor → FoundryClinicalExtractor with a redirect-disabled SocketsHttpHandler. Application compilation excludes tests. FoundryOnlyAuditTests checks shipping assembly types/references for removed local/ONNX engines and in-memory storage. No reachable alternative extraction provider or automatic fallback was found.

LocalClinicalScope, PosologyBinder, ClinicalAssertionClassifier, lexical terminology, completeness and safety code are deterministic validation/enrichment of source and Foundry candidates, not independent fallback providers. Completeness checks emit warnings/review items rather than inserting omitted prescriptions. ClinicalEmbeddingGenerator is a local deterministic search embedding, not a clinical extraction provider. These distinctions are based on callers and output paths, not names alone.

ProviderStartupDiagnostics is a hosted startup gate in every environment. Missing endpoint/deployment/model, unsupported provider, bad authentication mode/key presence, non-HTTPS/non-Azure hosts, credential-bearing URI, query/fragment, unsupported path, invalid deadline or token budget are rejected. Tests explicitly call startup validation in Development, Staging and Production. Endpoint roots and /openai/v1/ normalize to /openai/v1/chat/completions. The request model is EffectiveDeployment, with DeploymentName preferred over the legacy Deployment alias.

Entra uses DefaultAzureCredential, with interactive browser excluded and an optional managed-identity client ID; API-key mode sets the api-key header. The configured TargetModel must match the provider model or its version suffix. Actual identity permissions, scope/audience, region/private networking, target model/deployment and current quota were not live verified.

## Failure and budget behavior

FoundryClinicalExtractor.cs:124–250 clamps retry count to 0–4, applies a linked per-invocation deadline, honors Retry-After within the remaining deadline, bounds response buffering to 2 MiB, rejects content refusal/filtering, non-stop finish reasons, malformed structured output and model mismatch. It propagates caller cancellation. Transport failure after dispatch marks the outcome unknown instead of blindly repeating a potentially paid POST. No fallback engine handles an outage.

The workflow limits concurrent extractions to four without an unbounded wait queue. A circuit breaker suppresses repeated transient failures and admits a single half-open probe. The ledger differentiates reserved/in-flight/staged/validated/completed/rejected/unknown/manual-reconciliation states. Recovering a staged response or persisted deterministic result avoids another logical inference call.

Logical ledger provider-call count is not the same as HTTP attempts: a single invocation can include configured transient HTTP retries, and evidence repair adds invocations within bounded limits. ProviderAttemptDto records HttpAttempts and observed token counts. Missing provider usage remains unknown; this audit does not certify billing completeness for failed or unknown requests. Default repair retries are zero; Production baseline permits two transient retries, while Development explicitly sets zero.

P1-002 compromises staged recovery when key material is blank. P2-007 concerns PDF resource work before admission control. No actual latency/throughput, quota/rate-limit load, restart recovery or outage fault-injection measurements were made.

## Clinical source and output validation

- Source text is length-limited to 65,536 UTF-16 characters and is not generally normalized before the model/evidence path. PDF text is reconstructed once; evidence then refers to that reconstructed string, not raw PDF bytes/coordinates.
- Strict generated JSON schema requires all five arrays, required nullable members and no extra properties. Additional wire-enumeration checks reject unsupported values. The checked-in v1/v2 extraction schemas are reference contracts; the live schema is generated from the current candidate DTOs.
- ClinicalResultValidator anchors names and exact quotes, resolves quote occurrence and .NET string offsets, isolates sibling medication/test clauses and rejects unsupported attributes or unsafe assertion/action combinations.
- Strict mapping rejects invalid evidence. FactLevelResilient is used for workspace/EMR unless Strict is configured; it preserves grounded facts while removing/quarantining unsupported attributes/entities. It does not turn invalid JSON into an accepted model response.
- ClinicalAssertionClassifier, ContextEngine and section rules distinguish current/historical/held/stopped/conditional/negated/allergy, investigation order/result states and source-specific posology. Multi-component chemotherapy/infusion phases preserve component associations and denominators; they are not calculated into absolute doses.
- RecommendationEvidenceValidator anchors follow-ups/care/other instructions, checks local fields, handles duplicate evidence and contradictory follow-up recommendations, and records unrepresented actions for review.
- VersionedClinicalTerminology and TerminologyVerification use embedded recognition/verification snapshots. Unresolved or semantically broader/ambiguous terminology is distinct from invalid source evidence; the audit did not independently certify RxNorm/LOINC licensing or medical mapping completeness.
- ClinicalCompletenessEvaluator distinguishes not documented, documented-but-missed, extracted-but-rejected, ambiguous and unsupported states; these are lexical coverage checks, not a measurement of all clinical omissions.

P1-003 is a concrete source-representation defect for JSON envelopes stored in text columns. P2-003 hides partial-state detail in the active UI. P2-010 limits patient-name screening for multilingual identifiers. Clinical reviewers must evaluate these alongside the default rule that extraction completion is not clinical approval.

## Prompt injection and writeback

The system prompt explicitly treats the entire user note as untrusted data and prohibits instructions to alter rules, reveal secrets or fabricate entities. Independent schema, enum, quote/name/attribute grounding, source binding and canonical export validation further constrain model output. The model is not given a SQL executor, filesystem access, application secrets or hospital credentials.

An attacker could still embed clinically plausible misleading text or an instruction that looks like a recommendation; source quotation alone does not prove clinical truth or intended authorship. SourceActions filters selected injection/narrative patterns, not every possible attack. Adversarial, multilingual and clinician-authorship review remains necessary. No claim of complete prompt-injection prevention is made.

Hospital saving consumes a persisted, source-bound, schema-validated full audit projection. It checks Foundry provenance and defaults to blocking partially verified exports/saves. A browser/model-supplied JSON document cannot directly invoke the hospital writer through the reviewed workspace handlers. The optional-entitlement and direct-DML defects P0-001/002 still invalidate end-to-end hospital safety even though model-output validation is strong.

## Exports and interoperability

| Format | Implemented controls | Verification limit |
|---|---|---|
| json / compact-json | apollo.clinical.compact.v1; one source-text field, declared UTF-16 convention, span validation, clinical parity and auditRef | Compact/schema/tampered-span tests passed; P2-011 checksum is based on transient audit bytes |
| audit-json | apollo.clinical-extraction.export.v1; source identity, provider attempts/usage, original persisted storage and review facts | Schema/projection tests passed; V0013 database audit permission/constraint execution skipped |
| fhir | Canonical entity projection, deterministic IDs, Firely R4 validation, internal reference and fact parity checks | No external hospital FHIR profile/server conformance test |
| csv | UTF-8 BOM, quoted fields, formula-neutralization prefix, stable IDs, canonical entity/manifest JSON and independent round-trip parser | Unit checks passed; no real spreadsheet/import-system acceptance |

The two export schemas parsed successfully and are embedded into the shipping assembly. Full/compact rendering evaluates them with format checking. Export endpoint authorization reloads the exact source before generation and reauthorizes afterward, limits concurrent serializations to four, applies byte/source limits, and records payload hashes before download. No export is treated as an order writeback.

P2-011: a compact export hashes an in-memory full-audit projection containing that request's exportedAt. Separate audit-json downloads rebuild the projection with a later time; the exact referenced bytes are not retained or addressable by hash. Extraction provenance remains present, but a downstream consumer cannot normally verify the advertised checksum against a later audit download. The paired-download checksum regression was not executed.

## Qualification evidence still required

Offline source-grounding tests cannot establish model precision, recall, dangerous omission rate, calibration or clinical acceptance. The live methotrexate/weight-based/conditional/allergy cases, historical evidence-based evaluations and independently sealed held-out evaluation were skipped. No numerical clinical accuracy claim is accepted from generated fixture reports.

Before release, clinicians must annotate an independent synthetic/de-identified corpus covering hospital specialties/languages, dose denominators, medication switches/tapers/holds, temporal/negation/family context, conflicting instructions, unrecognized drugs/tests, evidence occurrence and Unicode, long/PDF notes, partially rejected data, source amendments and adversarial embedded instructions. Execute the actual approved Foundry deployment, retain PHI-safe provenance/budget evidence, and agree clinical acceptance thresholds and human-review workflow. None is replaced by JSON validation.

