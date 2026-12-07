// ============================================================================
// ClinicalExportProjection.cs — Canonical Clinical Export Document Builder
//
// Projects a persisted Apollo extraction (PersistedExportData) plus its exact
// authorized source text into the immutable apollo.clinical-extraction.export.v1
// contract used by hospital JSONB write-back and all download formats. Assigns
// deterministic UUIDv5 entity identities, re-verifies every UTF-16 evidence span
// against the authorized source, parses unambiguous numeric quantities, and
// flags partial verification or legacy missing-category limitations explicitly.
// ============================================================================
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;

namespace Apollo.Backend.Exports;

// Immutable contract records for the canonical apollo.clinical-extraction.export.v1 document.
public sealed record ExportQuantity(decimal? Value, string? Unit, string SourceText, string Representation);
public sealed record ExportText(string Text);
public sealed record ExportEvidence(string? Quote, int? StartChar, int? EndChar, string OffsetEncoding, bool PersistedVerified, bool SourceGrounded);
public sealed record ExportEntity(string Id, string Category, string? Name, string? Instruction,
    string? Subcategory, ExportQuantity? Strength, ExportQuantity? Dose, string? Route,
    ExportText? Frequency, ExportText? Duration, string? AdministrationTiming, ExportText? Timing,
    string? Condition, string AssertionStatus, string VerificationStatus, string? PersistedVerificationStatus,
    string? OrderIntent, string? ReportStatus, string? ProcedureIntent, string? Result, ExportEvidence Evidence,
    IReadOnlyList<string> ExportFindings, JsonElement PersistedAttributes);
public sealed record ClinicalExportDocument(string SchemaVersion, ExportMetadata ExportMetadata,
    ClinicalSourceIdentityDto Source, ExportExtraction Extraction,
    IReadOnlyList<ExportEntity> Medications, IReadOnlyList<ExportEntity> Investigations,
    IReadOnlyList<ExportEntity>? FollowUps, IReadOnlyList<ExportEntity>? CareAdvice,
    IReadOnlyList<ExportEntity>? OtherRecommendations, ExportValidation Validation,
    ExportCompleteness Completeness, JsonElement PersistedData)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<ExportEntity> Entities => Medications.Concat(Investigations).Concat(FollowUps ?? []).Concat(CareAdvice ?? []).Concat(OtherRecommendations ?? []);
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SourceText { get; init; }
}
public sealed record ExportMetadata(DateTimeOffset ExportedAt, string Source, string OffsetConvention);
public sealed record ExportExtraction(string ExtractionId, string ExtractedAt, string Status, string? CompletionStatus, string VerificationStatus,
    string? Provider, string? Model, string? ModelDeployment, string? ClinicalApprovalStatus, ModelMetadataDto PersistedProvenance);
public sealed record ExportValidation(bool RequiresClinicalReview, ValidationSummaryDto PersistedValidation,
    IReadOnlyList<string> Findings, RecommendationCoverageDto? RecommendationCoverage,
    IReadOnlyList<SourceReviewCandidateDto>? UnresolvedCandidates, IReadOnlyList<EntityReviewRecordDto>? EntityReviews,
    IReadOnlyList<ClinicalSafetyAlertDto>? SafetyAlerts);
public sealed record ExportCompleteness(IReadOnlyDictionary<string, int?> CategoryCounts, bool? SourceCoverageComplete,
    string Status, IReadOnlyList<string> Limitations);

