// ============================================================================
// CompactClinicalExportProjection.cs — Deduplicated Compact Export Projection
//
// Transforms a validated canonical ClinicalExportDocument into the streamlined
// apollo.clinical.compact.v1 JSON contract for clinician/API consumption. Strips
// redundant repeated quotes by referencing UTF-16 character spans into source.text,
// reconciles extracted entities against the persisted ClinicalFactGraph (surfacing
// any discrepancies as explicit CompactFieldConflict review items), preserves
// legacy-null vs. captured-empty category distinctions, and verifies 1:1 parity
// and span reconstruction against the canonical audit document.
// ============================================================================
using System.Text.Json;
using System.Text.Json.Serialization;
using Apollo.Backend.Models;

namespace Apollo.Backend.Exports;

// Compact JSON contract models (null optional fields omitted to keep exports concise).
public sealed record CompactSpan(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Start,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? End,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Quote = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Ungrounded = null);

public sealed record CompactQuantity(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Unit,
    string SourceText,
    string Representation);

public sealed record CompactNormalization(
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchedCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DisplayName,
    double Confidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SemanticStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CandidateCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TerminologySource,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TerminologyVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MappingNote,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchType);

public sealed record CompactFinding(
    string Code,
    string Severity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field,
    string Message);

public sealed record CompactAttributeSpan(string Field, string Value, CompactSpan Evidence);

public sealed record CompactEntityContext(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Assertion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GranularAssertionClass,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Temporality,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Section,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DoseCategory,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IntentClass,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NormalizedIngredient,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DocumentedBrand,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactSpan? MentionSpan,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactAttributeSpan>? Attributes);

public sealed record CompactAdministrationComponent(
    int ComponentIndex,
    string Phase,
    string Dose,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DoseUnit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Route,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Frequency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Duration,
    CompactSpan Evidence);

public sealed record CompactRelationship(
    string RelationType,
    string SourceNodeId,
    string TargetFieldOrNode,
    string Value,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactSpan? Evidence);

public sealed record CompactFieldConflict(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EntityId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category,
    string Field,
    IReadOnlyDictionary<string, string?> Sources,
    string Reason);

public sealed record CompactMedication(
    string Id,
    string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactQuantity? Strength,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactQuantity? Dose,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Route,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Frequency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Duration,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Formulation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Instructions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdministrationTiming,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartTiming,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StopTiming,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PrnIndication,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Condition,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelatedClinicalEvent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelevantDate,
    string AssertionStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Action,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactNormalization? Normalization,
    string Verification,
    CompactSpan Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceVerification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactEntityContext? Context,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactAdministrationComponent>? AdministrationComponents,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactRelationship>? Relationships,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Quarantined,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UncertaintyReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RuleModified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Modifications,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? TriggeredAlertIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? QualityFlags,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFinding>? Findings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFieldConflict>? Conflicts);

public sealed record CompactInvestigation(
    string Id,
    string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Timing,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Specimen,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Method,
    string AssertionStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactNormalization? Normalization,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ClinicalCategory,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OrderIntent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReportStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Result,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ResultUnit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ResultStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Condition,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelevantDate,
    string Verification,
    CompactSpan Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceVerification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactEntityContext? Context,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Quarantined,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UncertaintyReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RuleModified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Modifications,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? TriggeredAlertIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? QualityFlags,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFinding>? Findings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFieldConflict>? Conflicts);

public sealed record CompactFollowUp(
    string Id,
    string Instruction,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Timing,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? DocumentsToBring,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Specialty,
    bool Conditional,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Condition,
    string AssertionStatus,
    string Verification,
    CompactSpan Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactSpan>? AdditionalEvidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceVerification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ReviewReasons,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFinding>? Findings);

public sealed record CompactCareAdvice(
    string Id,
    string Category,
    string Instruction,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Frequency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Duration,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Goal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Condition,
    string AssertionStatus,
    string Verification,
    CompactSpan Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactSpan>? AdditionalEvidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceVerification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ReviewReasons,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFinding>? Findings);

public sealed record CompactOtherRecommendation(
    string Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subcategory,
    string Instruction,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Timing,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Condition,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProcedureIntent,
    string AssertionStatus,
    string Verification,
    CompactSpan Evidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactSpan>? AdditionalEvidence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceVerification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ReviewReasons,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFinding>? Findings);

public sealed record CompactSource(
    string Uhid,
    string OpNumber,
    string OpNoteId,
    string SourceHash,
    string SourceVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceSystem,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceUpdatedAt,
    string Text,
    string OffsetEncoding);

public sealed record CompactStatus(
    bool Saved,
    string Verification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ClinicalApproval,
    bool? SourceCoverageComplete,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CompletenessStatus);

public sealed record CompactCoverage(
    int DetectedActions,
    int RepresentedActions,
    int RequiresReviewCount,
    bool Complete);

public sealed record CompactReviewIssue(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mention,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactSpan? Evidence);

public sealed record CompactRejectedCandidate(
    string Category,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactSpan? Evidence);

public sealed record CompactTerminologyReview(string Status, int Count);

public sealed record CompactEntityReview(
    string ReviewId,
    string EntityType,
    int EntityIndex,
    string ReviewStatus,
    Dictionary<string, object?> OriginalEntity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, object?>? CorrectedEntity,
    CompactSpan OriginalEvidence,
    string ReviewAction,
    string ReviewerIdentity,
    string AuthMode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReviewComment,
    string ReviewedAt,
    int VersionNumber);

public sealed record CompactSafetyAlert(
    string AlertId,
    string Severity,
    string Category,
    string Title,
    string Description,
    IReadOnlyList<string> InvolvedEntities,
    string Recommendation,
    string AlertType,
    string Temporality,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ThresholdCriterion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ObservedFact,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactSpan? Evidence);

