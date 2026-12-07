// Post-validation clinical review pass that flags complex regimens, incomplete prescriptions,
// duplicate medication mentions, and reduced coverage while preserving append-only audit counts.
using System.Text.RegularExpressions;
using Apollo.Backend.Models;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Applies deterministic clinician-review flags and safety safeguards for ambiguous, changing,
/// weight-based, or incomplete prescriptions without erasing prior quarantine audit records.
/// </summary>
public static class ClinicalReview
{
    private const string WeightBasedDosePattern = @"(?:\b|(?<=\d))(?:mg|mcg|µg|μg|ug|g|units?|iu)\s*/\s*kg\b";

    /// <summary>
    /// Returns true when a medication's local clause contains tapering, titration, weight-based dosing,
    /// multi-step sequencing, or ambiguous/conflicting change language requiring clinician verification.
    /// </summary>
    public static bool IsComplex(string scope) => Regex.IsMatch(scope,
        @"\b(taper\w*|titrate\w*|restart\w*|then|followed\s+by|conflicting|unclear)\b|" + WeightBasedDosePattern + @"|\b(?:increase|decrease|reduce)\b.*\bfrom\b.*\bto\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// Enriches validated medications and investigations with review flags and findings,
    /// clears scalar posology fields when weight-based or ambiguous regimens risk miscalculation,
    /// and reconciles aggregate warning counts and validation dimensions.
    /// </summary>
    public static ClinicalExtractionResponse Apply(ClinicalExtractionResponse result, bool reducedCoverage = false)
    {
        var medSpans = result.Medications
            .Where(m => m.Provenance?.ClinicalContext != null)
            .Select(m => new LocalEntitySpan("MEDICATION", m.Provenance!.ClinicalContext!.SourceStart, m.Provenance.ClinicalContext.SourceEnd, m.Name, null, m.Provenance.Provider))
            .ToList();

        var medications = result.Medications.Select(m =>
        {
            var flags = m.QualityFlags.ToList();
            var findings = m.Findings.ToList();
            void Flag(string code, string field, string message)
            {
                if (!flags.Contains(code)) { flags.Add(code); findings.Add(new(code, "warning", field, message)); }
            }

            // Evaluate complexity strictly within this medication's own local attribute span when source coordinates exist,
            // preventing a weight-based or multi-step sibling drug on the same line from erasing unrelated medications' doses.
            string entityLocalClause = m.Evidence.Quote;
            bool hasSiblingMedInQuote = false;
            if (!string.IsNullOrEmpty(result.NoteText) && m.Provenance?.ClinicalContext is { } ctx &&
                ctx.SourceStart >= 0 && ctx.SourceEnd <= result.NoteText.Length && ctx.SourceEnd > ctx.SourceStart)
            {
                var entitySpan = new LocalEntitySpan("MEDICATION", ctx.SourceStart, ctx.SourceEnd, m.Name, null, m.Provenance.Provider);
                var localRange = LocalClinicalScope.Attributes(result.NoteText, entitySpan, medSpans);
                if (localRange.End > localRange.Start && localRange.End <= result.NoteText.Length)
                    entityLocalClause = result.NoteText[localRange.Start..localRange.End].Trim();
                if (m.Evidence.Start is int qStart && m.Evidence.End is int qEnd)
                    hasSiblingMedInQuote = medSpans.Any(other => (other.Start != ctx.SourceStart || other.End != ctx.SourceEnd) && other.Start >= qStart && other.End <= qEnd);
            }

            var revised = m;
            if (IsComplex(entityLocalClause))
            {
                Flag("COMPLEX_REGIMEN_REVIEW", "instructions", "A multi-step, changing, or weight-based regimen requires clinician verification against source instructions.");
                bool genuinelyAmbiguousOrChanging = Regex.IsMatch(entityLocalClause,
                    @"\brestart\w*\b|\b(?:conflicting|unclear)\b|\b(?:increase|decrease|reduce)\b.*\bfrom\b.*\bto\b",
                    RegexOptions.IgnoreCase);
                bool hasVerifiedSingleRelativeDose = m.Dose != null &&
                    FoundryClinicalSupport.RelativeDose(m.Dose) &&
                    !Regex.IsMatch(entityLocalClause, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g)\b(?!\s*/\s*(?:m2|m²|kg))", RegexOptions.IgnoreCase) &&
                    (m.Provenance?.ClinicalContext?.Attributes.Any(a => (a.Field == "dose" || a.Field.StartsWith("dose_component_", StringComparison.Ordinal)) &&
                        a.Value.Equals(m.Dose, StringComparison.OrdinalIgnoreCase)) == true ||
                     entityLocalClause.Contains(m.Dose, StringComparison.OrdinalIgnoreCase));

                bool hadStrippedAttr = flags.Contains("PARTIAL_FACT_QUARANTINED");
                string defaultClause = hasSiblingMedInQuote ? entityLocalClause : m.Evidence.Quote;
                bool hasWeightBasedDose = Regex.IsMatch(entityLocalClause, WeightBasedDosePattern, RegexOptions.IgnoreCase);
                bool clearingScalarFields = genuinelyAmbiguousOrChanging || (hasWeightBasedDose && !hasVerifiedSingleRelativeDose);
                string? fallbackInstructions = hadStrippedAttr
                    ? m.Instructions
                    : clearingScalarFields && (m.Instructions == null || (hasWeightBasedDose && !Regex.IsMatch(m.Instructions, WeightBasedDosePattern, RegexOptions.IgnoreCase)))
                        ? defaultClause
                        : (m.Instructions ?? defaultClause);

                revised = clearingScalarFields
                    ? revised with { Strength = null, Dose = null, DoseUnit = null, Frequency = null, Duration = null, Instructions = fallbackInstructions }
                    : revised with { Instructions = fallbackInstructions };
            }

            if (m.AssertionStatus is "new_order" or "current_medication" &&
                (revised.Dose == null || revised.Frequency == null || revised.Route == null))
            {
                var missingFields = new List<string>();
                if (revised.Dose == null) missingFields.Add("dose (administered form quantity; product strength alone does not specify administered dose)");
                if (revised.Route == null) missingFields.Add("route");
                if (revised.Frequency == null) missingFields.Add("frequency");
                Flag("INCOMPLETE_PRESCRIPTION", "dose", $"Unresolved prescription attributes: {string.Join(", ", missingFields)}. Human review is required.");
            }
            if (result.Medications.Count(other => other.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) > 1)
                Flag("MULTIPLE_MENTIONS_REVIEW", "instructions", "Multiple mentions of this medication are retained separately. Review their timing and any conflicting directions.");
            if (reducedCoverage) Flag("LOCAL_COVERAGE_REDUCED", "name", "Source coverage requires review for missing entities and attributes.");
            return revised with { QualityFlags = flags, Findings = findings };
        }).ToList();

        var investigations = result.Investigations.Select(i =>
        {
            if (!reducedCoverage) return i;
            var flags = i.QualityFlags.ToList();
            var findings = i.Findings.ToList();
            void Flag(string code, string severity, string field, string message)
            {
                if (!flags.Contains(code)) { flags.Add(code); findings.Add(new(code, severity, field, message)); }
            }
            if (i.Timing == null && i.AssertionStatus == "new_order")
                Flag("TIMING_NOT_DOCUMENTED", "warning", "timing", "No supported timing was extracted. Review the source; no schedule has been assumed.");
            if (i.Specimen == null && i.ClinicalCategory == "laboratory")
                Flag("SPECIMEN_NOT_DOCUMENTED", "info", "specimen", "Specimen is not explicit in this test's source evidence; no default specimen has been assigned.");
            Flag("LOCAL_COVERAGE_REDUCED", "warning", "name", "Investigation coverage requires review for missing or incomplete findings.");
            return i with { QualityFlags = flags, Findings = findings };
        }).ToList();

        // Append-only validation summary reconciliation: NEVER erase quarantined facts, completeness warnings, or audit records.
        var existingAudit = result.ValidationSummary.Audit;
        int preservedQuarantineCount = existingAudit?.QuarantinedFacts.Count ?? 0;
        int preservedCompletenessCount = existingAudit?.CompletenessWarningsCount ?? 0;
        var syntheticQuarantinePlaceholders = Enumerable.Range(0, preservedQuarantineCount)
            .Select(n => new FindingDto("ENTITY_QUARANTINED_FOR_REVIEW", "warning", "validation", $"Preserved quarantined fact #{n + 1}"))
            .ToList();
        var syntheticCompletenessPlaceholders = Enumerable.Range(0, preservedCompletenessCount)
            .Select(n => new FindingDto("UNEXTRACTED_SOURCE_MEDICATION_REVIEW", "warning", "completeness", $"Preserved completeness warning #{n + 1}"))
            .ToList();

        var entityFindings = medications.SelectMany(m => m.Findings).Concat(investigations.SelectMany(i => i.Findings)).ToList();
        int totalErrors = Math.Max(result.ValidationSummary.ErrorCount, entityFindings.Count(f => f.Severity == "error"));
        int totalWarnings = Math.Max(
            result.ValidationSummary.WarningCount,
            entityFindings.Count(f => f.Severity == "warning") + preservedQuarantineCount + preservedCompletenessCount);

        var updatedDimensions = ClinicalResultValidator.BuildValidationDimensions(
            medications,
            investigations,
            syntheticQuarantinePlaceholders,
            syntheticCompletenessPlaceholders,
            result.SafetyAlerts ?? [],
            existingAudit?.RemovedAttributesCount ?? 0);

        if (result.ValidationSummary.Dimensions is { Count: > 0 } existingDims && preservedCompletenessCount == 0)
        {
            var completenessDim = existingDims.FirstOrDefault(d => d.Dimension == "EntityCompleteness");
            if (completenessDim != null)
            {
                updatedDimensions = updatedDimensions.Select(d => d.Dimension == "EntityCompleteness" ? completenessDim : d).ToList();
            }
        }

        return result with
        {
            Medications = medications,
            Investigations = investigations,
            ValidationSummary = new(
                result.ValidationSummary.HasErrors || totalErrors > 0,
                totalErrors,
                totalWarnings,
                updatedDimensions,
                existingAudit)
        };
    }
}