// Deterministic projection builder turning persisted extraction state into ClinicalExportDocument.
public static partial class ClinicalExportProjection
{
    public const string Version = "apollo.clinical-extraction.export.v1";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, MaxDepth = 128 };
    // Generates a deterministic UUIDv5 from a namespaced identity string so entity IDs remain stable across exports.
    public static string StableId(string identity)
    {
        // RFC 4122 UUIDv5 (name identity only; source/payload integrity uses SHA-256 separately).
        byte[] input = Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8").ToByteArray(bigEndian:true)
            .Concat(Encoding.UTF8.GetBytes("apollo.clinical-extraction:"+identity)).ToArray();
        byte[] bytes = SHA1.HashData(input);
        bytes[6]=(byte)((bytes[6]&0x0f)|0x50);bytes[8]=(byte)((bytes[8]&0x3f)|0x80);
        return new Guid(bytes.AsSpan(0,16),bigEndian:true).ToString("D");
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) || value == "_" ? null : value;
    private static ExportText? Text(string? value) => Present(value) is { } text ? new(text) : null;
    // Only an entire unambiguous numeric expression is parsed. Composite/concentration/regimen text stays exact.
    public static ExportQuantity? Quantity(string? value, string? documentedUnit = null)
    {
        if (Present(value) is not { } text) return null;
        var match = SimpleQuantity().Match(text);
        if (match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            && ExactDecimal(match.Groups[1].Value) == ExactDecimal(number.ToString(CultureInfo.InvariantCulture)))
            return new(number, Present(match.Groups[2].Value.Trim()) ?? Present(documentedUnit), text, "quantity");
        return new(null, Present(documentedUnit), text, "source_text");
    }
    // Normalizes decimal string formatting so precision-loss rounding during decimal.TryParse is detected.
    private static string ExactDecimal(string value)
    {
        bool negative=value.StartsWith('-');var parts=value.TrimStart('+','-').Split('.');
        string whole=parts[0].TrimStart('0');if (whole.Length==0) whole="0";
        string fraction=parts.Length>1 ? parts[1].TrimEnd('0') : "";
        return (negative && (whole!="0" || fraction.Length>0) ? "-" : "")+whole+(fraction.Length>0 ? "."+fraction : "");
    }
    [GeneratedRegex(@"^\s*([+-]?\d+(?:\.\d+)?)\s*([\p{L}%µμ²/]+(?:\^2)?)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SimpleQuantity();

    // Projects all five clinical categories, validates nested evidence quotes/offsets against authorizedSource,
    // computes verification/completeness states, and attaches explicit audit limitations.
    public static ClinicalExportDocument Build(PersistedExportData saved, string authorizedSource, DateTimeOffset now)
    {
        var extraction = saved.Extraction;
        var source = extraction.ModelMetadata.SourceIdentity ?? throw new InvalidOperationException("Missing source binding.");
        var limitations = saved.Limitations.ToList();
        var findings = new List<string>();
        var counts = new Dictionary<string, int?>();
        // Projects a single category deterministically by source offset + canonical JSON fingerprint.
        IReadOnlyList<ExportEntity>? Project<T>(IReadOnlyList<T>? items, string category, Func<T, ExportEntity> map)
        {
            if (items is null) { counts[category] = null; limitations.Add($"{category}: not captured by this saved extraction; absence has not been established."); return null; }
            // Stable IDs are independent of relational SELECT ordering. Identical stored duplicates receive occurrence suffixes.
            var projected = items.Select(map).OrderBy(e => e.Evidence.StartChar ?? int.MaxValue).ThenBy(e => Hash(JsonSerializer.Serialize(e.PersistedAttributes)), StringComparer.Ordinal).ToArray();
            var occurrences = new Dictionary<string,int>();
            var result = projected.Select(e => {
                var fingerprint = Hash(CanonicalJson(e.PersistedAttributes));
                var occurrence = occurrences.GetValueOrDefault(fingerprint); occurrences[fingerprint] = occurrence + 1;
                return e with { Id = StableId($"{Version}|{extraction.ExtractionId}|{category}|{fingerprint}|{occurrence}") };
            }).ToArray();
            if (occurrences.Values.Any(n => n > 1)) findings.Add($"{category}: identical persisted items retained with distinct occurrence identities; review duplicates.");
            counts[category] = result.Length;
            return result;
        }
        // Maps one entity and walks its serialized JSON tree to confirm all embedded evidence offsets match source text.
        ExportEntity Entity<T>(T item, string category, string? name, string? instruction, string assertion, EvidenceDto? evidence,
            string? persistedVerification = null, string? subcategory = null, string? strength = null, string? dose = null, string? doseUnit = null,
            string? route = null, string? frequency = null, string? duration = null, string? administration = null,
            string? timing = null, string? condition = null, string? orderIntent = null, string? reportStatus = null, string? result = null,
            bool quarantine = false)
        {
            var raw = JsonSerializer.SerializeToElement(item, Json);
            var issues = new List<string>();
            bool Grounded(EvidenceDto? e) => e is not null && e.Verified && e.Start is >= 0 && e.End is { } end && end > e.Start
                && end <= authorizedSource.Length && authorizedSource[e.Start.Value..end] == e.Quote;
            bool grounded = Grounded(evidence);
            if (!grounded) issues.Add("Missing, unverified or mismatched exact source evidence/UTF-16 offsets; requires review.");
            // Validate saved attribute/component/additional evidence too; never repair a quote or invent offsets.
            void Walk(JsonElement node)
            {
                if (node.ValueKind == JsonValueKind.Object)
                {
                    if (node.TryGetProperty("quote", out _) && node.TryGetProperty("verified", out _))
                    {
                        var e = node.Deserialize<EvidenceDto>(Json);
                        if (e is null || !Grounded(e)) issues.Add("A persisted evidence reference requires review.");
                    }
                    foreach (var p in node.EnumerateObject()) Walk(p.Value);
                }
                else if (node.ValueKind == JsonValueKind.Array) foreach (var child in node.EnumerateArray()) Walk(child);
            }
            Walk(raw);
            bool review = quarantine || issues.Count > 0 || (persistedVerification != null && !new[] { "Verified", "source_grounded", "verified" }.Contains(persistedVerification));
            return new("", category, Present(name), Present(instruction), Present(subcategory), Quantity(strength), Quantity(dose,doseUnit), Present(route),
                Text(frequency), Text(duration), Present(administration), Text(timing), Present(condition), assertion,
                review ? "requires_review" : "source_grounded", persistedVerification, orderIntent, reportStatus,
                category == "otherRecommendations" && Regex.IsMatch(instruction ?? "",@"\bto be considered\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant) ? "under_consideration" : null, Present(result),
                new(evidence?.Quote, evidence?.Start, evidence?.End, "UTF-16; zero-based; end-exclusive", evidence?.Verified == true, grounded), issues.Distinct().ToArray(), raw);
        }
        var meds = Project(extraction.Medications, "medications", m => Entity(m,"medications",m.Name,m.Instructions,m.AssertionStatus,m.Evidence,
            m.Provenance?.ClinicalContext?.VerificationOutcome, strength:m.Strength,dose:m.Dose,doseUnit:m.DoseUnit,route:m.Route,frequency:m.Frequency,duration:m.Duration,
            administration:m.Provenance?.ClinicalContext?.Administration ?? m.Provenance?.ClinicalContext?.AdministrationSchedule, quarantine:m.Provenance?.Quarantined == true))!;
        var investigations = Project(extraction.Investigations,"investigations", i => {
            // This is explicit derived interpretation, separate from the unchanged saved assertion and attributes.
            bool reviewed = Regex.IsMatch(i.Evidence?.Quote ?? "", @"\breport\s+(?:was\s+)?reviewed\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return Entity(i,"investigations",i.Name,null,i.AssertionStatus,i.Evidence,i.Provenance?.ClinicalContext?.VerificationOutcome,
                timing:i.Timing,orderIntent:reviewed ? "report_reviewed" : i.OrderIntent,reportStatus:reviewed ? "reviewed" : null,result:i.ResultValue,quarantine:i.Provenance?.Quarantined == true);
        })!;
        var followups = Project(extraction.FollowUps,"followUps", i => Entity(i,"followUps",null,i.Instruction,i.AssertionStatus,i.Evidence,i.VerificationStatus,timing:i.Timing,condition:i.Condition));
        var care = Project(extraction.CareAdvice,"careAdvice", i => Entity(i,"careAdvice",null,i.Instruction,i.AssertionStatus,i.Evidence,i.VerificationStatus,subcategory:i.Category,frequency:i.Frequency,duration:i.Duration,condition:i.Condition));
        var other = Project(extraction.OtherRecommendations,"otherRecommendations", i => Entity(i,"otherRecommendations",null,i.Instruction,i.AssertionStatus,i.Evidence,i.VerificationStatus,subcategory:i.Subcategory,timing:i.Timing,condition:i.Condition));
        bool partial = findings.Count > 0 || meds.Concat(investigations).Concat(followups ?? []).Concat(care ?? []).Concat(other ?? []).Any(e => e.VerificationStatus != "source_grounded")
            || extraction.ValidationSummary.HasErrors || extraction.ValidationSummary.Audit?.QuarantinedEntitiesCount > 0
            || extraction.ValidationSummary.Audit?.RemovedAttributesCount > 0 || extraction.ValidationSummary.Audit?.RejectedEntitiesCount > 0
            || extraction.ModelMetadata.ExtractionStatus?.Contains("partial", StringComparison.OrdinalIgnoreCase) == true
            || extraction.RecommendationCoverage?.Complete == false || extraction.ModelMetadata.ReviewCandidates?.Count > 0;
        if (extraction.RecommendationCoverage is null) limitations.Add("No saved recommendation coverage audit; source completeness is unknown.");
        limitations.Add("Encounter dates, patient demographics and clinician attestation are not stored in the extraction; none are inferred.");
        limitations.Add("Structured quantities are parsed only when the entire saved value is unambiguous; other expressions and regimen components are retained verbatim in persistedAttributes.");
        limitations.Add("Entity reviews are exported as audit records; corrections are not silently applied to immutable extracted facts.");
        return new(Version,new(now,"Apollo Clinical Extraction Platform","UTF-16; zero-based; end-exclusive"),source,
            new(extraction.ExtractionId,extraction.ExtractedAt,"saved",extraction.ModelMetadata.ExtractionStatus,partial ? "partially_verified" : "source_grounded",
                extraction.ModelMetadata.FinalExecutedProvider ?? extraction.ModelMetadata.Provider,extraction.ModelMetadata.Model,
                extraction.ModelMetadata.AzureDeployment ?? extraction.ModelMetadata.ModelDeployment,extraction.ModelMetadata.ClinicalApprovalStatus,extraction.ModelMetadata),
            meds,investigations,followups,care,other,
            new(true,extraction.ValidationSummary,findings,extraction.RecommendationCoverage,extraction.ModelMetadata.ReviewCandidates,extraction.EntityReviews,extraction.SafetyAlerts),
            new(counts,extraction.RecommendationCoverage?.Complete,limitations.Any(l => l.Contains("not captured")) ? "legacy_limited" : partial ? "requires_review" : extraction.RecommendationCoverage is null ? "unknown" : "saved_coverage_reported",limitations),saved.PersistedData)
            { SourceText = authorizedSource };
    }
    // Produces key-sorted canonical JSON for order-independent SHA-256 fingerprinting of persisted attributes.
    private static string CanonicalJson(JsonElement value) => value.ValueKind switch {
        JsonValueKind.Object => "{" + string.Join(",",value.EnumerateObject().OrderBy(p => p.Name,StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Name)+":"+CanonicalJson(p.Value))) + "}",
        JsonValueKind.Array => "["+string.Join(",",value.EnumerateArray().Select(CanonicalJson))+"]", _ => value.GetRawText()
    };
}