public sealed record CompactReview(
    bool Required,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactCoverage? Coverage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactReviewIssue>? Issues,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactRejectedCandidate>? RejectedCandidates,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CompactTerminologyReview? Terminology,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactFieldConflict>? Conflicts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Findings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Limitations,
    IReadOnlyList<CompactEntityReview> EntityReviews,
    IReadOnlyList<CompactSafetyAlert> SafetyAlerts);

public sealed record CompactAuditReference(
    string ExtractionId,
    string AuditExportFormat,
    string AuditExportSchemaVersion,
    string AuditExportSha256);

public sealed record CompactClinicalExportDocument(
    string SchemaVersion,
    string ExtractionId,
    string ExtractedAt,
    string ExportedAt,
    CompactSource Source,
    CompactStatus Status,
    IReadOnlyList<CompactMedication> Medications,
    IReadOnlyList<CompactInvestigation> Investigations,
    IReadOnlyList<CompactFollowUp>? FollowUps,
    IReadOnlyList<CompactCareAdvice>? CareAdvice,
    IReadOnlyList<CompactOtherRecommendation>? OtherRecommendations,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CompactRelationship>? Relationships,
    CompactReview Review,
    CompactAuditReference AuditRef);

// Builds and cross-validates CompactClinicalExportDocument from a canonical export document.
public static class CompactClinicalExportProjection
{
    public const string Version = "apollo.clinical.compact.v1";
    public const string OffsetEncoding = "UTF-16; zero-based; end-exclusive";

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) || value == "_" ? null : value.Trim();

    private static IReadOnlyList<T>? NonEmpty<T>(IEnumerable<T>? items)
    {
        var list = items?.ToArray();
        return list is { Length: > 0 } ? list : null;
    }

    private static CompactQuantity? Quantity(ExportQuantity? q) =>
        q is null ? null : new(q.Value, Present(q.Unit), q.SourceText, q.Representation);

    private static CompactSpan Span(ExportEvidence evidence, string sourceText) =>
        Span(evidence.Quote, evidence.StartChar, evidence.EndChar, sourceText);

    private static CompactSpan Span(EvidenceDto? evidence, string sourceText) =>
        Span(evidence?.Quote, evidence?.Start, evidence?.End, sourceText);

    // Compresses verified evidence to [start, end] offsets into sourceText; preserves raw quote + Ungrounded=true otherwise.
    private static CompactSpan Span(string? quote, int? start, int? end, string sourceText)
    {
        if (quote is not null && start is >= 0 && end is int endVal && endVal > start.Value && endVal <= sourceText.Length
            && string.Equals(sourceText[start.Value..endVal], quote, StringComparison.Ordinal))
        {
            return new(start.Value, endVal);
        }
        return new(start is >= 0 ? start : null, end is >= 0 ? end : null, quote, true);
    }

    private static CompactNormalization? Normalization(NormalizationDto? n) =>
        n is null ? null : new(
            n.Status,
            Present(n.MatchedCode),
            Present(n.DisplayName),
            n.Confidence,
            Present(n.SemanticStatus),
            Present(n.CandidateCode),
            Present(n.TerminologySource),
            Present(n.TerminologyVersion),
            Present(n.MappingNote),
            Present(n.MatchType));

    private static IReadOnlyList<CompactFinding>? MergeFindings(IReadOnlyList<FindingDto>? dtoFindings, IReadOnlyList<string> exportFindings)
    {
        var list = new List<CompactFinding>();
        if (dtoFindings is not null)
        {
            foreach (var f in dtoFindings)
                list.Add(new(f.Code, f.Severity, Present(f.Field), f.Message));
        }
        foreach (var ef in exportFindings)
            list.Add(new("EXPORT_VERIFICATION_ISSUE", "warning", null, ef));
        return list.Count > 0 ? list : null;
    }

    private static IReadOnlyList<string>? UniqueQualityFlags(IReadOnlyList<string>? qualityFlags, IReadOnlyList<CompactFinding>? findings)
    {
        if (qualityFlags is null || qualityFlags.Count == 0) return null;
        var findingCodes = findings?.Select(f => f.Code).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var unique = qualityFlags.Where(f => !string.IsNullOrWhiteSpace(f) && !findingCodes.Contains(f)).Distinct(StringComparer.Ordinal).ToArray();
        return unique.Length > 0 ? unique : null;
    }

    private static string? NormalizeForComparison(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return string.Join(" ", value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace(" ", "", StringComparison.Ordinal)
            .ToLowerInvariant();
    }

    // Detects disagreements between top-level extracted fields, persisted attributes, and fact-graph nodes
    // so conflicting values are never silently resolved without clinician review.
    private static void CompareField(List<CompactFieldConflict> conflicts, string entityId, string category, string field,
        string sourceAName, string? valueA, string sourceBName, string? valueB, bool ignoreSpacingAndCase = true)
    {
        var a = Present(valueA);
        var b = Present(valueB);
        if (a is null || b is null) return;
        bool equal = ignoreSpacingAndCase
            ? string.Equals(NormalizeForComparison(a), NormalizeForComparison(b), StringComparison.Ordinal)
            : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (!equal)
        {
            conflicts.Add(new(entityId, category, field,
                new Dictionary<string, string?> { [sourceAName] = a, [sourceBName] = b },
                $"Conflicting '{field}' values between {sourceAName} and {sourceBName}; clinician review required."));
        }
    }

    // Matches an exported medication entity to its corresponding unused ClinicalFactGraph node by name + span.
    private static MedicationFactNodeDto? MatchMedicationFact(ExportEntity entity, ExtractedMedicationDto? dto, List<MedicationFactNodeDto> pool, HashSet<string> used)
    {
        var name = entity.Name ?? dto?.Name;
        var exact = pool.FirstOrDefault(f => !used.Contains(f.NodeId)
            && string.Equals(f.Mention, name, StringComparison.OrdinalIgnoreCase)
            && f.Evidence?.Start == entity.Evidence.StartChar && f.Evidence?.End == entity.Evidence.EndChar);
        if (exact is not null) { used.Add(exact.NodeId); return exact; }

        var byName = pool.Where(f => !used.Contains(f.NodeId) && string.Equals(f.Mention, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) { used.Add(byName[0].NodeId); return byName[0]; }
        return null;
    }

    // Matches an exported investigation entity to its corresponding unused ClinicalFactGraph node by name + span.
    private static InvestigationFactNodeDto? MatchInvestigationFact(ExportEntity entity, ExtractedInvestigationDto? dto, List<InvestigationFactNodeDto> pool, HashSet<string> used)
    {
        var name = entity.Name ?? dto?.Name;
        var exact = pool.FirstOrDefault(f => !used.Contains(f.NodeId)
            && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)
            && f.Evidence?.Start == entity.Evidence.StartChar && f.Evidence?.End == entity.Evidence.EndChar);
        if (exact is not null) { used.Add(exact.NodeId); return exact; }

        var byName = pool.Where(f => !used.Contains(f.NodeId) && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) { used.Add(byName[0].NodeId); return byName[0]; }
        return null;
    }

    // Projects non-redundant clinical context fields (omitting defaults/duplicates already captured on the parent entity).
    private static CompactEntityContext? BuildContext(ClinicalEntityContextDto? ctx, string entityAssertion, CompactSpan entitySpan, string sourceText,
        string? intentClass = null, string? normalizedIngredient = null, string? documentedBrand = null, string? factDoseCategory = null)
    {
        if (ctx is null && intentClass is null && normalizedIngredient is null && documentedBrand is null && factDoseCategory is null)
            return null;

        string? assertion = Present(ctx?.Assertion);
        if (string.Equals(assertion, entityAssertion, StringComparison.OrdinalIgnoreCase)) assertion = null;

        string? granular = Present(ctx?.GranularAssertionClass);
        if (granular is not null && string.Equals(granular.Replace("_", ""), entityAssertion.Replace("_", ""), StringComparison.OrdinalIgnoreCase))
            granular = null;

        string? temporality = Present(ctx?.Temporality);
        string? section = Present(ctx?.Section);
        if (string.Equals(section, "OTHER", StringComparison.OrdinalIgnoreCase)) section = null;

        string? doseCategory = Present(ctx?.DoseCategory) ?? Present(factDoseCategory);
        string? intent = Present(intentClass);
        if (intent is not null && string.Equals(intent.Replace("_", ""), entityAssertion.Replace("_", ""), StringComparison.OrdinalIgnoreCase))
            intent = null;

        CompactSpan? mentionSpan = null;
        if (ctx is { SourceStart: >= 0, SourceEnd: > 0 } && ctx.SourceEnd > ctx.SourceStart && ctx.SourceEnd <= sourceText.Length)
        {
            bool sameAsEntity = entitySpan.Ungrounded != true && entitySpan.Start == ctx.SourceStart && entitySpan.End == ctx.SourceEnd;
            if (!sameAsEntity && !(entitySpan.Ungrounded != true && entitySpan.Start is int s && entitySpan.End is int e && ctx.SourceStart >= s && ctx.SourceEnd <= e))
                mentionSpan = new(ctx.SourceStart, ctx.SourceEnd);
        }

        IReadOnlyList<CompactAttributeSpan>? attributes = null;
        if (ctx?.Attributes is { Count: > 0 })
        {
            attributes = ctx.Attributes.Select(a => new CompactAttributeSpan(a.Field, a.Value, Span(a.Evidence, sourceText))).ToArray();
        }

        if (assertion is null && granular is null && temporality is null && section is null && doseCategory is null
            && intent is null && Present(normalizedIngredient) is null && Present(documentedBrand) is null
            && mentionSpan is null && attributes is null)
        {
            return null;
        }

        return new(assertion, granular, temporality, section, doseCategory, intent,
            Present(normalizedIngredient), Present(documentedBrand), mentionSpan, attributes);
    }

    private static IReadOnlyList<CompactRelationship>? MergeRelationships(
        IReadOnlyList<ClinicalRelationshipLinkDto>? a,
        IReadOnlyList<ClinicalRelationshipLinkDto>? b,
        string sourceText)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<CompactRelationship>();
        foreach (var link in (a ?? []).Concat(b ?? []))
        {
            var span = link.Evidence is null ? null : Span(link.Evidence, sourceText);
            string key = $"{link.RelationType}|{link.SourceNodeId}|{link.TargetFieldOrNode}|{link.Value}|{link.Status}|{span?.Start}|{span?.End}";
            if (seen.Add(key))
                list.Add(new(link.RelationType, link.SourceNodeId, link.TargetFieldOrNode, link.Value, link.Status, span));
        }
        return list.Count > 0 ? list : null;
    }

    private static IReadOnlyList<CompactAdministrationComponent>? MergeAdminComponents(
        IReadOnlyList<MedicationAdministrationComponentDto>? a,
        IReadOnlyList<MedicationAdministrationComponentDto>? b,
        string sourceText)
    {
        var source = a is { Count: > 0 } ? a : b;
        if (source is null || source.Count == 0) return null;
        return source.Select(c => new CompactAdministrationComponent(
            c.ComponentIndex, c.Phase, c.Dose, Present(c.DoseUnit), Present(c.Route),
            Present(c.Frequency), Present(c.Duration), Span(c.Evidence, sourceText))).ToArray();
    }

    // Builds the compact export document across all five clinical categories, relationships, review artifacts,
    // and SHA-256 audit reference linking back to the canonical audit-json payload.
    public static CompactClinicalExportDocument Build(ClinicalExportDocument canonical, string auditExportSha256)
    {
        string sourceText = canonical.SourceText
            ?? throw new InvalidOperationException("Exact authorized source text is required for compact clinical export.");

        var factGraph = canonical.Validation.PersistedValidation.Audit?.FactGraph;
        var medFactPool = factGraph?.MedicationFacts?.ToList() ?? [];
        var invFactPool = factGraph?.InvestigationFacts?.ToList() ?? [];
        var usedMedFacts = new HashSet<string>(StringComparer.Ordinal);
        var usedInvFacts = new HashSet<string>(StringComparer.Ordinal);
        var allConflicts = new List<CompactFieldConflict>();

        // 1. Medications
        var medications = new List<CompactMedication>(canonical.Medications.Count);
        foreach (var entity in canonical.Medications)
        {
            var dto = entity.PersistedAttributes.Deserialize<ExtractedMedicationDto>(ClinicalExportProjection.Json);
            var ctx = dto?.Provenance?.ClinicalContext;
            var fact = MatchMedicationFact(entity, dto, medFactPool, usedMedFacts);
            var entityConflicts = new List<CompactFieldConflict>();

            if (fact is not null)
            {
                CompareField(entityConflicts, entity.Id, "medications", "strength", "extracted", entity.Strength?.SourceText, "factGraph", fact.Strength);
                CompareField(entityConflicts, entity.Id, "medications", "dose", "extracted", entity.Dose?.SourceText, "factGraph", fact.Dose);
                CompareField(entityConflicts, entity.Id, "medications", "route", "extracted", entity.Route, "factGraph", fact.Route);
                CompareField(entityConflicts, entity.Id, "medications", "frequency", "extracted", entity.Frequency?.Text, "factGraph", fact.Frequency);
                CompareField(entityConflicts, entity.Id, "medications", "duration", "extracted", entity.Duration?.Text, "factGraph", fact.Duration);
                CompareField(entityConflicts, entity.Id, "medications", "condition", "extracted", entity.Condition ?? ctx?.PrnIndication, "factGraph", fact.Conditionality);
                if (fact.Evidence?.Start is int fs && fact.Evidence?.End is int fe && entity.Evidence.StartChar is int es && entity.Evidence.EndChar is int ee && (fs != es || fe != ee))
                {
                    entityConflicts.Add(new(entity.Id, "medications", "evidence",
                        new Dictionary<string, string?> { ["extracted"] = $"{es}-{ee}", ["factGraph"] = $"{fs}-{fe}" },
                        "Evidence span mismatch between extracted entity and factGraph; clinician review required."));
                }
            }
            if (dto is not null)
            {
                CompareField(entityConflicts, entity.Id, "medications", "strength", "topLevel", entity.Strength?.SourceText, "persistedAttributes", dto.Strength);
                CompareField(entityConflicts, entity.Id, "medications", "route", "topLevel", entity.Route, "persistedAttributes", dto.Route);
                CompareField(entityConflicts, entity.Id, "medications", "frequency", "topLevel", entity.Frequency?.Text, "persistedAttributes", dto.Frequency);
                CompareField(entityConflicts, entity.Id, "medications", "duration", "topLevel", entity.Duration?.Text, "persistedAttributes", dto.Duration);
            }

            allConflicts.AddRange(entityConflicts);
            var evidenceSpan = Span(entity.Evidence, sourceText);
            var findings = MergeFindings(dto?.Findings, entity.ExportFindings);
            var norm = Normalization(dto?.Normalization);
            string? instructions = Present(entity.Instruction ?? dto?.Instructions);
            string? adminTiming = Present(entity.AdministrationTiming ?? ctx?.Administration ?? ctx?.AdministrationSchedule);
            if (string.Equals(adminTiming, instructions, StringComparison.Ordinal)) adminTiming = null;
            string? uncertainty = Present(dto?.Provenance?.UncertaintyReason);
            if (string.Equals(uncertainty, norm?.MappingNote, StringComparison.Ordinal)) uncertainty = null;

            string verification = entityConflicts.Count > 0 ? "requires_review" : entity.VerificationStatus;
            string? condition = Present(entity.Condition) ?? Present(fact?.Conditionality);
            string? prn = Present(ctx?.PrnIndication);
            if (string.Equals(prn, condition, StringComparison.OrdinalIgnoreCase)) prn = null;

            medications.Add(new(
                Id: entity.Id,
                Name: entity.Name ?? dto?.Name ?? "",
                Strength: Quantity(entity.Strength),
                Dose: Quantity(entity.Dose),
                Route: Present(entity.Route),
                Frequency: Present(entity.Frequency?.Text),
                Duration: Present(entity.Duration?.Text),
                Formulation: Present(dto?.Formulation),
                Instructions: instructions,
                AdministrationTiming: adminTiming,
                StartTiming: Present(ctx?.StartTiming),
                StopTiming: Present(ctx?.StopTiming),
                PrnIndication: prn,
                Condition: condition,
                RelatedClinicalEvent: Present(fact?.RelatedClinicalEvent),
                RelevantDate: Present(ctx?.RelevantDate),
                AssertionStatus: entity.AssertionStatus,
                Action: Present(dto?.Action),
                Normalization: norm,
                Verification: verification,
                Evidence: evidenceSpan,
                SourceVerification: Present(entity.PersistedVerificationStatus),
                Context: BuildContext(ctx, entity.AssertionStatus, evidenceSpan, sourceText,
                    normalizedIngredient: fact?.NormalizedIngredient, documentedBrand: fact?.DocumentedBrand, factDoseCategory: fact?.DoseCategory),
                AdministrationComponents: MergeAdminComponents(ctx?.AdministrationComponents, fact?.AdministrationComponents, sourceText),
                Relationships: MergeRelationships(ctx?.RelationshipLinks, fact?.Relationships, sourceText),
                Quarantined: dto?.Provenance?.Quarantined == true ? true : null,
                UncertaintyReason: uncertainty,
                RuleModified: dto?.Provenance?.RuleModified == true ? true : null,
                Modifications: NonEmpty(dto?.Provenance?.Modifications?.Where(m => !string.IsNullOrWhiteSpace(m))),
                TriggeredAlertIds: NonEmpty(dto?.Provenance?.TriggeredAlertIds?.Where(a => !string.IsNullOrWhiteSpace(a))),
                QualityFlags: UniqueQualityFlags(dto?.QualityFlags, findings),
                Findings: findings,
                Conflicts: NonEmpty(entityConflicts)));
        }

        // 2. Investigations
        var investigations = new List<CompactInvestigation>(canonical.Investigations.Count);
        foreach (var entity in canonical.Investigations)
        {
            var dto = entity.PersistedAttributes.Deserialize<ExtractedInvestigationDto>(ClinicalExportProjection.Json);
            var ctx = dto?.Provenance?.ClinicalContext;
            var fact = MatchInvestigationFact(entity, dto, invFactPool, usedInvFacts);
            var entityConflicts = new List<CompactFieldConflict>();

            if (fact is not null)
            {
                CompareField(entityConflicts, entity.Id, "investigations", "specimen", "extracted", dto?.Specimen, "factGraph", fact.Specimen);
                CompareField(entityConflicts, entity.Id, "investigations", "method", "extracted", dto?.Method, "factGraph", fact.Method);
                CompareField(entityConflicts, entity.Id, "investigations", "result", "extracted", entity.Result, "factGraph", fact.ResultValue);
                CompareField(entityConflicts, entity.Id, "investigations", "condition", "extracted", entity.Condition, "factGraph", fact.Conditionality);
                if (fact.Evidence?.Start is int fs && fact.Evidence?.End is int fe && entity.Evidence.StartChar is int es && entity.Evidence.EndChar is int ee && (fs != es || fe != ee))
                {
                    entityConflicts.Add(new(entity.Id, "investigations", "evidence",
                        new Dictionary<string, string?> { ["extracted"] = $"{es}-{ee}", ["factGraph"] = $"{fs}-{fe}" },
                        "Evidence span mismatch between extracted entity and factGraph; clinician review required."));
                }
            }
            if (dto is not null)
            {
                CompareField(entityConflicts, entity.Id, "investigations", "timing", "topLevel", entity.Timing?.Text, "persistedAttributes", dto.Timing);
                CompareField(entityConflicts, entity.Id, "investigations", "result", "topLevel", entity.Result, "persistedAttributes", dto.ResultValue);
            }

            allConflicts.AddRange(entityConflicts);
            var evidenceSpan = Span(entity.Evidence, sourceText);
            var findings = MergeFindings(dto?.Findings, entity.ExportFindings);
            var norm = Normalization(dto?.Normalization);
            string? uncertainty = Present(dto?.Provenance?.UncertaintyReason);
            if (string.Equals(uncertainty, norm?.MappingNote, StringComparison.Ordinal)) uncertainty = null;

            string? status = Present(dto?.Status);
            string? resultStatus = Present(fact?.ResultStatus);
            if (string.Equals(resultStatus, status, StringComparison.OrdinalIgnoreCase)) resultStatus = null;

            string verification = entityConflicts.Count > 0 ? "requires_review" : entity.VerificationStatus;

            investigations.Add(new(
                Id: entity.Id,
                Name: entity.Name ?? dto?.Name ?? "",
                Timing: Present(entity.Timing?.Text),
                Specimen: Present(dto?.Specimen) ?? Present(fact?.Specimen),
                Method: Present(dto?.Method) ?? Present(fact?.Method),
                AssertionStatus: entity.AssertionStatus,
                Normalization: norm,
                Status: status,
                ClinicalCategory: Present(dto?.ClinicalCategory) ?? Present(fact?.Category),
                OrderIntent: Present(entity.OrderIntent),
                ReportStatus: Present(entity.ReportStatus),
                Result: Present(entity.Result) ?? Present(fact?.ResultValue),
                ResultUnit: Present(ctx?.ResultUnit) ?? Present(fact?.ResultUnit),
                ResultStatus: resultStatus,
                Condition: Present(entity.Condition) ?? Present(fact?.Conditionality),
                RelevantDate: Present(ctx?.RelevantDate) ?? Present(fact?.RelevantDate),
                Verification: verification,
                Evidence: evidenceSpan,
                SourceVerification: Present(entity.PersistedVerificationStatus),
                Context: BuildContext(ctx, entity.AssertionStatus, evidenceSpan, sourceText, intentClass: fact?.IntentClass),
                Quarantined: dto?.Provenance?.Quarantined == true ? true : null,
                UncertaintyReason: uncertainty,
                RuleModified: dto?.Provenance?.RuleModified == true ? true : null,
                Modifications: NonEmpty(dto?.Provenance?.Modifications?.Where(m => !string.IsNullOrWhiteSpace(m))),
                TriggeredAlertIds: NonEmpty(dto?.Provenance?.TriggeredAlertIds?.Where(a => !string.IsNullOrWhiteSpace(a))),
                QualityFlags: UniqueQualityFlags(dto?.QualityFlags, findings),
                Findings: findings,
                Conflicts: NonEmpty(entityConflicts)));
        }

        // 3. FollowUps (null preserved for legacy records; [] preserved for captured-empty!)
        IReadOnlyList<CompactFollowUp>? followUps = canonical.FollowUps is null ? null : canonical.FollowUps.Select(entity =>
        {
            var dto = entity.PersistedAttributes.Deserialize<FollowUpRecommendationDto>(ClinicalExportProjection.Json);
            var addEv = NonEmpty(dto?.AdditionalEvidence?.Select(e => Span(e, sourceText)));
            return new CompactFollowUp(
                Id: entity.Id,
                Instruction: entity.Instruction ?? dto?.Instruction ?? "",
                Timing: Present(entity.Timing?.Text),
                Reason: Present(dto?.Reason),
                DocumentsToBring: NonEmpty(dto?.DocumentsToBring?.Where(d => !string.IsNullOrWhiteSpace(d))),
                Specialty: Present(dto?.Specialty),
                Conditional: dto?.Conditional ?? !string.IsNullOrWhiteSpace(entity.Condition),
                Condition: Present(entity.Condition),
                AssertionStatus: entity.AssertionStatus,
                Verification: entity.VerificationStatus,
                Evidence: Span(entity.Evidence, sourceText),
                AdditionalEvidence: addEv,
                SourceVerification: Present(entity.PersistedVerificationStatus),
                ReviewReasons: NonEmpty(dto?.ReviewReasons?.Where(r => !string.IsNullOrWhiteSpace(r))),
                Findings: MergeFindings(null, entity.ExportFindings));
        }).ToArray();

        // 4. CareAdvice (null preserved for legacy records; [] preserved for captured-empty!)
        IReadOnlyList<CompactCareAdvice>? careAdvice = canonical.CareAdvice is null ? null : canonical.CareAdvice.Select(entity =>
        {
            var dto = entity.PersistedAttributes.Deserialize<CareAdviceRecommendationDto>(ClinicalExportProjection.Json);
            var addEv = NonEmpty(dto?.AdditionalEvidence?.Select(e => Span(e, sourceText)));
            return new CompactCareAdvice(
                Id: entity.Id,
                Category: Present(entity.Subcategory ?? dto?.Category) ?? "general",
                Instruction: entity.Instruction ?? dto?.Instruction ?? "",
                Frequency: Present(entity.Frequency?.Text),
                Duration: Present(entity.Duration?.Text),
                Goal: Present(dto?.Goal),
                Condition: Present(entity.Condition),
                AssertionStatus: entity.AssertionStatus,
                Verification: entity.VerificationStatus,
                Evidence: Span(entity.Evidence, sourceText),
                AdditionalEvidence: addEv,
                SourceVerification: Present(entity.PersistedVerificationStatus),
                ReviewReasons: NonEmpty(dto?.ReviewReasons?.Where(r => !string.IsNullOrWhiteSpace(r))),
                Findings: MergeFindings(null, entity.ExportFindings));
        }).ToArray();

        // 5. OtherRecommendations (null preserved for legacy records; [] preserved for captured-empty!)
        IReadOnlyList<CompactOtherRecommendation>? otherRecommendations = canonical.OtherRecommendations is null ? null : canonical.OtherRecommendations.Select(entity =>
        {
            var dto = entity.PersistedAttributes.Deserialize<OtherRecommendationDto>(ClinicalExportProjection.Json);
            var addEv = NonEmpty(dto?.AdditionalEvidence?.Select(e => Span(e, sourceText)));
            return new CompactOtherRecommendation(
                Id: entity.Id,
                Subcategory: Present(entity.Subcategory ?? dto?.Subcategory),
                Instruction: entity.Instruction ?? dto?.Instruction ?? "",
                Timing: Present(entity.Timing?.Text),
                Condition: Present(entity.Condition),
                ProcedureIntent: Present(entity.ProcedureIntent),
                AssertionStatus: entity.AssertionStatus,
                Verification: entity.VerificationStatus,
                Evidence: Span(entity.Evidence, sourceText),
                AdditionalEvidence: addEv,
                SourceVerification: Present(entity.PersistedVerificationStatus),
                ReviewReasons: NonEmpty(dto?.ReviewReasons?.Where(r => !string.IsNullOrWhiteSpace(r))),
                Findings: MergeFindings(null, entity.ExportFindings));
        }).ToArray();

        // 6. Cross-entity relationships
        var crossLinks = MergeRelationships(factGraph?.CrossEntityLinks, null, sourceText);

        // 7. Review section (coverage, issues, rejected candidates, quarantined facts, terminology, conflicts, entity reviews, safety alerts)
        var cov = canonical.Validation.RecommendationCoverage;
        CompactCoverage? compactCoverage = cov is null ? null : new(cov.DetectedActions, cov.RepresentedActions, cov.RequiresReviewCount, cov.Complete);

        var issues = new List<CompactReviewIssue>();
        if (cov?.Items is not null)
        {
            foreach (var item in cov.Items.Where(i => string.Equals(i.Disposition, "requires_review", StringComparison.OrdinalIgnoreCase)))
            {
                issues.Add(new(Present(item.Category), null,
                    Present(item.Reason) ?? "Source instruction requires clinical review.",
                    Span(item.Evidence, sourceText)));
            }
        }
        if (canonical.Validation.UnresolvedCandidates is not null)
        {
            foreach (var cand in canonical.Validation.UnresolvedCandidates)
            {
                issues.Add(new(Present(cand.Category), Present(cand.Name),
                    Present(cand.Reason) ?? "Unresolved source candidate requires review.",
                    Span(cand.Evidence, sourceText)));
            }
        }
        var secondaryDisagreements = canonical.Validation.PersistedValidation.Audit?.Completeness?.SecondaryDisagreements;
        if (secondaryDisagreements is not null)
        {
            foreach (var d in secondaryDisagreements)
            {
                CompactSpan? dSpan = d.StartChar >= 0 && d.EndChar > d.StartChar && d.EndChar <= sourceText.Length
                    ? new(d.StartChar, d.EndChar) : null;
                issues.Add(new(Present(d.Category), Present(d.Mention),
                    $"{d.DisagreementType}: {d.Resolution}", dSpan));
            }
        }

        var rejected = new List<CompactRejectedCandidate>();
        if (cov?.RejectedCandidates is not null)
        {
            foreach (var r in cov.RejectedCandidates)
            {
                rejected.Add(new(r.Category, null, r.Rule, null, r.VerificationStatus,
                    r.Evidence is null ? null : Span(r.Evidence, sourceText)));
            }
        }
        var quarantinedFacts = canonical.Validation.PersistedValidation.Audit?.QuarantinedFacts;
        if (quarantinedFacts is not null)
        {
            foreach (var q in quarantinedFacts)
            {
                CompactSpan? qSpan = q.SourceStart is >= 0 && q.SourceEnd is int qe && qe > q.SourceStart.Value && qe <= sourceText.Length
                    ? new(q.SourceStart.Value, qe) : null;
                rejected.Add(new(q.EntityType, Present(q.Field), q.RuleId, Present(q.Reason), q.Disposition, qSpan));
            }
        }

        int unresolvedTerminology = canonical.Validation.PersistedValidation.Audit?.UnresolvedTerminologyCount ?? 0;
        if (unresolvedTerminology == 0)
        {
            unresolvedTerminology = medications.Count(m => m.Normalization?.SemanticStatus == "unresolved" || m.Normalization?.Status == "unmatched")
                + investigations.Count(i => i.Normalization?.SemanticStatus == "unresolved" || i.Normalization?.Status == "unmatched");
        }
        CompactTerminologyReview? terminology = unresolvedTerminology > 0 ? new("unresolved", unresolvedTerminology) : null;

        var reviewFindings = new List<string>(canonical.Validation.Findings);
        if (canonical.Validation.PersistedValidation.Dimensions is not null)
        {
            foreach (var dim in canonical.Validation.PersistedValidation.Dimensions)
            {
                if (dim.ErrorCount > 0 || string.Equals(dim.Status, "FAIL", StringComparison.OrdinalIgnoreCase))
                    reviewFindings.Add($"{dim.Dimension} ({dim.Status}): {dim.Summary}");
            }
        }

        // Preserve non-boilerplate storage/legacy limitations (e.g. legacy uncaptured categories or missing coverage)
        var nonStandardLimitations = canonical.Completeness.Limitations
            .Where(l => l.Contains("not captured", StringComparison.OrdinalIgnoreCase)
                || l.Contains("No saved recommendation coverage", StringComparison.OrdinalIgnoreCase)
                || l.Contains("legacy", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var entityReviews = (canonical.Validation.EntityReviews ?? []).Select(er => new CompactEntityReview(
            er.ReviewId, er.EntityType, er.EntityIndex, er.ReviewStatus, er.OriginalEntity, er.CorrectedEntity,
            Span(er.OriginalEvidence, sourceText), er.ReviewAction, er.ReviewerIdentity, er.AuthMode,
            Present(er.ReviewComment), er.ReviewedAt, er.VersionNumber)).ToArray();

        var safetyAlerts = (canonical.Validation.SafetyAlerts ?? []).Select(a => new CompactSafetyAlert(
            a.AlertId, a.Severity, a.Category, a.Title, a.Description, a.InvolvedEntities, a.Recommendation,
            a.AlertType, a.Temporality, Present(a.ThresholdCriterion), Present(a.ObservedFact),
            a.EvidenceQuote is null && a.StartChar is null ? null : Span(a.EvidenceQuote, a.StartChar, a.EndChar, sourceText))).ToArray();

        bool reviewRequired = canonical.Validation.RequiresClinicalReview || allConflicts.Count > 0 || issues.Count > 0 || rejected.Count > 0 || safetyAlerts.Length > 0;
        string verificationStatus = allConflicts.Count > 0 ? "partially_verified" : canonical.Extraction.VerificationStatus;
        string? completenessStatus = canonical.Completeness.Status is "legacy_limited" or "unknown"
            ? canonical.Completeness.Status : null;

        return new CompactClinicalExportDocument(
            SchemaVersion: Version,
            ExtractionId: canonical.Extraction.ExtractionId,
            ExtractedAt: canonical.Extraction.ExtractedAt,
            ExportedAt: canonical.ExportMetadata.ExportedAt.ToString("O"),
            Source: new(
                canonical.Source.Uhid,
                canonical.Source.OpNumber,
                canonical.Source.OpNoteId,
                canonical.Source.SourceHash,
                canonical.Source.SourceVersion,
                Present(canonical.Source.SourceSystem),
                Present(canonical.Source.SourceUpdatedAt),
                sourceText,
                OffsetEncoding),
            Status: new(
                Saved: string.Equals(canonical.Extraction.Status, "saved", StringComparison.OrdinalIgnoreCase),
                Verification: verificationStatus,
                ClinicalApproval: Present(canonical.Extraction.ClinicalApprovalStatus),
                SourceCoverageComplete: canonical.Completeness.SourceCoverageComplete,
                CompletenessStatus: completenessStatus),
            Medications: medications,
            Investigations: investigations,
            FollowUps: followUps,
            CareAdvice: careAdvice,
            OtherRecommendations: otherRecommendations,
            Relationships: crossLinks,
            Review: new(
                Required: reviewRequired,
                Coverage: compactCoverage,
                Issues: NonEmpty(issues),
                RejectedCandidates: NonEmpty(rejected),
                Terminology: terminology,
                Conflicts: NonEmpty(allConflicts),
                Findings: NonEmpty(reviewFindings.Distinct(StringComparer.Ordinal)),
                Limitations: NonEmpty(nonStandardLimitations),
                EntityReviews: entityReviews,
                SafetyAlerts: safetyAlerts),
            AuditRef: new(
                ExtractionId: canonical.Extraction.ExtractionId,
                AuditExportFormat: "audit-json",
                AuditExportSchemaVersion: ClinicalExportProjection.Version,
                AuditExportSha256: auditExportSha256));
    }

    // Verifies strict parity between the compact projection and canonical document: matching IDs,
    // legacy-null category preservation, and exact UTF-16 span-to-quote reconstruction.
    public static void ValidateConsistency(CompactClinicalExportDocument compact, ClinicalExportDocument canonical)
    {
        if (compact.SchemaVersion != Version)
            throw new InvalidOperationException("Compact export schema version mismatch.");
        if (compact.ExtractionId != canonical.Extraction.ExtractionId || compact.AuditRef.ExtractionId != canonical.Extraction.ExtractionId)
            throw new InvalidOperationException("Compact export extraction identity mismatch.");
        if (compact.Source.Uhid != canonical.Source.Uhid || compact.Source.OpNumber != canonical.Source.OpNumber
            || compact.Source.OpNoteId != canonical.Source.OpNoteId || compact.Source.SourceHash != canonical.Source.SourceHash
            || compact.Source.SourceVersion != canonical.Source.SourceVersion)
            throw new InvalidOperationException("Compact export source identity mismatch.");

        string text = compact.Source.Text;
        void CheckSpan(CompactSpan span, string? expectedQuote)
        {
            if (span.Ungrounded == true) return;
            if (span.Start is not int s || span.End is not int e || s < 0 || e <= s || e > text.Length)
                throw new InvalidOperationException("Compact export evidence span is outside source bounds.");
            if (expectedQuote is not null && !string.Equals(text[s..e], expectedQuote, StringComparison.Ordinal))
                throw new InvalidOperationException("Compact export evidence span does not reconstruct its original quote.");
        }

        if (!compact.Medications.Select(m => m.Id).SequenceEqual(canonical.Medications.Select(m => m.Id), StringComparer.Ordinal))
            throw new InvalidOperationException("Compact medication identities do not match canonical export.");
        for (int i = 0; i < compact.Medications.Count; i++)
            CheckSpan(compact.Medications[i].Evidence, canonical.Medications[i].Evidence.Quote);

        if (!compact.Investigations.Select(i => i.Id).SequenceEqual(canonical.Investigations.Select(i => i.Id), StringComparer.Ordinal))
            throw new InvalidOperationException("Compact investigation identities do not match canonical export.");
        for (int i = 0; i < compact.Investigations.Count; i++)
            CheckSpan(compact.Investigations[i].Evidence, canonical.Investigations[i].Evidence.Quote);

        if ((compact.FollowUps is null) != (canonical.FollowUps is null))
            throw new InvalidOperationException("Compact followUps legacy-null distinction mismatch.");
        if (compact.FollowUps is not null && canonical.FollowUps is not null)
        {
            if (!compact.FollowUps.Select(f => f.Id).SequenceEqual(canonical.FollowUps.Select(f => f.Id), StringComparer.Ordinal))
                throw new InvalidOperationException("Compact followUp identities do not match canonical export.");
            for (int i = 0; i < compact.FollowUps.Count; i++)
                CheckSpan(compact.FollowUps[i].Evidence, canonical.FollowUps[i].Evidence.Quote);
        }

        if ((compact.CareAdvice is null) != (canonical.CareAdvice is null))
            throw new InvalidOperationException("Compact careAdvice legacy-null distinction mismatch.");
        if (compact.CareAdvice is not null && canonical.CareAdvice is not null)
        {
            if (!compact.CareAdvice.Select(c => c.Id).SequenceEqual(canonical.CareAdvice.Select(c => c.Id), StringComparer.Ordinal))
                throw new InvalidOperationException("Compact careAdvice identities do not match canonical export.");
            for (int i = 0; i < compact.CareAdvice.Count; i++)
                CheckSpan(compact.CareAdvice[i].Evidence, canonical.CareAdvice[i].Evidence.Quote);
        }

        if ((compact.OtherRecommendations is null) != (canonical.OtherRecommendations is null))
            throw new InvalidOperationException("Compact otherRecommendations legacy-null distinction mismatch.");
        if (compact.OtherRecommendations is not null && canonical.OtherRecommendations is not null)
        {
            if (!compact.OtherRecommendations.Select(o => o.Id).SequenceEqual(canonical.OtherRecommendations.Select(o => o.Id), StringComparer.Ordinal))
                throw new InvalidOperationException("Compact otherRecommendation identities do not match canonical export.");
            for (int i = 0; i < compact.OtherRecommendations.Count; i++)
                CheckSpan(compact.OtherRecommendations[i].Evidence, canonical.OtherRecommendations[i].Evidence.Quote);
        }

        if (compact.Review.Issues is not null)
        {
            foreach (var issue in compact.Review.Issues)
                if (issue.Evidence is not null) CheckSpan(issue.Evidence, null);
        }
        if (compact.Review.RejectedCandidates is not null)
        {
            foreach (var r in compact.Review.RejectedCandidates)
                if (r.Evidence is not null) CheckSpan(r.Evidence, null);
        }
        foreach (var alert in compact.Review.SafetyAlerts)
            if (alert.Evidence is not null) CheckSpan(alert.Evidence, null);
        foreach (var er in compact.Review.EntityReviews)
            CheckSpan(er.OriginalEvidence, null);
    }
}
