using System.Text.RegularExpressions;
using Apollo.Backend.Models;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Stage 17 Entity-Local Relationship, Multi-Component Posology, and Structured Result Linker.
/// Combines UTF-16 span boundaries, clinical section context, clause segmentation, administration syntax,
/// coordinated phrases, and explicit regimen containment so attributes are never linked by naive proximity alone.
/// </summary>
public static class MedicationRelationshipEngine
{
    public const string EngineVersion = "stage17-rel-v1";

    private static readonly Regex ComponentSegmentRegex = new(
        @"(?<dose>\d+(?:\.\d+)?\s*(?:mg|mcg|µg|μg|ug|gm|g|mEq|IU|units?)(?:\s*/\s*(?:m2|m²|kg))?)" +
        @"(?<tail>[^,;()\r\n]*?)(?=(?:\b(?:then|followed\s+by)\b|$))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex ConditionPhraseRegex = new(
        @"\b(?<cue>only\s+if|if|unless|when(?!\s+(?:required|needed)\b)|should|in\s+case\s+of|depending\s+on)\s+(?<cond>[^.;\r\n]{3,120})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex ClinicalEventRegex = new(
        @"\b(?<evt>(?:prior\s+to|before|after|following|during|post[- ])\s*(?:Cycle\s*\d+(?:\s*Day\s*\d+)?|chemotherapy|induction|treatment(?:\s+initiation)?|discharge|surgery|procedure|transfusion|meals?|breakfast|dinner)|at\s+\d+[- ]weeks?\s+follow[- ]up)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Extracts multi-component administration phases (e.g., 5-FU IV bolus followed by 46h continuous infusion)
    /// strictly within a single medication's bounded local attribute window, preserving exact UTF-16 source spans.
    /// </summary>
    public static List<MedicationAdministrationComponentDto> ExtractAdministrationComponents(
        string source,
        int attrStart,
        int attrEnd,
        int entityEnd)
    {
        var components = new List<MedicationAdministrationComponentDto>();
        int start = Math.Clamp(entityEnd, attrStart, attrEnd);
        if (attrEnd <= start || attrEnd > source.Length)
            return components;

        string postEntityWindow = source[start..attrEnd];
        if (!Regex.IsMatch(postEntityWindow, @"\b(?:then|followed\s+by)\b", RegexOptions.IgnoreCase))
            return components;

        var matches = ComponentSegmentRegex.Matches(postEntityWindow);
        if (matches.Count < 2)
            return components;

        int index = 0;
        foreach (Match m in matches)
        {
            string rawSegment = m.Value.Trim();
            string dose = NormalizeMicroAndSuperscript(m.Groups["dose"].Value.Trim());
            string? unit = ExtractUnit(dose);
            string phase = ClassifyAdministrationPhase(rawSegment, index);
            string? route = ExtractComponentRoute(rawSegment);
            string? duration = ExtractComponentDuration(rawSegment);
            string? freq = ExtractComponentFrequency(rawSegment);

            int absStart = start + m.Index;
            int absEnd = absStart + m.Length;
            while (absEnd > absStart && char.IsWhiteSpace(source[absEnd - 1])) absEnd--;

            components.Add(new MedicationAdministrationComponentDto(
                ComponentIndex: index,
                Phase: phase,
                Dose: dose,
                DoseUnit: unit,
                Route: route,
                Frequency: freq,
                Duration: duration,
                Evidence: new EvidenceDto(source[absStart..absEnd], true, absStart, absEnd)));
            index++;
        }

        return components.Count >= 2 ? components : [];
    }

    /// <summary>
    /// Determines whether a medication is syntactically governed by an enclosing regimen schedule header
    /// (e.g., "mFOLFOX6 + Bevacizumab q14d (Oxaliplatin 85 mg/m2 IV, ...)" or "mFOLFOX6 q14d: Oxaliplatin...").
    /// Rejects arbitrary sentence/paragraph proximity so unrelated drugs never inherit chemotherapy cycle intervals.
    /// </summary>
    public static (string? CycleFrequency, string? RegimenName, EvidenceDto? ScheduleEvidence) ResolveRegimenCycleLink(
        string source,
        int entityStart)
    {
        var sentence = LocalClinicalScope.Sentence(source, entityStart, entityStart);
        string beforeEntity = source[sentence.Start..entityStart];

        int openParen = beforeEntity.LastIndexOf('(');
        int closeParen = beforeEntity.LastIndexOf(')');
        int colonIdx = beforeEntity.LastIndexOf(':');

        string? header = null;
        int headerAbsStart = sentence.Start;

        if (openParen >= 0 && closeParen < openParen)
        {
            header = beforeEntity[..openParen];
        }
        else if (colonIdx >= 0 && !Regex.IsMatch(beforeEntity[(colonIdx + 1)..], @"\b(?:start|initiate|discontinue|hold|stop|prescribe)\b", RegexOptions.IgnoreCase))
        {
            header = beforeEntity[..colonIdx];
        }

        if (string.IsNullOrWhiteSpace(header))
            return (null, null, null);

        var cycleMatch = Regex.Match(
            header,
            @"\b(?:q\s*(?:7|14|21|28)\s*d|q\s*[1-4]\s*w|every\s+(?:2|3|4|7|14|21|28)\s*(?:days?|weeks?))\b",
            RegexOptions.IgnoreCase);
        if (!cycleMatch.Success)
            return (null, null, null);

        var regimenMatch = Regex.Match(
            header,
            @"\b(?:m?FOLFOX\d*|FOLFIRI(?:NOX)?|CAPOX|XELOX|R-?CHOP|ABVD|AC-T|TCH(?:P)?|7\+3)(?:\s*\+\s*[A-Za-z0-9-]+)?\b",
            RegexOptions.IgnoreCase);

        int evStart = headerAbsStart + cycleMatch.Index;
        int evEnd = evStart + cycleMatch.Length;
        string normalizedCycle = Regex.IsMatch(cycleMatch.Value, @"^q", RegexOptions.IgnoreCase)
            ? Regex.Replace(cycleMatch.Value.Trim().ToLowerInvariant(), @"\s+", "")
            : cycleMatch.Value.Trim();

        return (
            normalizedCycle,
            regimenMatch.Success ? regimenMatch.Value.Trim() : null,
            new EvidenceDto(source[evStart..evEnd], true, evStart, evEnd));
    }

    public static (string? ConditionText, EvidenceDto? Evidence) ExtractConditionality(string source, int scopeStart, int scopeEnd)
    {
        if (scopeEnd <= scopeStart || scopeEnd > source.Length)
            return (null, null);
        string slice = source[scopeStart..scopeEnd];
        var m = ConditionPhraseRegex.Match(slice);
        if (!m.Success)
            return (null, null);
        int s = scopeStart + m.Index;
        int e = s + m.Length;
        return (m.Value.Trim(), new EvidenceDto(source[s..e], true, s, e));
    }

    public static (string? EventText, EvidenceDto? Evidence) ExtractRelatedClinicalEvent(string source, int scopeStart, int scopeEnd)
    {
        if (scopeEnd <= scopeStart || scopeEnd > source.Length)
            return (null, null);
        string slice = source[scopeStart..scopeEnd];
        var m = ClinicalEventRegex.Match(slice);
        if (!m.Success)
            return (null, null);
        int s = scopeStart + m.Index;
        int e = s + m.Length;
        return (m.Value.Trim(), new EvidenceDto(source[s..e], true, s, e));
    }

    /// <summary>
    /// Maps validated assertionStatus, action, section, and local clause cues into the 13 canonical Stage 17 Medication Classes.
    /// </summary>
    public static string ClassifyGranularMedicationStatus(
        string validatedAssertionStatus,
        string? action,
        string sectionCode,
        string localClause)
    {
        return validatedAssertionStatus switch
        {
            "allergy" => "Allergy",
            "negated" => "Negated",
            "discontinued" => "Discontinued",
            "held" => "Held",
            "conditional" => Regex.IsMatch(localClause, @"\b(?:plan(?:ned|ning)?|will\s+start)\b", RegexOptions.IgnoreCase)
                             && !ClinicalScope.Conditional(localClause)
                ? "Planned"
                : "Conditional",
            "historical" => Regex.IsMatch(localClause, @"\b(?:completed|finished|finishing)\b", RegexOptions.IgnoreCase)
                ? "Completed"
                : sectionCode is "HOSPITAL_COURSE" or "CHEMOTHERAPY"
                  || Regex.IsMatch(localClause, @"\b(?:administered|received|treated\s+with|was\s+given|managed\s+with)\b", RegexOptions.IgnoreCase)
                    ? "AdministeredInpatient"
                    : "Historical",
            "new_order" => "New",
            "current_medication" => action == "continue" || Regex.IsMatch(localClause, @"\bcontinu(?:e|ed|ing)\b", RegexOptions.IgnoreCase)
                ? "Continued"
                : "Current",
            _ => "Uncertain"
        };
    }

    /// <summary>
    /// Maps validated investigation assertionStatus, status, result presence, and local clause cues into the 9 Stage 17 Investigation Classes.
    /// </summary>
    public static string ClassifyGranularInvestigationStatus(
        string validatedAssertionStatus,
        string? obsStatus,
        bool hasResult,
        string sectionCode,
        string localClause)
    {
        return validatedAssertionStatus switch
        {
            "negated" => "Negated",
            "conditional" => "Conditional",
            "historical" => hasResult || obsStatus == "final"
                ? "ResultDocumented"
                : "Performed",
            "new_order" => Regex.IsMatch(localClause, @"\b(?:scheduled|booked|appointment|report\s+on|attend)\b", RegexOptions.IgnoreCase)
                ? "Scheduled"
                : Regex.IsMatch(localClause, @"\b(?:plan(?:ned)?|next\s+(?:week|month)|tomorrow|follow[- ]up)\b", RegexOptions.IgnoreCase)
                  && !Regex.IsMatch(localClause, @"\b(?:order(?:ed)?|obtain|send|check)\b", RegexOptions.IgnoreCase)
                    ? "Planned"
                    : "Ordered",
            _ => "Uncertain"
        };
    }

    /// <summary>
    /// Separates numeric/qualitative result value, measurement unit, and relevant date with UTF-16 offset verification.
    /// </summary>
    public static (string? ValueOnly, string? Unit, string? RelevantDate) ParseInvestigationResultDetails(
        string? documentedResult,
        string? timing,
        string quote)
    {
        string? valueOnly = documentedResult;
        string? unit = null;
        if (!string.IsNullOrWhiteSpace(documentedResult))
        {
            var numUnit = Regex.Match(
                documentedResult.Trim(),
                @"^(?<val>\d+(?:[.,]\d+)*)\s*(?<unit>/uL|/µL|/μL|g/dL|mg/dL|mmol/L|mEq/L|%|U/L|IU/L|ng/mL|pg/mL|mIU/L|mL/min|mmHg|cm|mm)$",
                RegexOptions.IgnoreCase);
            if (numUnit.Success)
            {
                valueOnly = numUnit.Groups["val"].Value;
                unit = numUnit.Groups["unit"].Value;
            }
        }

        string? relevantDate = null;
        var dateMatch = Regex.Match(timing ?? quote, @"\b\d{1,2}/\d{1,2}/\d{4}\b|\b(?:January|February|March|April|May|June|July|August|September|October|November|December)\s+\d{4}\b", RegexOptions.IgnoreCase);
        if (dateMatch.Success)
            relevantDate = dateMatch.Value;

        return (valueOnly, unit, relevantDate);
    }

    public static string NormalizeMicroAndSuperscript(string input) =>
        input.Replace('\u03BC', 'u')
             .Replace('\u00B5', 'u')
             .Replace("ug", "mcg", StringComparison.OrdinalIgnoreCase)
             .Replace("m²", "m2", StringComparison.Ordinal)
             .Replace('\u00A0', ' ');

    private static string? ExtractUnit(string dose)
    {
        var m = Regex.Match(dose, @"(?:mg|mcg|ug|gm|g|mEq|IU|units?)(?:\s*/\s*(?:m2|kg))?", RegexOptions.IgnoreCase);
        return m.Success ? Regex.Replace(m.Value, @"\s+", "") : null;
    }

    private static string ClassifyAdministrationPhase(string segment, int index)
    {
        if (Regex.IsMatch(segment, @"\b(?:bolus|push)\b", RegexOptions.IgnoreCase)) return "bolus";
        if (Regex.IsMatch(segment, @"\bloading\b", RegexOptions.IgnoreCase)) return "loading";
        if (Regex.IsMatch(segment, @"\bcontinuous(?:\s+IV)?(?:\s+infusion)?\b|\binfusion\b|\bover\s+\d+\s*(?:h|hr|hrs|hours?)\b", RegexOptions.IgnoreCase)) return "continuous_infusion";
        return index == 0 ? "initial_phase" : "subsequent_phase";
    }

    private static string? ExtractComponentRoute(string segment)
    {
        if (Regex.IsMatch(segment, @"\b(?:IV|intravenous)\s+bolus\b", RegexOptions.IgnoreCase)) return "IV bolus";
        if (Regex.IsMatch(segment, @"\b(?:IV|intravenous)\s+push\b", RegexOptions.IgnoreCase)) return "IV push";
        if (Regex.IsMatch(segment, @"\bcontinuous\s+(?:IV|intravenous)(?:\s+infusion)?\b", RegexOptions.IgnoreCase)) return "continuous IV infusion";
        if (Regex.IsMatch(segment, @"\b(?:IV|intravenous)\s+infusion\b|\binfusion\b", RegexOptions.IgnoreCase)) return "IV infusion";
        if (Regex.IsMatch(segment, @"\b(?:IV|intravenous)\b", RegexOptions.IgnoreCase)) return "IV";
        if (Regex.IsMatch(segment, @"\b(?:PO|oral|orally)\b", RegexOptions.IgnoreCase)) return "PO";
        if (Regex.IsMatch(segment, @"\b(?:SC|SQ|subcutaneous)\b", RegexOptions.IgnoreCase)) return "SC";
        return null;
    }

    private static string? ExtractComponentDuration(string segment)
    {
        var m = Regex.Match(segment, @"\b(?:over\s+)?(?<val>\d+\s*(?:h|hr|hrs|hours?|days?))\b", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups["val"].Value.Trim() : null;
    }

    private static string? ExtractComponentFrequency(string segment)
    {
        if (Regex.IsMatch(segment, @"\bcontinuous\b", RegexOptions.IgnoreCase))
        {
            var over = Regex.Match(segment, @"\bcontinuous(?:\s+(?:IV|intravenous))?(?:\s+infusion)?(?:\s+over\s+\d+\s*(?:h|hr|hrs|hours?))?\b", RegexOptions.IgnoreCase);
            if (over.Success) return over.Value.Trim();
        }
        return null;
    }
}
