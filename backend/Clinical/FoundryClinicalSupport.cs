// Entity-local boundary, relative-dose, route, frequency, and investigation result verification helpers
// supporting ClinicalResultValidator during source grounding of provider candidates.
using System.Text.RegularExpressions;
using Apollo.Backend.Models;
using Apollo.Backend.Nlp;

namespace Apollo.Backend.Clinical;

/// <summary>Source-span support checks for provider candidates. Never generates missing attributes.</summary>
internal static class FoundryClinicalSupport
{
    internal static List<LocalEntitySpan> Boundaries(string source, IReadOnlyList<(int Start, int End)> spans)
        => Boundaries(source, spans, []);

    // Combines provider-detected entity spans with high-confidence local terminology spans to form sibling boundaries.
    internal static List<LocalEntitySpan> Boundaries(
        string source,
        IReadOnlyList<(int Start, int End)> medSpans,
        IReadOnlyList<(int Start, int End)> invSpans)
        => medSpans.Select(s => new LocalEntitySpan("MEDICATION", s.Start, s.End, source[s.Start..s.End], null, "provider"))
            .Concat(invSpans.Select(s => new LocalEntitySpan("INVESTIGATION", s.Start, s.End, source[s.Start..s.End], null, "provider")))
            .Concat(VersionedClinicalTerminology.Recognize(source, "MEDICATION").Where(e =>
                Regex.IsMatch(source[e.End..Math.Min(source.Length, e.End + 45)], @"^\s*(?:\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|units?)\b|tablets?\b|capsules?\b)", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(source[Math.Max(0, e.Start - 35)..e.Start], @"\b(?:start|continue|stop|hold|prescribe|add)\s*$", RegexOptions.IgnoreCase)))
            .DistinctBy(s => (s.Start, s.End)).OrderBy(s => s.Start).ToList();

    // Computes the character span allowed to supply attributes for a single entity, preventing sibling leakage
    // while allowing valid multi-line PDF continuation lines that carry only attributes.
    internal static (int Start, int End) AttributeBounds(string source, LocalEntitySpan entity,
        IReadOnlyList<LocalEntitySpan> entities, EvidenceDto evidence)
    {
        var (left, right) = LocalClinicalScope.Attributes(source, entity, entities);
        // A route prefix following a coordinator belongs to the next medication (only when another entity follows).
        if (entities.Any(e => e.Start >= right))
        {
            var nextPrefix = Regex.Match(source[entity.End..right], @"(?:[,+]|\band\b)\s*(?:IV|IM|SC|SQ|PO|oral|intravenous)\s*$", RegexOptions.IgnoreCase);
            if (nextPrefix.Success) right = entity.End + nextPrefix.Index;
        }
        // Preserve explicitly quoted PDF continuation lines only when they begin with attributes,
        // contain no other entity, and are not a heading or an independent prescription.
        for (int line = 0; line < 4 && right < source.Length && right < evidence.End; line++)
        {
            if (source[right] is not ('\r' or '\n')) break;
            int start = right; while (start < source.Length && source[start] is '\r' or '\n') start++;
            int end = source.IndexOf('\n', start); if (end < 0) end = source.Length;
            end = Math.Min(end, evidence.End!.Value);
            if (start >= end || entities.Any(e => e.Start >= start && e.Start < end)) break;
            if (!Regex.IsMatch(source[start..end], @"^\s*(?:\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|tablets?|capsules?|units?)\b|(?:one|two|three|half)\s+(?:tablets?|capsules?)\b|(?:by mouth|orally|PO|IV|twice daily|once daily|for\s+\d+)\b)", RegexOptions.IgnoreCase)) break;
            right = end;
        }
        return (left, right);
    }

    // Detects BSA-based, weight-based, or time-rate doses (e.g., mg/m2, mg/kg, mcg/kg/min, mL/hr).
    internal static bool RelativeDose(string text) =>
        Regex.IsMatch(
            text.Replace("m²", "m2", StringComparison.Ordinal).Replace('\u03BC', 'u').Replace('\u00B5', 'u'),
            @"(?:\b|(?<=\d))(?:mg|mcg|ug|g|units?|iu|mL)\s*/\s*(?:(?:m\s*2|kg)(?:\s*/\s*(?:min|hr|h|day|dose))?|(?:hr|h|min))\b",
            RegexOptions.IgnoreCase);

    internal static bool TruncatesRelativeDose(string? value, string attributes)
    {
        if (value == null || RelativeDose(value)) return false;
        // A claimed absolute numerator cannot stand in for an explicitly relative or rate-based dose (e.g., mg/m2, mg/kg, mcg/kg/min, units/kg, mL/hr).
        return Regex.Matches(attributes, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|µg|μg|ug|g|units?|iu|mL)\s*/\s*(?:(?:m(?:2|²)|kg)(?:\s*/\s*(?:min|hr|h|day|dose))?|(?:hr|h|min))\b", RegexOptions.IgnoreCase)
            .Any(m => Regex.IsMatch(value.Trim(), "^" + Regex.Escape(Regex.Replace(m.Value, @"\s*/.*$", "")) + "$", RegexOptions.IgnoreCase));
    }

    // Checks whether a proposed route string is lexically supported in the medication's attribute span.
    internal static bool SupportsRoute(string? proposed, string attributes)
    {
        if (proposed == null) return true;
        static string Route(string value) => Regex.Replace(value.Trim().ToLowerInvariant(), @"\s+", " ") switch
        {
            "iv" or "intravenous" or "intravenously" => "iv",
            "po" or "oral" or "orally" or "by mouth" or "per os" => "po",
            "im" or "intramuscular" => "im",
            "sc" or "sq" or "subcutaneous" => "sc",
            var x => x
        };
        string requested = Route(proposed);
        if (requested is "iv" or "po" or "im" or "sc")
        {
            string pattern = requested switch
            {
                "iv" => @"\b(?:IV|intravenous|intravenously)\b",
                "po" => @"\b(?:PO|oral|orally|by mouth|per os)\b",
                "im" => @"\b(?:IM|intramuscular)\b",
                _ => @"\b(?:SC|SQ|subcutaneous)\b"
            };
            return Regex.IsMatch(attributes, pattern, RegexOptions.IgnoreCase);
        }
        if (requested is "iv/po" or "po/iv" or "iv or po" or "po or iv") return Regex.IsMatch(attributes, @"\b(?:IV\s*/\s*PO|PO\s*/\s*IV|IV\s+or\s+PO|PO\s+or\s+IV)\b", RegexOptions.IgnoreCase);
        if (requested is "iv push" or "intravenous push") return Regex.IsMatch(attributes, @"\b(?:IV|intravenous)\s+push\b", RegexOptions.IgnoreCase);
        if (requested is "iv bolus" or "intravenous bolus") return Regex.IsMatch(attributes, @"\b(?:IV|intravenous)\s+bolus\b", RegexOptions.IgnoreCase);
        if (requested is "continuous iv" or "continuous intravenous") return Regex.IsMatch(attributes, @"\bcontinuous\s+(?:IV|intravenous)\b", RegexOptions.IgnoreCase);
        if (requested is "continuous iv infusion" or "continuous intravenous infusion") return Regex.IsMatch(attributes, @"\bcontinuous\s+(?:IV|intravenous)(?:\s+infusion|\s+over\s+\d+\s*(?:h|hr|hrs|hours?))\b", RegexOptions.IgnoreCase);
        if (requested is "iv infusion" or "intravenous infusion" or "infusion") return Regex.IsMatch(attributes, @"\b(?:IV|intravenous)\s+infusion\b", RegexOptions.IgnoreCase);
        if (requested is "oromucosal" or "oral rinse" or "mouthwash" or "topical" or "oral") return Regex.IsMatch(attributes, @"\b(?:mouthwash|oral rinse)\b", RegexOptions.IgnoreCase);
        return false;
    }

    internal static bool SupportsContinuousFrequency(string? value, string attributes)
        => value != null && Regex.IsMatch(value.Trim(), @"^(?:continuous(?:\s+(?:IV|intravenous))?(?:\s+infusion)?(?:\s+over\s+\d+\s*(?:h|hr|hrs|hours?))?|over\s+\d+\s*(?:h|hr|hrs|hours?))$", RegexOptions.IgnoreCase)
            && Regex.IsMatch(attributes, @"\b(?:continuous\s+(?:(?:IV|intravenous)\s+)?(?:infusion|over\s+\d+\s*(?:h|hr|hrs|hours?))|over\s+\d+\s*(?:h|hr|hrs|hours?))\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// Detects a regimen-level cycle frequency (e.g. "mFOLFOX6 + Bevacizumab q14d (Oxaliplatin 85 mg/m2 IV, ...)")
    /// immediately preceding the parenthetical drug list containing this medication. Never borrows doses, strengths, or routes.
    /// </summary>
    internal static string? EnclosingRegimenCycleFrequency(string source, int entityStart)
    {
        var sentence = LocalClinicalScope.Sentence(source, entityStart, entityStart);
        string beforeEntity = source[sentence.Start..entityStart];
        int openParen = beforeEntity.LastIndexOf('(');
        int closeParen = beforeEntity.LastIndexOf(')');
        if (openParen < 0 || closeParen > openParen)
            return null;
        string header = beforeEntity[..openParen];
        var cycle = Regex.Match(header, @"\b(?:q\s*(?:7|14|21|28)\s*d|q\s*[1-4]\s*w|every\s+(?:2|3|4|7|14|21|28)\s*(?:days?|weeks?))\b", RegexOptions.IgnoreCase);
        return cycle.Success ? Regex.Replace(cycle.Value.Trim().ToLowerInvariant(), @"\s+", "") : null;
    }

    internal static bool HasMultiComponentDoses(string attributes)
    {
        var matches = Regex.Matches(attributes, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g)\s*/\s*(?:m2|m²|kg)\b|\b\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|units?)\b", RegexOptions.IgnoreCase);
        return matches.Count >= 2 && Regex.IsMatch(attributes, @"\b(?:then|followed\s+by)\b", RegexOptions.IgnoreCase);
    }

    // Determines whether an investigation has a documented numeric, qualitative, or narrative finding in its local scope.
    internal static bool HasResult(string source, LocalEntitySpan entity, IReadOnlyList<LocalEntitySpan> entities)
    {
        var range = LocalClinicalScope.Attributes(source, entity, entities);
        string before = source[range.Start..entity.Start];
        string after = source[entity.End..range.End];

        // Guard: order/repeat/scheduled instructions are not completed results even if a threshold or date appears.
        if (Regex.IsMatch(before, @"\b(?:order(?:ed)?|obtain|check|send|repeat|report\s+on|attend|schedule[d]?)\b", RegexOptions.IgnoreCase))
            return false;

        // Preceding qualitative finding directly modifying this analyte (e.g., "elevated CEA on surveillance", "Positive rapid urease test")
        if (Regex.IsMatch(before, @"\b(?:elevated|rising|decreased|reduced|low|high|abnormal|normal|positive|negative|reactive|non-reactive)\s+$", RegexOptions.IgnoreCase))
            return true;

        // Entity-local numeric or standard qualitative lab/microbiology result (excluding follow-up time intervals such as "at 1-week follow-up" or "in 48 hours")
        if (Regex.IsMatch(after, @"^\s*(?:(?:was|is|were|of|at|recovered\s+to|rose\s+to|dropped\s+to|fell\s+to|increased\s+to|decreased\s+to|measured(?:\s+at)?|noted\s+at|elevated\s+at|remained(?:\s+at)?)\s+|[:=]\s*)?\d+(?:[.,]\d+)*(?!(?:\s*[-–]\s*|\s+)(?:weeks?|wk|days?|months?|mo|hours?|hrs?|years?|yr|cycles?|follow[- ]up)\b)(?:\s*(?:/uL|/µL|g/dL|mg/dL|mmol/L|mEq/L|%|U/L|IU/L|ng/mL|pg/mL|mIU/L|mL/min))?\b|\b(?:showed|shows|grew|confirmed|revealed|reported|result(?:ed)?|no growth|not detected|negative|positive|normal karyotype)\b", RegexOptions.IgnoreCase))
            return true;

        // Narrative imaging / pathology / molecular report findings after colon (e.g. "CT (23/11/2026): Two new hypodense liver lesions...", "NGS Panel (24/11/2026): KRAS G12D mutant detected...")
        var sentence = LocalClinicalScope.Sentence(source, entity.Start, entity.End);
        string restOfSentence = source[entity.End..sentence.End];
        if (Regex.IsMatch(restOfSentence, @"^\s*(?:\([^)\r\n]{1,30}\)\s*)?:\s*[^\r\n]*\b(?:lesions?|nodules?|mass(?:es)?|metastas[ie]s|effusion|consolidation|infiltrates?|fracture|stenosis|thrombosis|unremarkable|detected|wild-type|mutant|mutation|amplified|absent|present|intact|\d+(?:\.\d+)?\s*(?:cm|mm)\b)", RegexOptions.IgnoreCase))
            return true;

        return false;
    }

    internal static LocalAssertion InvestigationAssertion(string source, LocalEntitySpan entity,
        IReadOnlyList<LocalEntitySpan> entities, IReadOnlyList<ClinicalSection> sections)
    {
        var assertion = ClinicalAssertionClassifier.Classify(source, entity with { Category = "INVESTIGATION" }, entities, sections);
        if (assertion.LegacyStatus is "negated" or "conditional") return assertion;
        if (Regex.IsMatch(LocalClinicalScope.AssertionScope(source, entity, entities), @"\b(?:unclear|uncertain|possibly|may have|cannot confirm)\b", RegexOptions.IgnoreCase)) return assertion;
        var sentence = LocalClinicalScope.Sentence(source,entity.Start,entity.End);
        if (Regex.IsMatch(source[entity.End..sentence.End],@"^\s+report\s+(?:was\s+)?reviewed\b",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return new("report_reviewed","historical","past","none");
        if (HasResult(source, entity, entities)) return new("result_documented", "historical", "past", "none");
        return assertion;
    }

    // Extracts the verbatim documented result value or short narrative finding following an investigation mention.
    internal static string? DocumentedResult(string source, LocalEntitySpan entity, IReadOnlyList<LocalEntitySpan> entities)
    {
        var range = LocalClinicalScope.Attributes(source, entity, entities);
        string after = source[entity.End..range.End];
        var karyotype = Regex.Match(after, @"\b\d{2},[XY]{1,3}\[\d+\]", RegexOptions.IgnoreCase);
        if (karyotype.Success) return karyotype.Value;
        var numeric = Regex.Match(after, @"\b\d+(?:[.,]\d+)*\s*(?:mg/dL|mEq/L|mmol/L|g/dL|/uL|/µL|%|U/L|IU/L|ng/mL|pg/mL|mIU/L|mL/min)(?!\w)", RegexOptions.IgnoreCase);
        if (numeric.Success) return numeric.Value.Trim();
        var qualitative = Regex.Match(after, @"\b(?:grew|showed|revealed|confirmed|no growth|negative|positive|not detected)\b[^.;\r\n]*", RegexOptions.IgnoreCase);
        if (qualitative.Success) return qualitative.Value.Trim();

        var sentence = LocalClinicalScope.Sentence(source, entity.Start, entity.End);
        string restOfSentence = source[entity.End..sentence.End];
        var narrative = Regex.Match(restOfSentence, @"^\s*(?:\([^)\r\n]{1,30}\)\s*)?:\s*(?<finding>[^.;\r\n]{3,160})", RegexOptions.IgnoreCase);
        if (narrative.Success && Regex.IsMatch(narrative.Groups["finding"].Value, @"\b(?:lesions?|nodules?|mass(?:es)?|metastas[ie]s|effusion|consolidation|infiltrates?|unremarkable|detected|wild-type|mutant|mutation|amplified|absent|\d+(?:\.\d+)?\s*(?:cm|mm)\b)", RegexOptions.IgnoreCase))
            return narrative.Groups["finding"].Value.Trim();

        return null;
    }

    /// <summary>
    /// Builds entity clinical context reconciled with the validated assertionStatus so UI and downstream consumers
    /// never see a regex context assertion contradicting the validated clinical assertion.
    /// </summary>
    internal static ClinicalEntityContextDto Context(
        string source,
        LocalEntitySpan entity,
        LocalAssertion sourceAssertion,
        IReadOnlyList<ClinicalSection> sections,
        List<AttributeEvidenceDto>? attributes = null,
        string? validatedAssertionStatus = null,
        string detectionMethod = "foundry_strict_validated",
        string mentionStatus = "accepted_fact_verified")
    {
        string reconciledAssertion = sourceAssertion.Assertion;
        string reconciledTemporality = sourceAssertion.Temporality;

        if (!string.IsNullOrWhiteSpace(validatedAssertionStatus) &&
            !string.Equals(sourceAssertion.LegacyStatus, validatedAssertionStatus, StringComparison.OrdinalIgnoreCase))
        {
            (reconciledAssertion, reconciledTemporality) = validatedAssertionStatus.ToLowerInvariant() switch
            {
                "historical" => (sourceAssertion.Assertion is "completed_course" or "completed" or "result_documented" ? sourceAssertion.Assertion : "historical", "past"),
                "current_medication" => (sourceAssertion.Assertion == "continued" ? "continued" : "current", "current"),
                "new_order" => (entity.Category == "INVESTIGATION"
                    ? (sourceAssertion.Assertion is "scheduled" or "planned" ? sourceAssertion.Assertion : "newly_ordered")
                    : "new", entity.Category == "INVESTIGATION" ? "future" : "current"),
                "conditional" => ("conditional", "conditional"),
                "discontinued" => ("discontinued", "past"),
                "held" => ("held", "current"),
                "allergy" => ("allergy", "unspecified"),
                "negated" => ("negated", "unspecified"),
                _ => ("uncertain", "unspecified")
            };
        }

        return new(
            reconciledAssertion,
            reconciledTemporality,
            new ContextEngine().DetermineSection(entity.Start, sections),
            entity.Start,
            entity.End,
            detectionMethod,
            null,
            mentionStatus,
            attributes ?? []);
    }
}
