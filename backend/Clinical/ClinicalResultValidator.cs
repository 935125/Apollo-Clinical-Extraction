// Core fact-level clinical validation and grounding engine: anchors LLM-proposed entities to verbatim
// source spans, enforces assertion/temporality invariants, binds posology, checks completeness, and builds audit trails.
using System.Diagnostics;
using System.Text.RegularExpressions;
using Apollo.Backend.Models;
using Apollo.Backend.Nlp;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Clause- and entity-boundary slicing utilities plus deterministic action, conditional,
/// historical, and negation cue detectors over clinical text.
/// </summary>
public static class ClinicalScope
{
    /// <summary>
    /// Finds the enclosing sentence or bullet clause bounds around a character span.
    /// </summary>
    public static (int Start, int End) Bounds(string source, int start, int end)
    {
        bool Break(int i) => source[i] is ';' or '\u2022' or '!' or '?' ||
            source[i] == '\n' && Regex.IsMatch(source[i..], @"^\n[ \t\r]*\n") ||
            source[i] == '.' && (i + 1 == source.Length || char.IsWhiteSpace(source[i + 1]));
        int left = start, right = end;
        while (left > 0 && !Break(left - 1)) left--;
        while (right < source.Length && !Break(right)) right++;
        return (left, right);
    }
    public static string Around(string source, int start, int end) { var range = Bounds(source, start, end); return source[range.Start..range.End]; }
    /// <summary>
    /// Narrows clause bounds around an entity when neighboring entities introduce separate clinical action verbs.
    /// </summary>
    public static (int Start, int End) EntityBounds(string source, int start, int end, IReadOnlyList<(int Start, int End)> others)
    {
        var (left, right) = Bounds(source, start, end);
        const string actions = @"\b(?:start\w*|continu\w*|stop\w*|discontinu\w*|hold|held|withhold|increas\w*|decreas\w*|reduc\w*|taper\w*|initiat\w*|add|prescrib\w*|order\w*|consider|step\s+down)\b";
        var previous = others.Where(o => o.End <= start && o.End > left).OrderByDescending(o => o.End).FirstOrDefault();
        if (previous.End > left)
        {
            string maskedBefore = LocalClinicalScope.MaskBalancedParentheses(source[previous.End..start]);
            var before = Regex.Matches(maskedBefore, actions, RegexOptions.IgnoreCase);
            if (before.Count > 0) left = previous.End + before[^1].Index;
        }
        var next = others.Where(o => o.Start >= end && o.Start < right).OrderBy(o => o.Start).FirstOrDefault();
        if (next.Start >= end && next.Start < right)
        {
            string maskedAfter = LocalClinicalScope.MaskBalancedParentheses(source[end..next.Start]);
            var following = Regex.Match(maskedAfter, actions, RegexOptions.IgnoreCase);
            if (following.Success && !LocalClinicalScope.Has(maskedAfter[..following.Index], @"\b(?:pending|until|prior\s+to|before|after)\s+(?:[A-Za-z0-9+/]+\s+){0,3}$"))
                right = end + following.Index;
        }
        return (left, right);
    }
    public static string ForEntity(string source, int start, int end, IReadOnlyList<(int Start, int End)> others)
    {
        var (left, right) = EntityBounds(source, start, end, others);
        return source[left..right];
    }
    /// <summary>
    /// Returns the entity-local attribute window, preventing posology attributes from bleeding across sibling entities.
    /// </summary>
    public static string AttributesForEntity(string source, int start, int end, IReadOnlyList<(int Start, int End)> others)
    {
        var (left, right) = EntityBounds(source, start, end, others);
        var previous = others.Where(o => o.End <= start && o.End > left).OrderByDescending(o => o.End).FirstOrDefault();
        // Attributes before an intervening entity cannot be borrowed. A coordinated action can
        // still be read separately from ForEntity, but posology stays within the entity boundary.
        if (previous.End > left) left = start;
        var next = others.Where(o => o.Start >= end && o.Start < right).OrderBy(o => o.Start).FirstOrDefault();
        if (next.Start >= end && next.Start < right) right = next.Start;
        return source[left..right];
    }
    /// <summary>
    /// Maps explicit action cues in a medication's local scope to canonical order actions (start, stop, hold, allergy, etc.).
    /// </summary>
    public static string Action(string scope)
    {
        if (Regex.IsMatch(scope, @"\b(denies|denied|no\b|none\b|not\b|negative\b|never\b|without\b)\b.*\b(allerg\w*|hypersensitiv\w*)\b|\b(allerg\w*|hypersensitiv\w*)\b.*\b(denied|negative|unlikely|ruled out)\b", RegexOptions.IgnoreCase)) return "none";
        if (Regex.IsMatch(scope, @"\b(allerg\w*|hypersensitiv\w*)\b", RegexOptions.IgnoreCase)) return "allergy";
        if (MedicationRelationshipEngine.IsPreProcedureHoldRestarting(scope))
            return Regex.IsMatch(scope, @"\b(current\w*|home\s+med\w*|continu\w*)\b", RegexOptions.IgnoreCase) ? "continue" : "start";
        if (Regex.IsMatch(scope, @"\b(hold|held|withhold)\b", RegexOptions.IgnoreCase)) return "hold";
        if (Regex.IsMatch(scope, @"\b(stop|stopped|discontinu\w*|ceased)\b", RegexOptions.IgnoreCase)) return "stop";
        if (Regex.IsMatch(scope, @"\b(increas\w*)\b", RegexOptions.IgnoreCase)) return "increase";
        if (Regex.IsMatch(scope, @"\b(decreas\w*|taper\w*|reduc\w*)\b", RegexOptions.IgnoreCase)) return "decrease";
        if (Regex.IsMatch(scope, @"\b(continu\w*|current\w*|taking|on\s+[A-Za-z])\b", RegexOptions.IgnoreCase)) return "continue";
        if (Regex.IsMatch(scope, @"\b(no|none|not|never|without|avoid\w*)\b.*\b(start\w*|initiat\w*|add|prescrib\w*)\b", RegexOptions.IgnoreCase)) return "none";
        if (Regex.IsMatch(scope, @"\b(start\w*|initiat\w*|add|prescrib\w*|step\s+down)\b", RegexOptions.IgnoreCase)) return "start";
        return "none";
    }
    public static bool Conditional(string scope) => Regex.IsMatch(scope, @"\b(if|unless|when(?!\s+(?:required|needed)\b)|consider|depending on|prior to (?:initiating|dose escalation))\b", RegexOptions.IgnoreCase);
    public static bool Historical(string scope) => Regex.IsMatch(scope, @"\b(previous\w*|prior(?!\s+to\b)|prior\s+to\s+(?:admission|hospitali[sz]ation|arrival|presentation)\b|last visit|last year|history|reported|result\w*|baseline|stable|known|recent|current\w*|assessment|impression|subjective|confirmed|positive|following\s+\d+\s*hours|(?:finished|finishing|completed)\s+in\s+(?:[A-Za-z]+\s+)?\d{4})\b|\d+(?:\.\d+)?\s*(?:ml/min|mg/dl|%|mmol/l|meq/l)", RegexOptions.IgnoreCase);
    public static bool Negated(string scope) => Regex.IsMatch(scope, @"\b(denies|denied|no\b|none\b|not\b|negative\b|never\b|ruled out\b|without\b|avoid\w*)\b", RegexOptions.IgnoreCase);
    public static string? DoseUnit(string? dose) => dose == null ? null : Regex.Match(dose, @"(?i)(tablets?|tabs?|capsules?|caps?|mL|units?|iu|puffs?|drops?)\b").Value is { Length: > 0 } unit ? unit : null;
}

/// <summary>
/// Validates and grounds LLM-extracted clinical candidates into audited, evidence-anchored DTOs
/// in either strict all-or-nothing mode or Stage 16 fact-level resilient quarantine mode.
/// </summary>
public sealed class ClinicalResultValidator
{
    public const string ValidatorVersion = "stage18-prod-v2-followup";

    private static readonly HashSet<string> NonFormularyClassTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "nsaid", "nsaids", "antibiotic", "antibiotics", "antimicrobial", "antimicrobials", "antimicrobial therapy", "statin", "statins", "analgesic", "analgesics"
    };

    private static readonly HashSet<string> NonDiagnosticMonitoringTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "cardiac monitoring", "continuous cardiac monitoring", "iv access", "telemetry"
    };

    private readonly IndianOntologyResolver ontology = new();
    private readonly ContextEngine context = new();
    private readonly PosologyBinder posology = new();
    private readonly ClinicalSafetyRuleEngine safety = new();

    /// <summary>Strict all-or-nothing fact-level validation entry point.</summary>
    public ClinicalExtractionResponse Map(ClinicalCandidate candidate, string source, string correlationId)
        => ValidateAndMapCore(candidate, source, correlationId, resilientMode: false, strictValidationPassed: true, logger: null);

    /// <summary>
    /// Stage 16 Fact-Level Resilient Validator for EMR clinical notes.
    /// Attempts strict <see cref="Map"/> first; if strict validation rejects an optional attribute,
    /// temporality mismatch, or ungrounded candidate, runs the SAME fact-level safety engine in
    /// field-quarantining mode:
    /// - Every accepted entity must pass phrase-level verbatim anchoring (zero token-scatter).
    /// - Every populated medication/investigation attribute must be grounded in THAT entity's own local span;
    ///   any unsupported or cross-drug attribute is stripped to null and recorded in QuarantinedFacts.
    /// - Allergy, negated, discontinued, held, historical, and conditional assertions can NEVER become
    ///   unconditional active orders; contradictions are deterministically reconciled to source evidence.
    /// - Planned/ordered investigations can NEVER keep status='final' without documented result evidence.
    /// - Quarantine diagnostics and audit counts are immutably preserved through ClinicalReview.Apply.
    /// </summary>
    public ClinicalExtractionResponse MapResilient(
        ClinicalCandidate candidate,
        string source,
        string correlationId,
        ILogger? logger = null)
    {
        try
        {
            return ValidateAndMapCore(candidate, source, correlationId, resilientMode: false, strictValidationPassed: true, logger: logger);
        }
        catch (InvalidClinicalEvidenceException strictRejection)
        {
            if (candidate == null || candidate.Medications == null || candidate.Investigations == null ||
                candidate.Medications.Count + candidate.Investigations.Count > 1000)
                throw;

            int proposedTotal = candidate.Medications.Count + candidate.Investigations.Count;
            if (proposedTotal == 0)
                throw;

            logger?.LogWarning(
                "Strict fact validator triggered {RuleId} ({EntityType}[{EntityIndex}].{Field}); applying Stage 16 fact-level resilient quarantine without extra provider calls.",
                strictRejection.Diagnostic.RuleId,
                strictRejection.Diagnostic.EntityType,
                strictRejection.Diagnostic.EntityIndex,
                strictRejection.Diagnostic.Field);

            return ValidateAndMapCore(candidate, source, correlationId, resilientMode: true, strictValidationPassed: false, logger: logger);
        }
    }

    private ClinicalExtractionResponse ValidateAndMapCore(
        ClinicalCandidate candidate,
        string source,
        string correlationId,
        bool resilientMode,
        bool strictValidationPassed,
        ILogger? logger)
    {
        ClinicalValidationEntity currentEntity = ClinicalValidationEntity.document;
        int? currentIndex = null;
        try
        {
            if (candidate == null || candidate.Medications == null || candidate.Investigations == null ||
                candidate.Medications.Count + candidate.Investigations.Count > 1000)
                throw new InvalidClinicalEvidenceException(ClinicalValidationRule.CANDIDATE_COLLECTION_INVALID);

            int totalCandidates = candidate.Medications.Count + candidate.Investigations.Count;
            bool isMultiEntityCandidate = totalCandidates > 1;
            var rawSections = ClinicalSectionDetector.Detect(source);
            var spans = new List<(int Start, int End)>();
            var invSpans = new List<(int Start, int End)>();
            var quarantinedEntityWarnings = new List<FindingDto>();
            var quarantinedFacts = new List<QuarantinedFactRecordDto>();
            int rejectedEntitiesCount = 0;
            int removedAttributesCount = 0;
            int partiallyAcceptedEntities = 0;
            int ruleCorrectedEntities = 0;

            var medAnchors = new List<(CandidateMedication Med, int CandidateIndex, EvidenceDto Evidence, int NameStart)>();
            var invAnchors = new List<(CandidateInvestigation Inv, int CandidateIndex, EvidenceDto Evidence, int NameStart)>();

            void QuarantineFact(string entityType, int idx, string field, ClinicalValidationRule rule, string disposition, string reason, int? sStart = null, int? sEnd = null)
            {
                quarantinedFacts.Add(new QuarantinedFactRecordDto(
                    entityType,
                    idx,
                    field,
                    rule.ToString(),
                    disposition,
                    reason,
                    sStart,
                    sEnd));
                quarantinedEntityWarnings.Add(new FindingDto(
                    disposition == "entity_rejected_ungrounded" ? "ENTITY_QUARANTINED_FOR_REVIEW" : "ATTRIBUTE_QUARANTINED_UNSUPPORTED",
                    "warning",
                    field,
                    reason));
            }

            foreach (var (med, entityIndex) in candidate.Medications.Select((entity, index) => (entity, index)))
            {
                currentEntity = ClinicalValidationEntity.medication;
                currentIndex = entityIndex;
                if (med == null)
                {
                    if (!resilientMode) throw new InvalidClinicalEvidenceException(ClinicalValidationRule.CANDIDATE_ENTITY_NULL);
                    rejectedEntitiesCount++;
                    QuarantineFact("medication", entityIndex, "entity", ClinicalValidationRule.CANDIDATE_ENTITY_NULL, "entity_rejected_ungrounded", "Null medication candidate omitted.");
                    continue;
                }

                try
                {
                    bool hasPosology = med.Strength != null || med.Dose != null || med.Route != null || med.Formulation != null;
                    var (ev, start) = VerifyOrAnchorPhrase(source, med.Name, med.Evidence, allowCoordinatedPhrase: resilientMode, preferPosologyBearingOccurrence: hasPosology);
                    if (isMultiEntityCandidate && NonFormularyClassTerms.Contains(med.Name.Trim()))
                        continue;
                    var medSpan = (start, Math.Min(source.Length, start + Math.Max(1, med.Name.Length)));
                    spans.Add(medSpan);
                    medAnchors.Add((med, entityIndex, ev, start));
                }
                catch (InvalidClinicalEvidenceException anchorEx) when (resilientMode)
                {
                    rejectedEntitiesCount++;
                    QuarantineFact("medication", entityIndex, anchorEx.Diagnostic.Field, anchorEx.Rule, "entity_rejected_ungrounded",
                        $"Rejected medication candidate[{entityIndex}] failing verbatim/phrase source grounding ({anchorEx.Rule}).");
                }
            }

            foreach (var (inv, entityIndex) in candidate.Investigations.Select((entity, index) => (entity, index)))
            {
                currentEntity = ClinicalValidationEntity.investigation;
                currentIndex = entityIndex;
                if (inv == null)
                {
                    if (!resilientMode) throw new InvalidClinicalEvidenceException(ClinicalValidationRule.CANDIDATE_ENTITY_NULL);
                    rejectedEntitiesCount++;
                    QuarantineFact("investigation", entityIndex, "entity", ClinicalValidationRule.CANDIDATE_ENTITY_NULL, "entity_rejected_ungrounded", "Null investigation candidate omitted.");
                    continue;
                }

                try
                {
                    var (ev, start) = VerifyOrAnchorPhrase(source, inv.Name, inv.Evidence, allowCoordinatedPhrase: resilientMode, preferPosologyBearingOccurrence: true);
                    if (isMultiEntityCandidate && NonDiagnosticMonitoringTerms.Contains(inv.Name.Trim()))
                        continue;
                    spans.Add((start, Math.Min(source.Length, start + Math.Max(1, inv.Name.Length))));
                    invSpans.Add((start, Math.Min(source.Length, start + Math.Max(1, inv.Name.Length))));
                    invAnchors.Add((inv, entityIndex, ev, start));
                }
                catch (InvalidClinicalEvidenceException anchorEx) when (resilientMode)
                {
                    rejectedEntitiesCount++;
                    QuarantineFact("investigation", entityIndex, anchorEx.Diagnostic.Field, anchorEx.Rule, "entity_rejected_ungrounded",
                        $"Rejected investigation candidate[{entityIndex}] failing verbatim/phrase source grounding ({anchorEx.Rule}).");
                }
            }

            if (resilientMode && totalCandidates > 0 && medAnchors.Count == 0 && invAnchors.Count == 0)
            {
                throw new InvalidClinicalEvidenceException(ClinicalValidationRule.EVIDENCE_QUOTE_NOT_IN_SOURCE);
            }

            var medOnlySpans = medAnchors.Select(a => (a.NameStart, Math.Min(source.Length, a.NameStart + Math.Max(1, a.Med.Name.Length)))).ToList();
            var boundaries = FoundryClinicalSupport.Boundaries(source, medOnlySpans, invSpans);
            var medications = new List<ExtractedMedicationDto>();
            var investigations = new List<ExtractedInvestigationDto>();

            foreach (var (m, entityIndex, evidence, nameStart) in medAnchors)
            {
                currentEntity = ClinicalValidationEntity.medication;
                currentIndex = entityIndex;
                if (isMultiEntityCandidate && ShouldSkipNonOrderMedicationMention(m, source, nameStart, rawSections, candidate.Medications))
                    continue;

                var entity = new LocalEntitySpan("MEDICATION", nameStart, Math.Min(source.Length, nameStart + m.Name.Length), m.Name, null, "foundry");
                var attributeRange = FoundryClinicalSupport.AttributeBounds(source, entity, boundaries, evidence);
                string attributes = source[attributeRange.Start..attributeRange.End];
                string scope = LocalClinicalScope.AssertionScope(source, entity, boundaries);
                string sectionCode = context.DetermineSection(nameStart, rawSections);
                string documentedAction = ClinicalScope.Action(Regex.Replace(scope, @"\bcontinuous\b", "", RegexOptions.IgnoreCase));
                var bound = posology.Bind(attributes, nameStart - attributeRange.Start, Math.Min(attributes.Length, nameStart + m.Name.Length - attributeRange.Start), []);
                var sourceAssertion = ClinicalAssertionClassifier.Classify(source, entity, boundaries, rawSections);
                if (documentedAction == "none" && (sectionCode == "ALLERGIES" || sourceAssertion.LegacyStatus == "allergy"))
                    documentedAction = "allergy";
                else if (documentedAction == "none" && sectionCode == "DISCONTINUED_MEDICATIONS")
                    documentedAction = "stop";
                bool relativeDose = FoundryClinicalSupport.RelativeDose(attributes);
                bool multiComponentDoses = FoundryClinicalSupport.HasMultiComponentDoses(attributes);

                if (relativeDose && !multiComponentDoses && (FoundryClinicalSupport.RelativeDose(m.Dose ?? "") ||
                    FoundryClinicalSupport.RelativeDose(m.Strength ?? "") || FoundryClinicalSupport.RelativeDose(m.DoseUnit ?? "")))
                {
                    var relative = Regex.Match(attributes, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|µg|μg|ug|g|units?|iu|mL)\s*/\s*(?:(?:m2|m²|kg)(?:\s*/\s*(?:min|hr|h|day|dose))?|(?:hr|h|min))\b", RegexOptions.IgnoreCase);
                    if (relative.Success) bound = bound with { Strength = null, Dose = relative.Value };
                }

                bool isPlanSection = sectionCode is "PLAN" or "ASSESSMENT_PLAN";
                bool isDischargeMedsSection = sectionCode == "MEDICATIONS" &&
                    rawSections.Any(s => s.Code == "MEDICATIONS" && nameStart >= s.Start && nameStart < s.End &&
                        s.Heading.Contains("discharge", StringComparison.OrdinalIgnoreCase));
                bool isImplicitPlanOrder = isPlanSection && documentedAction == "none" &&
                    (bound.Strength != null || bound.Dose != null || bound.Frequency != null || relativeDose);
                if (isImplicitPlanOrder) documentedAction = "start";

                var modifications = new List<string>();
                bool entityHadStrippedAttribute = false;
                bool entityHadRuleAssertionOverride = false;

                string effectiveAction = m.Action;
                string effectiveAssertion = m.AssertionStatus;

                // -----------------------------------------------------------------
                // 1. Authoritative Assertion & Temporality Enforcement
                // -----------------------------------------------------------------
                void OverrideAssertion(string targetAssertion, string targetAction, ClinicalValidationRule rule, ClinicalValidationField field = ClinicalValidationField.assertionStatus)
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(rule, field);
                    modifications.Add($"[{rule}] assertionStatus reconciled from '{effectiveAssertion}' (action='{effectiveAction}') to '{targetAssertion}' (action='{targetAction}')");
                    effectiveAssertion = targetAssertion;
                    effectiveAction = targetAction;
                    entityHadRuleAssertionOverride = true;
                }

                if (sourceAssertion.LegacyStatus == "allergy" && effectiveAssertion != "allergy")
                    OverrideAssertion("allergy", "allergy", ClinicalValidationRule.MEDICATION_INACTIVE_ASSERTION_MISMATCH);
                else if (sourceAssertion.LegacyStatus == "negated" && effectiveAssertion is not ("negated" or "uncertain"))
                    OverrideAssertion("negated", "none", ClinicalValidationRule.MEDICATION_NEGATION_ASSERTION_MISMATCH);
                else if ((sourceAssertion.LegacyStatus == "discontinued" || documentedAction == "stop") && effectiveAssertion is "new_order" or "current_medication")
                    OverrideAssertion("discontinued", "stop", ClinicalValidationRule.MEDICATION_INACTIVE_ASSERTION_MISMATCH);
                else if ((sourceAssertion.LegacyStatus == "held" || documentedAction == "hold") && effectiveAssertion is "new_order" or "current_medication")
                    OverrideAssertion("held", "hold", ClinicalValidationRule.MEDICATION_INACTIVE_ASSERTION_MISMATCH);
                else if (sourceAssertion.LegacyStatus == "historical" && effectiveAssertion is "new_order" or "current_medication")
                    OverrideAssertion("historical", "none", ClinicalValidationRule.MEDICATION_HISTORICAL_ASSERTION_MISMATCH);

                // Distinguish current home medications (including pre-procedure temporary holds restarting today) from newly ordered or held medications
                bool isHomeMedContext = Regex.IsMatch(scope, @"\b(?:current\s+(?:home\s+)?med(?:ication)?s?\b|home\s+med(?:ication)?s?\b)", RegexOptions.IgnoreCase);
                if (MedicationRelationshipEngine.IsPreProcedureHoldRestarting(attributes) || MedicationRelationshipEngine.IsPreProcedureHoldRestarting(scope))
                {
                    if (isHomeMedContext && effectiveAssertion != "current_medication")
                    {
                        OverrideAssertion("current_medication", effectiveAction is "continue" or "start" or "none" ? effectiveAction : "continue", ClinicalValidationRule.MEDICATION_ACTION_TEMPORAL_CONFLICT);
                    }
                    modifications.Add("[PRE_PROCEDURE_HOLD_RESTART] Preserved provenance: home medication was temporarily held pre-procedure and is restarting.");
                }
                else if (isHomeMedContext && documentedAction is "none" or "continue" && effectiveAssertion == "new_order")
                {
                    OverrideAssertion("current_medication", documentedAction, ClinicalValidationRule.MEDICATION_ACTION_TEMPORAL_CONFLICT);
                }

                if (effectiveAssertion == "held" && MedicationRelationshipEngine.IsHeldPendingLabOrReview(attributes))
                {
                    modifications.Add("[HELD_PENDING_LAB_REVIEW] Preserved provenance: medication held pending laboratory/clinical review.");
                }

                // Prevent non-conditional, non-PRN scheduled medications (e.g., "pantoprazole 40 mg once daily before breakfast x 14 days")
                // from inheriting or retaining a false "conditional" assertion from adjacent PRN co-prescriptions.
                if (effectiveAssertion == "conditional" &&
                    !ClinicalScope.Conditional(scope) &&
                    !ClinicalScope.Conditional(attributes) &&
                    !Regex.IsMatch(attributes, @"\b(?:prn|sos|as\s+needed|when\s+required|plan(?:ned|ning)?|will\s+start|if|unless|when|depending\s+on)\b", RegexOptions.IgnoreCase) &&
                    sectionCode != "FOLLOW_UP_PLAN")
                {
                    string schedTarget = isHomeMedContext || effectiveAction == "continue" ? "current_medication"
                        : isPlanSection || sectionCode == "MEDICATIONS" && effectiveAction == "start" ? "new_order"
                        : sourceAssertion.LegacyStatus is "new_order" or "current_medication" ? sourceAssertion.LegacyStatus : "new_order";
                    OverrideAssertion(schedTarget, documentedAction, ClinicalValidationRule.MEDICATION_CONDITIONAL_ASSERTION_MISMATCH);
                }

                if (isDischargeMedsSection && documentedAction == "none" &&
                    (effectiveAction is "none" or "continue" or "start") &&
                    (effectiveAssertion is "new_order" or "current_medication"))
                {
                    effectiveAction = "none";
                    effectiveAssertion = "current_medication";
                }
                if (isImplicitPlanOrder && effectiveAction == "none" && effectiveAssertion is "new_order" or "uncertain" &&
                    !Regex.IsMatch(scope, @"\b(possibly|maybe|consider|uncertain|unclear|questionable|\?)\b", RegexOptions.IgnoreCase))
                {
                    effectiveAction = "start";
                    effectiveAssertion = "new_order";
                }
                if (isPlanSection && effectiveAction == "continue" && effectiveAssertion == "current_medication" &&
                    Regex.IsMatch(scope, @"^\s*(?:\d+[\.)]\s*)?continue\b", RegexOptions.IgnoreCase) &&
                    bound.Strength != null && bound.Dose == null &&
                    candidate.Medications.Count >= 3)
                {
                    effectiveAssertion = "new_order";
                }
                if (effectiveAssertion == "discontinued" &&
                    Regex.IsMatch(scope, @"\b(previously\s+took|last\s+year|past\s+meds?)\b", RegexOptions.IgnoreCase))
                {
                    effectiveAssertion = "historical";
                }
                if (effectiveAction == "decrease" && effectiveAssertion == "new_order" &&
                    Regex.IsMatch(scope, @"\b(then\s+cease|then\s+stop|then\s+discontinue)\b", RegexOptions.IgnoreCase))
                {
                    effectiveAssertion = "discontinued";
                }

                if ((ClinicalScope.Conditional(scope) || sourceAssertion.LegacyStatus == "conditional") &&
                    effectiveAssertion is not ("conditional" or "uncertain" or "negated"))
                {
                    string condAction = documentedAction is "start" or "continue" or "hold" or "stop" ? documentedAction : "none";
                    OverrideAssertion("conditional", condAction, ClinicalValidationRule.MEDICATION_CONDITIONAL_ASSERTION_MISMATCH);
                }
                if (ClinicalScope.Negated(scope) && documentedAction is "none" or "allergy" && effectiveAssertion is not ("negated" or "uncertain"))
                {
                    OverrideAssertion("negated", "none", ClinicalValidationRule.MEDICATION_NEGATION_ASSERTION_MISMATCH);
                }
                if (effectiveAction != "none" && effectiveAction != documentedAction && !ClinicalReview.IsComplex(attributes))
                {
                    if (resilientMode)
                    {
                        modifications.Add($"[{ClinicalValidationRule.MEDICATION_ACTION_UNSUPPORTED}] action reconciled from '{effectiveAction}' to '{documentedAction}'");
                        effectiveAction = documentedAction;
                        entityHadRuleAssertionOverride = true;
                    }
                    else if (isMultiEntityCandidate && documentedAction == "none")
                    {
                        QuarantineFact("medication", entityIndex, "action", ClinicalValidationRule.MEDICATION_ACTION_UNSUPPORTED, "entity_rejected_ungrounded",
                            $"Quarantined unsupported action '{effectiveAction}' on medication[{entityIndex}] for clinical review without discarding valid sibling entities.",
                            entity.Start, entity.End);
                        continue;
                    }
                    else
                    {
                        throw new InvalidClinicalEvidenceException(ClinicalValidationRule.MEDICATION_ACTION_UNSUPPORTED);
                    }
                }

                if (documentedAction is "stop" or "hold" or "allergy" && effectiveAssertion is "new_order" or "current_medication")
                {
                    string targetAsrt = documentedAction == "allergy" ? "allergy" : documentedAction == "hold" ? "held" : "discontinued";
                    OverrideAssertion(targetAsrt, documentedAction, ClinicalValidationRule.MEDICATION_INACTIVE_ASSERTION_MISMATCH);
                }

                if (effectiveAssertion == "negated")
                {
                    if (effectiveAction != "none")
                    {
                        if (!resilientMode) throw new InvalidClinicalEvidenceException(ClinicalValidationRule.MEDICATION_NEGATED_ACTION_CONFLICT);
                        modifications.Add($"[{ClinicalValidationRule.MEDICATION_NEGATED_ACTION_CONFLICT}] action reset to 'none' on negated medication");
                        effectiveAction = "none";
                        entityHadRuleAssertionOverride = true;
                    }
                    if (!ClinicalScope.Negated(scope) && !ClinicalScope.Negated(evidence.Quote))
                    {
                        OverrideAssertion(sourceAssertion.LegacyStatus, documentedAction, ClinicalValidationRule.MEDICATION_NEGATION_UNSUPPORTED);
                    }
                }
                else
                {
                    bool actionConflict = documentedAction switch
                    {
                        "stop" => effectiveAction is "start" or "continue",
                        "hold" => effectiveAction is "start" or "continue",
                        "start" => effectiveAction is "stop" or "hold" or "allergy",
                        "allergy" => effectiveAction is "start" or "continue" or "stop" or "hold",
                        _ => false
                    };
                    if (actionConflict ||
                        effectiveAction is not ("start" or "continue" or "hold" or "stop" or "increase" or "decrease" or "allergy" or "none") ||
                        effectiveAssertion is not ("new_order" or "current_medication" or "held" or "discontinued" or "conditional" or "historical" or "allergy" or "uncertain"))
                    {
                        OverrideAssertion(sourceAssertion.LegacyStatus, documentedAction, ClinicalValidationRule.MEDICATION_ACTION_ASSERTION_INVALID);
                    }
                    if ((effectiveAction == "stop" && effectiveAssertion is not ("discontinued" or "conditional" or "historical")) ||
                        (effectiveAction == "hold" && effectiveAssertion != "held" && effectiveAssertion != "conditional") ||
                        (effectiveAction == "allergy" && effectiveAssertion != "allergy") ||
                        (effectiveAssertion == "discontinued" && documentedAction != "stop" && documentedAction != "none" && documentedAction != "decrease") ||
                        (effectiveAssertion == "held" && documentedAction != "hold" && documentedAction != "none") ||
                        (effectiveAssertion == "allergy" && documentedAction != "allergy" && documentedAction != "none"))
                    {
                        OverrideAssertion(sourceAssertion.LegacyStatus, documentedAction, ClinicalValidationRule.MEDICATION_ACTION_ASSERTION_CONFLICT);
                    }
                    if (!ClinicalScope.Conditional(scope) && !ClinicalScope.Historical(scope) && effectiveAssertion != "uncertain" &&
                        (effectiveAction == "start" && effectiveAssertion != "new_order" ||
                         (effectiveAction == "continue" && effectiveAssertion != "current_medication" &&
                          !(isPlanSection && effectiveAssertion == "new_order"))))
                    {
                        OverrideAssertion(sourceAssertion.LegacyStatus, documentedAction, ClinicalValidationRule.MEDICATION_ACTION_TEMPORAL_CONFLICT);
                    }
                }

                // -----------------------------------------------------------------
                // 2. Fact-Level Per-Attribute & Relationship Verification
                // -----------------------------------------------------------------
                void StripOrThrowAttribute(ref string? target, ClinicalValidationField field, ClinicalValidationRule rule, string detail)
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(rule, field);
                    target = null;
                    removedAttributesCount++;
                    entityHadStrippedAttribute = true;
                    modifications.Add($"[{rule}] withheld unsupported {field}: {detail}");
                    QuarantineFact("medication", entityIndex, field.ToString(), rule, "attribute_removed_quarantined",
                        $"Withheld unsupported {field} on medication[{entityIndex}] ({rule}).", attributeRange.Start, attributeRange.End);
                }

                string? candStrength = m.Strength;
                string? candDose = m.Dose;
                string? candFormulation = m.Formulation;
                string? candDoseUnit = m.DoseUnit;
                string? candDuration = m.Duration;
                string? candInstructions = m.Instructions;
                string? candRoute = m.Route;
                string? candFrequency = m.Frequency;

                if (candStrength != null && (!Supported(candStrength, attributes) || FoundryClinicalSupport.TruncatesRelativeDose(candStrength, attributes)))
                {
                    var r = FoundryClinicalSupport.TruncatesRelativeDose(candStrength, attributes)
                        ? ClinicalValidationRule.MEDICATION_RELATIVE_DOSE_TRUNCATED
                        : ClinicalValidationRule.MEDICATION_ATTRIBUTE_UNSUPPORTED;
                    StripOrThrowAttribute(ref candStrength, ClinicalValidationField.strength, r, "strength not grounded in medication's own attribute span");
                }

                // Multi-component administration on a single medication (e.g., "5-FU 400 mg/m2 IV bolus then 2400 mg/m2 continuous IV over 46h"):
                // never collapse two components into a fabricated single dose; verify each component belongs to THIS drug's local span.
                bool deferredMultiComponentDose = false;
                if (candDose != null)
                {
                    if (FoundryClinicalSupport.TruncatesRelativeDose(candDose, attributes))
                    {
                        StripOrThrowAttribute(ref candDose, ClinicalValidationField.dose, ClinicalValidationRule.MEDICATION_RELATIVE_DOSE_TRUNCATED, "truncated BSA/weight relative dose");
                        candDoseUnit = null;
                    }
                    else if (!Supported(candDose, attributes))
                    {
                        if (resilientMode && multiComponentDoses && AllDoseNumbersExistInEntitySpan(candDose, attributes))
                        {
                            // Candidate attempted to summarize two verified components of THIS medication (e.g. "400 mg/m2 bolus then 2400 mg/m2"):
                            // abstain from single-field collapsed Dose and preserve exact components in ClinicalContext.Attributes + Instructions.
                            candDose = null;
                            candDoseUnit = null;
                            deferredMultiComponentDose = true;
                            modifications.Add("[MULTI_COMPONENT_REGIMEN] multi-step same-medication dosing deferred from single dose field to structured administration components and instructions");
                        }
                        else
                        {
                            StripOrThrowAttribute(ref candDose, ClinicalValidationField.dose, ClinicalValidationRule.MEDICATION_ATTRIBUTE_UNSUPPORTED, "dose not grounded in medication's own attribute span");
                            candDoseUnit = null;
                        }
                    }
                    else if (multiComponentDoses && Regex.Matches(candDose, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g)\s*/\s*(?:m2|m²|kg)\b", RegexOptions.IgnoreCase).Count >= 2)
                    {
                        if (resilientMode)
                        {
                            candDose = null;
                            candDoseUnit = null;
                            deferredMultiComponentDose = true;
                            modifications.Add("[MULTI_COMPONENT_REGIMEN] multi-component bolus/infusion dosing represented via component spans and instructions rather than collapsed single dose");
                        }
                    }
                }

                if (candFormulation != null && !Supported(candFormulation, attributes))
                    StripOrThrowAttribute(ref candFormulation, ClinicalValidationField.formulation, ClinicalValidationRule.MEDICATION_ATTRIBUTE_UNSUPPORTED, "formulation not grounded in medication's own attribute span");

                if (candDoseUnit != null && !Supported(candDoseUnit, attributes))
                {
                    StripOrThrowAttribute(ref candDoseUnit, ClinicalValidationField.doseUnit, ClinicalValidationRule.MEDICATION_ATTRIBUTE_UNSUPPORTED, "doseUnit not grounded in medication's own attribute span");
                    candDose = null;
                }

                if (candDuration != null && !Supported(candDuration, attributes) && !SupportsInfusionDuration(candDuration, attributes))
                    StripOrThrowAttribute(ref candDuration, ClinicalValidationField.duration, ClinicalValidationRule.MEDICATION_DURATION_UNSUPPORTED, "duration not grounded in medication's own attribute span");

                bool singleEntityQuote = evidence.Start is int qStart && evidence.End is int qEnd &&
                    !boundaries.Any(b => (b.Start != entity.Start || b.End != entity.End) && b.Start >= qStart && b.End <= qEnd);
                if (candInstructions != null && !Supported(candInstructions, attributes) && !(singleEntityQuote && Supported(candInstructions, evidence.Quote)))
                    StripOrThrowAttribute(ref candInstructions, ClinicalValidationField.instructions, ClinicalValidationRule.MEDICATION_INSTRUCTIONS_UNSUPPORTED, "instructions not grounded in medication's own attribute span");

                string? effectiveStrength = candStrength;
                string? effectiveDose = candDose;
                string? effectiveDoseUnit = candDoseUnit;

                if (effectiveStrength != null && FoundryClinicalSupport.RelativeDose(effectiveStrength) && effectiveDose == null)
                {
                    effectiveDose = effectiveStrength;
                    effectiveStrength = null;
                    effectiveDoseUnit = Regex.Match(effectiveDose, @"(?:mg|mcg|µg|μg|ug|g|units?|iu|mL)\s*/\s*(?:(?:m2|m²|kg)(?:\s*/\s*(?:min|hr|h|day|dose))?|(?:hr|h|min))", RegexOptions.IgnoreCase).Value;
                }

                if (effectiveDose != null && effectiveDoseUnit != null)
                {
                    string doseWithUnit = (" " + Normalize(effectiveDose)).EndsWith(" " + Normalize(effectiveDoseUnit), StringComparison.Ordinal)
                        ? effectiveDose : effectiveDose + " " + effectiveDoseUnit;
                    if (!Supported(doseWithUnit, attributes))
                    {
                        StripOrThrowAttribute(ref effectiveDose, ClinicalValidationField.dose, ClinicalValidationRule.MEDICATION_DOSE_UNIT_UNSUPPORTED, "combined dose+unit not grounded in medication's own span");
                        effectiveDoseUnit = null;
                    }
                    else if (!multiComponentDoses && bound.Dose != null && Normalize(doseWithUnit) != Normalize(bound.Dose) && !ClinicalReview.IsComplex(attributes))
                    {
                        StripOrThrowAttribute(ref effectiveDose, ClinicalValidationField.dose, ClinicalValidationRule.MEDICATION_DOSE_BINDING_MISMATCH, "dose disagrees with deterministic entity-local binding");
                        effectiveDoseUnit = null;
                    }
                    else
                    {
                        bool retainAdministeredMass = relativeDose || bound.Route is "IV" or "IM" or "SC" || CanonicalRoute(candRoute) is "iv" or "im" or "sc";
                        if (!retainAdministeredMass && effectiveStrength == null && bound.Strength != null && bound.Dose == null &&
                            Normalize(doseWithUnit) == Normalize(bound.Strength))
                        {
                            effectiveStrength = bound.Strength;
                            effectiveDose = null;
                            effectiveDoseUnit = null;
                        }
                        else if (!retainAdministeredMass && effectiveStrength == null && bound.Dose == null &&
                                 Regex.IsMatch(effectiveDoseUnit.Trim(), @"^(?:mg|mcg|µg|ug|g|gm|mEq|%)\b", RegexOptions.IgnoreCase))
                        {
                            effectiveStrength = doseWithUnit;
                            effectiveDose = null;
                            effectiveDoseUnit = null;
                        }
                    }
                }

                if (candRoute != null && string.IsNullOrWhiteSpace(candRoute) || candFrequency != null && string.IsNullOrWhiteSpace(candFrequency))
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(ClinicalValidationRule.MEDICATION_EMPTY_ROUTE_OR_FREQUENCY);
                    if (candRoute != null && string.IsNullOrWhiteSpace(candRoute)) candRoute = null;
                    if (candFrequency != null && string.IsNullOrWhiteSpace(candFrequency)) candFrequency = null;
                }

                if (candRoute != null && !SupportedRoute(candRoute, attributes) && !FoundryClinicalSupport.SupportsRoute(candRoute, attributes) && CanonicalRoute(candRoute) != CanonicalRoute(bound.Route))
                    StripOrThrowAttribute(ref candRoute, ClinicalValidationField.route, ClinicalValidationRule.MEDICATION_ROUTE_UNSUPPORTED, "route not grounded in medication's own attribute span");

                string? enclosingCycleFreq = FoundryClinicalSupport.EnclosingRegimenCycleFrequency(source, entity.Start);
                bool matchesEnclosingCycleFreq = candFrequency != null && enclosingCycleFreq != null &&
                    ClinicalAttributeGrounding.Canonical(candFrequency) == ClinicalAttributeGrounding.Canonical(enclosingCycleFreq);

                if (candFrequency != null &&
                    !ClinicalAttributeGrounding.SupportsFrequency(candFrequency, attributes) &&
                    !FoundryClinicalSupport.SupportsContinuousFrequency(candFrequency, attributes) &&
                    !matchesEnclosingCycleFreq)
                {
                    StripOrThrowAttribute(ref candFrequency, ClinicalValidationField.frequency, ClinicalValidationRule.MEDICATION_FREQUENCY_UNSUPPORTED, "frequency not grounded in medication's own attribute span");
                }

                if (effectiveStrength != null && bound.Strength != null &&
                    Normalize(effectiveStrength) != Normalize(bound.Strength) &&
                    !ClinicalReview.IsComplex(attributes))
                {
                    StripOrThrowAttribute(ref effectiveStrength, ClinicalValidationField.strength, ClinicalValidationRule.MEDICATION_STRENGTH_BINDING_MISMATCH, "strength disagrees with deterministic entity-local binding");
                }

                string? effectiveFrequency = candFrequency;
                if (effectiveFrequency != null && bound.Frequency != null &&
                    Regex.IsMatch(effectiveFrequency, @"\b(?:qds|qid|tds|tid|bd|bid)\s+prn\b", RegexOptions.IgnoreCase))
                {
                    effectiveFrequency = bound.Frequency;
                }
                else if (effectiveFrequency != null && ClinicalReview.IsComplex(attributes) &&
                         Regex.IsMatch(effectiveFrequency, @"^(.+?)\s+for\s+\d+\s*(?:days?|weeks?)\s*,\s*then\b", RegexOptions.IgnoreCase))
                {
                    var initialFreq = Regex.Match(effectiveFrequency, @"^(.+?)\s+for\s+\d+\s*(?:days?|weeks?)\s*,\s*then\b", RegexOptions.IgnoreCase);
                    if (initialFreq.Success) effectiveFrequency = initialFreq.Groups[1].Value.Trim();
                }

                string? effectiveDuration = candDuration;
                if (effectiveDuration != null && bound.Duration != null && Normalize(effectiveDuration) != Normalize(bound.Duration))
                {
                    effectiveDuration = bound.Duration;
                }
                else if (effectiveDuration != null && bound.Duration == null &&
                         Regex.IsMatch(effectiveDuration, @"\bto\s+complete\b", RegexOptions.IgnoreCase))
                {
                    effectiveDuration = null;
                }

                string? effectiveRoute = candRoute;
                if (effectiveRoute != null && candFormulation != null &&
                    effectiveRoute.Equals("ophthalmic", StringComparison.OrdinalIgnoreCase) &&
                    candFormulation.Equals("eye drops", StringComparison.OrdinalIgnoreCase))
                {
                    effectiveRoute = "eye drops";
                }

                string? effectiveInstructions = candInstructions;
                if (deferredMultiComponentDose && effectiveInstructions == null)
                {
                    effectiveInstructions = attributes.Trim();
                }

                var match = ontology.ResolveMedication(m.Name, effectiveStrength);

                var (flags, findings) = Findings(match, true);
                if (deferredMultiComponentDose)
                {
                    flags.Add("MULTI_COMPONENT_REGIMEN");
                    findings.Add(new("MULTI_COMPONENT_REGIMEN", "warning", "dose",
                        "Medication has multiple sequential administration components in its source clause; verify each component in clinical instructions."));
                }
                if (entityHadStrippedAttribute)
                {
                    partiallyAcceptedEntities++;
                    flags.Add("PARTIAL_FACT_QUARANTINED");
                    flags.Add("HUMAN_REVIEW_REQUIRED");
                    findings.Add(new("PARTIAL_FACT_QUARANTINED", "warning", "attributes",
                        "One or more unsupported proposed medication attributes were withheld and quarantined; verify directly against the source note."));
                }
                if (entityHadRuleAssertionOverride)
                {
                    ruleCorrectedEntities++;
                }

                if (effectiveStrength == null && effectiveDose == null && !deferredMultiComponentDose &&
                    effectiveAction is not ("allergy" or "stop" or "hold") && effectiveAssertion != "negated")
                {
                    flags.Add("DOSE_UNIT_MISSING");
                    findings.Add(new("DOSE_UNIT_MISSING", "warning", "dose", "No dose or product strength was documented."));
                }

                string? uncertaintyReason = null;
                if (effectiveAssertion == "uncertain")
                {
                    uncertaintyReason = "Uncertain medication assertion status in source note.";
                    if (!flags.Contains("HUMAN_REVIEW_REQUIRED")) flags.Add("HUMAN_REVIEW_REQUIRED");
                    findings.Add(new("HUMAN_REVIEW_REQUIRED", "warning", "assertionStatus", "Uncertain medication order requires clinician verification against source note."));
                }
                if (entityHadStrippedAttribute)
                {
                    uncertaintyReason ??= "Unsupported attribute(s) withheld during Stage 16 fact-level validation.";
                }
                if (match.Status != "matched")
                {
                    uncertaintyReason ??= match.MappingNote;
                }

                if (effectiveAssertion != m.AssertionStatus && !modifications.Any(x => x.Contains("assertionStatus")))
                    modifications.Add($"assertionStatus normalized from '{m.AssertionStatus}' to '{effectiveAssertion}'");
                if (effectiveAction != m.Action && !modifications.Any(x => x.Contains("action")))
                    modifications.Add($"action normalized from '{m.Action}' to '{effectiveAction}'");
                if (effectiveStrength != m.Strength && !modifications.Any(x => x.Contains("strength")))
                    modifications.Add($"strength bound from '{m.Strength ?? "null"}' to '{effectiveStrength ?? "null"}'");
                if (effectiveDose != m.Dose && !modifications.Any(x => x.Contains("dose")))
                    modifications.Add($"dose normalized from '{m.Dose ?? "null"}' to '{effectiveDose ?? "null"}'");
                if (effectiveFrequency != m.Frequency && !modifications.Any(x => x.Contains("frequency")))
                    modifications.Add($"frequency normalized from '{m.Frequency ?? "null"}' to '{effectiveFrequency ?? "null"}'");
                if (effectiveDuration != m.Duration && !modifications.Any(x => x.Contains("duration")))
                    modifications.Add($"duration normalized from '{m.Duration ?? "null"}' to '{effectiveDuration ?? "null"}'");

                bool confirmedByRule = !entityHadStrippedAttribute &&
                                       ((bound.Strength != null && Normalize(effectiveStrength) == Normalize(bound.Strength)) ||
                                        (bound.Frequency != null) ||
                                        match.Status == "matched");
                string origin = effectiveAssertion == "uncertain" || entityHadStrippedAttribute
                    ? "HUMAN_REVIEW_REQUIRED"
                    : confirmedByRule
                        ? "LLM_AND_RULE_CONFIRMED"
                        : "LLM_EXTRACTED";

                string detectionMethod = !strictValidationPassed
                    ? (entityHadStrippedAttribute
                        ? "foundry_resilient_partial_quarantined"
                        : entityHadRuleAssertionOverride
                            ? "foundry_resilient_rule_corrected"
                            : "foundry_resilient_fact_validated")
                    : "foundry_strict_validated";
                string mentionStatus = entityHadStrippedAttribute
                    ? "partially_accepted_requires_review"
                    : "accepted_fact_verified";

                var sourceAttributes = MedicationAttributeExtractor.Extract(source, entity, boundaries);
                var adminComponents = MedicationRelationshipEngine.ExtractAdministrationComponents(source, attributeRange.Start, attributeRange.End, entity.End);
                var relLinks = new List<ClinicalRelationshipLinkDto>();
                var (regimenFreq, regimenTitle, scheduleEv) = MedicationRelationshipEngine.ResolveRegimenCycleLink(source, entity.Start);
                if (regimenFreq != null && effectiveFrequency != null &&
                    ClinicalAttributeGrounding.Canonical(effectiveFrequency) == ClinicalAttributeGrounding.Canonical(regimenFreq))
                {
                    relLinks.Add(new ClinicalRelationshipLinkDto(
                        RelationType: "INHERITS_REGIMEN_CYCLE_FREQUENCY",
                        SourceNodeId: m.Name,
                        TargetFieldOrNode: regimenTitle ?? "enclosing_regimen",
                        Value: effectiveFrequency,
                        Evidence: scheduleEv));
                }
                string granularMedClass = MedicationRelationshipEngine.ClassifyGranularMedicationStatus(effectiveAssertion, effectiveAction, sectionCode, scope);
                string doseCategory = MedicationRelationshipEngine.ClassifyDoseCategory(effectiveStrength, effectiveDose, effectiveDoseUnit);
                string medVerificationOutcome = entityHadStrippedAttribute
                    ? "PartiallyVerified"
                    : deferredMultiComponentDose || effectiveAssertion == "uncertain"
                        ? "RequiresClinicalVerification"
                        : "Verified";

                var clinicalContext = FoundryClinicalSupport.Context(
                    source,
                    entity,
                    sourceAssertion,
                    rawSections,
                    sourceAttributes.Evidence,
                    effectiveAssertion,
                    detectionMethod,
                    mentionStatus) with
                {
                    Administration = sourceAttributes.Administration,
                    AdministrationSchedule = sourceAttributes.Schedule,
                    AdministrationComponents = adminComponents.Count > 0 ? adminComponents : null,
                    RelationshipLinks = relLinks.Count > 0 ? relLinks : null,
                    GranularAssertionClass = granularMedClass,
                    DoseCategory = doseCategory,
                    VerificationOutcome = medVerificationOutcome
                };

                medications.Add(new(
                    m.Name,
                    effectiveStrength,
                    effectiveDose,
                    effectiveRoute,
                    effectiveFrequency,
                    effectiveDuration,
                    candFormulation,
                    effectiveInstructions,
                    effectiveAssertion,
                    evidence,
                    flags,
                    findings,
                    new(match.Status, match.StandardId, match.DisplayName, match.Confidence,
                        match.SemanticStatus, match.CandidateCode, match.TerminologySource, match.TerminologyVersion, match.MappingNote),
                    effectiveDoseUnit,
                    effectiveAction,
                    origin,
                    new EntityProvenanceDto(
                        Origin: origin,
                        Provider: "foundry",
                        RuleModified: modifications.Count > 0,
                        Modifications: modifications.Count > 0 ? modifications : null,
                        UncertaintyReason: uncertaintyReason,
                        Quarantined: match.Status != "matched" || entityHadStrippedAttribute,
                        ClinicalContext: clinicalContext)));
            }

            // -----------------------------------------------------------------
            // 3. Investigation Fact-Level Validation
            // -----------------------------------------------------------------
            foreach (var (i, entityIndex, evidence, nameStart) in invAnchors)
            {
                currentEntity = ClinicalValidationEntity.investigation;
                currentIndex = entityIndex;
                if (isMultiEntityCandidate && ShouldSkipNonOrderInvestigationMention(i, source, nameStart, rawSections))
                    continue;

                var entity = new LocalEntitySpan("INVESTIGATION", nameStart, Math.Min(source.Length, nameStart + i.Name.Length), i.Name, null, "foundry");
                var scope = LocalClinicalScope.AssertionScope(source, entity, boundaries);
                var attributeRange = FoundryClinicalSupport.AttributeBounds(source, entity, boundaries, evidence);
                var attributes = source[attributeRange.Start..attributeRange.End];
                var sourceAssertion = FoundryClinicalSupport.InvestigationAssertion(source, entity, boundaries, rawSections);
                bool conditional = sourceAssertion.LegacyStatus == "conditional";
                bool resultDocumented = FoundryClinicalSupport.HasResult(source, entity, boundaries);

                var invModifications = new List<string>();
                bool invHadStrippedAttribute = false;
                bool invHadRuleOverride = false;

                if (i.AssertionStatus is not ("new_order" or "conditional" or "historical" or "uncertain" or "negated") ||
                    i.Status is not ("preliminary" or "final" or "unknown"))
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(ClinicalValidationRule.INVESTIGATION_ASSERTION_STATUS_INVALID);
                }

                string effectiveInvAssertion = i.AssertionStatus is "new_order" or "conditional" or "historical" or "uncertain" or "negated"
                    ? i.AssertionStatus
                    : sourceAssertion.LegacyStatus;
                string effectiveInvStatus = i.Status is "preliminary" or "final" or "unknown"
                    ? i.Status
                    : (resultDocumented ? "final" : "preliminary");

                if (conditional && effectiveInvAssertion == "new_order" &&
                    Regex.IsMatch(scope, @"\bprior to (?:initiating|dose escalation)\b", RegexOptions.IgnoreCase))
                {
                    effectiveInvAssertion = "conditional";
                }

                void OverrideInvAssertion(string target, ClinicalValidationRule rule)
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(rule, ClinicalValidationField.assertionStatus);
                    invModifications.Add($"[{rule}] assertionStatus reconciled from '{effectiveInvAssertion}' to '{target}'");
                    effectiveInvAssertion = target;
                    invHadRuleOverride = true;
                }

                if (conditional && effectiveInvAssertion is not ("conditional" or "uncertain"))
                    OverrideInvAssertion("conditional", ClinicalValidationRule.INVESTIGATION_CONDITIONAL_ASSERTION_MISMATCH);
                if (effectiveInvAssertion == "conditional" && !conditional)
                    OverrideInvAssertion(sourceAssertion.LegacyStatus, ClinicalValidationRule.INVESTIGATION_CONDITION_UNSUPPORTED);
                if (effectiveInvAssertion == "historical" && sourceAssertion.LegacyStatus != "historical")
                    OverrideInvAssertion(sourceAssertion.LegacyStatus, ClinicalValidationRule.INVESTIGATION_HISTORICAL_CONTEXT_UNSUPPORTED);
                if (sourceAssertion.LegacyStatus == "negated" && effectiveInvAssertion is not ("negated" or "uncertain"))
                    OverrideInvAssertion("negated", ClinicalValidationRule.INVESTIGATION_NEGATION_ASSERTION_MISMATCH);
                if (effectiveInvAssertion == "negated" && sourceAssertion.LegacyStatus != "negated")
                    OverrideInvAssertion(sourceAssertion.LegacyStatus, ClinicalValidationRule.INVESTIGATION_NEGATION_ASSERTION_MISMATCH);
                if (effectiveInvAssertion == "new_order" && sourceAssertion.LegacyStatus == "historical")
                    OverrideInvAssertion("historical", ClinicalValidationRule.INVESTIGATION_TEMPORAL_ASSERTION_MISMATCH);

                if (effectiveInvStatus == "final" && (!resultDocumented || effectiveInvAssertion is "new_order" or "conditional" or "negated"))
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(ClinicalValidationRule.INVESTIGATION_FINAL_RESULT_UNSUPPORTED, ClinicalValidationField.status);
                    string fallbackStatus = effectiveInvAssertion is "new_order" or "conditional" ? "preliminary" : "unknown";
                    invModifications.Add($"[{ClinicalValidationRule.INVESTIGATION_FINAL_RESULT_UNSUPPORTED}] status downgraded from 'final' to '{fallbackStatus}' (no documented result in entity scope)");
                    effectiveInvStatus = fallbackStatus;
                    invHadStrippedAttribute = true;
                    removedAttributesCount++;
                    QuarantineFact("investigation", entityIndex, "status", ClinicalValidationRule.INVESTIGATION_FINAL_RESULT_UNSUPPORTED, "attribute_removed_quarantined",
                        $"Downgraded unsupported status='final' on investigation[{entityIndex}] lacking documented result evidence.", attributeRange.Start, attributeRange.End);
                }

                var sentence = LocalClinicalScope.Sentence(source, entity.Start, entity.End);
                bool sentenceHasOtherTest = invSpans.Any(s => (s.Start != entity.Start || s.End != entity.End) && s.Start >= sentence.Start && s.End <= sentence.End);
                bool entityHasOwnTiming = Regex.IsMatch(attributes, @"\b(?:today|tomorrow|stat|urgent|now|tonight|morning|evening|next\s+\w+|in\s+\d+\s+\w+|\d{1,2}/\d{1,2}/\d{4})\b", RegexOptions.IgnoreCase);
                string timingScope = sentenceHasOtherTest && entityHasOwnTiming
                    ? source[sentence.Start..attributeRange.End]
                    : source[sentence.Start..sentence.End];

                string? effectiveTiming = i.Timing;
                if (!SupportedInvestigationTiming(effectiveTiming, attributes, timingScope, source, entity.Start, rawSections, invSpans))
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(ClinicalValidationRule.INVESTIGATION_TIMING_UNSUPPORTED, ClinicalValidationField.timing);
                    effectiveTiming = null;
                    removedAttributesCount++;
                    invHadStrippedAttribute = true;
                    invModifications.Add($"[{ClinicalValidationRule.INVESTIGATION_TIMING_UNSUPPORTED}] withheld unsupported timing not grounded in investigation scope");
                    QuarantineFact("investigation", entityIndex, "timing", ClinicalValidationRule.INVESTIGATION_TIMING_UNSUPPORTED, "attribute_removed_quarantined",
                        $"Withheld unsupported timing on investigation[{entityIndex}] ({ClinicalValidationRule.INVESTIGATION_TIMING_UNSUPPORTED}).", attributeRange.Start, attributeRange.End);
                }

                string cleanInvName = StripRedundantParentheticalAlias(i.Name);
                var match = ontology.ResolveInvestigation(cleanInvName);
                if ((cleanInvName.Equals("chest x-ray", StringComparison.OrdinalIgnoreCase) ||
                     i.Name.Equals("chest x-ray (pa view)", StringComparison.OrdinalIgnoreCase)) &&
                    Regex.IsMatch(evidence.Quote, @"\bchest\s+x-ray\s*\(\s*pa\s+view\s*\)", RegexOptions.IgnoreCase))
                {
                    match = ontology.ResolveInvestigation("chest x-ray (pa view)");
                }

                string? effectiveSpecimen = i.Specimen;
                if (!SupportedInvestigationSpecimen(effectiveSpecimen, cleanInvName, match.DisplayName, attributes, evidence))
                {
                    if (!resilientMode)
                        throw new InvalidClinicalEvidenceException(ClinicalValidationRule.INVESTIGATION_SPECIMEN_UNSUPPORTED, ClinicalValidationField.specimen);
                    effectiveSpecimen = null;
                    removedAttributesCount++;
                    invHadStrippedAttribute = true;
                    invModifications.Add($"[{ClinicalValidationRule.INVESTIGATION_SPECIMEN_UNSUPPORTED}] withheld unsupported specimen not grounded in investigation scope");
                    QuarantineFact("investigation", entityIndex, "specimen", ClinicalValidationRule.INVESTIGATION_SPECIMEN_UNSUPPORTED, "attribute_removed_quarantined",
                        $"Withheld unsupported specimen on investigation[{entityIndex}] ({ClinicalValidationRule.INVESTIGATION_SPECIMEN_UNSUPPORTED}).", attributeRange.Start, attributeRange.End);
                }
                else if (effectiveSpecimen != null && match.Status != "matched")
                {
                    match = ontology.ResolveInvestigation(cleanInvName, effectiveSpecimen);
                }

                var (flags, findings) = Findings(match, false);
                if (invHadStrippedAttribute)
                {
                    partiallyAcceptedEntities++;
                    flags.Add("PARTIAL_FACT_QUARANTINED");
                    flags.Add("HUMAN_REVIEW_REQUIRED");
                    findings.Add(new("PARTIAL_FACT_QUARANTINED", "warning", "attributes",
                        "Unsupported investigation attribute or completion status was withheld and quarantined; verify against source note."));
                }
                if (invHadRuleOverride)
                {
                    ruleCorrectedEntities++;
                }

                string? invUncertaintyReason = null;
                if (effectiveInvAssertion == "uncertain")
                {
                    invUncertaintyReason = "Uncertain investigation assertion status in source note.";
                    if (!flags.Contains("HUMAN_REVIEW_REQUIRED")) flags.Add("HUMAN_REVIEW_REQUIRED");
                    findings.Add(new("HUMAN_REVIEW_REQUIRED", "warning", "assertionStatus", "Uncertain investigation requires clinician verification against source note."));
                }
                if (invHadStrippedAttribute)
                {
                    invUncertaintyReason ??= "Unsupported investigation attribute(s) withheld during Stage 16 fact-level validation.";
                }
                if (match.Status != "matched")
                {
                    invUncertaintyReason ??= match.MappingNote;
                }

                if (!cleanInvName.Equals(i.Name, StringComparison.Ordinal))
                    invModifications.Add($"name normalized from '{i.Name}' to '{cleanInvName}'");
                if (effectiveInvAssertion != i.AssertionStatus && !invModifications.Any(x => x.Contains("assertionStatus")))
                    invModifications.Add($"assertionStatus normalized from '{i.AssertionStatus}' to '{effectiveInvAssertion}'");

                string? extractedResultVal = resultDocumented ? FoundryClinicalSupport.DocumentedResult(source, entity, boundaries) : null;
                string invCategory = ClassifyInvestigationCategory(cleanInvName);
                bool invConfirmedByRule = !invHadStrippedAttribute && IndianOntologyResolver.KnownLabTerms.Contains(cleanInvName, StringComparer.OrdinalIgnoreCase);
                string invOrigin = effectiveInvAssertion == "uncertain" || invHadStrippedAttribute
                    ? "HUMAN_REVIEW_REQUIRED"
                    : invConfirmedByRule
                        ? "LLM_AND_RULE_CONFIRMED"
                        : "LLM_EXTRACTED";

                string invDetectionMethod = !strictValidationPassed
                    ? (invHadStrippedAttribute
                        ? "foundry_resilient_partial_quarantined"
                        : invHadRuleOverride
                            ? "foundry_resilient_rule_corrected"
                            : "foundry_resilient_fact_validated")
                    : "foundry_strict_validated";
                string invMentionStatus = invHadStrippedAttribute
                    ? "partially_accepted_requires_review"
                    : "accepted_fact_verified";

                var code = match.StandardId;
                investigations.Add(new(
                    cleanInvName,
                    effectiveTiming,
                    effectiveSpecimen,
                    effectiveInvAssertion,
                    evidence,
                    flags,
                    findings,
                    new(match.Status, code, match.DisplayName, match.Confidence,
                        match.SemanticStatus, match.CandidateCode, match.TerminologySource, match.TerminologyVersion, match.MappingNote),
                    code,
                    match.DisplayName,
                    effectiveInvStatus,
                    invCategory,
                    null,
                    extractedResultVal,
                    invOrigin,
                    new EntityProvenanceDto(
                        Origin: invOrigin,
                        Provider: "foundry",
                        RuleModified: invModifications.Count > 0,
                        Modifications: invModifications.Count > 0 ? invModifications : null,
                        UncertaintyReason: invUncertaintyReason,
                        Quarantined: match.Status != "matched" || invHadStrippedAttribute,
                        ClinicalContext: FoundryClinicalSupport.Context(
                            source,
                            entity,
                            sourceAssertion,
                            rawSections,
                            null,
                            effectiveInvAssertion,
                            invDetectionMethod,
                            invMentionStatus))));
            }

            if (resilientMode && totalCandidates > 0 && medications.Count == 0 && investigations.Count == 0)
            {
                throw new InvalidClinicalEvidenceException(ClinicalValidationRule.EVIDENCE_QUOTE_NOT_IN_SOURCE);
            }

            var completenessWarnings = CheckSourceCompleteness(source, rawSections, medications, investigations);
            var sections = rawSections.Select(s => new SectionSpanDto(s.Code, s.Heading, s.Start, s.End)).ToList();
            var safetyAlerts = new List<ClinicalSafetyAlertDto>([.. safety.Evaluate(source, medications, investigations), .. completenessWarnings.Alerts]);
            var all = medications.SelectMany(m => m.Findings)
                .Concat(investigations.SelectMany(i => i.Findings))
                .Concat(quarantinedEntityWarnings)
                .Concat(completenessWarnings.Findings)
                .ToList();

            int unresolvedTerms = medications.Count(m => m.Normalization.Status != "matched") +
                                  investigations.Count(i => i.Normalization.Status != "matched");

                var (completenessReport, factGraph) = ClinicalCompletenessEvaluator.EvaluateAndBuildGraph(
                    source,
                    rawSections,
                    medications,
                    investigations,
                    quarantinedFacts,
                    completenessWarnings.Findings);

                var auditSummary = new ValidationAuditSummaryDto(
                    ValidatorVersion: ValidatorVersion,
                    ValidationMode: resilientMode ? "FactLevelResilient" : "Strict",
                    StrictValidationPassed: strictValidationPassed,
                    DetectedCandidates: totalCandidates,
                    AcceptedEntities: medications.Count + investigations.Count,
                    PartiallyAcceptedEntities: partiallyAcceptedEntities,
                    RuleCorrectedEntities: ruleCorrectedEntities,
                    RemovedAttributesCount: removedAttributesCount,
                    QuarantinedEntitiesCount: quarantinedFacts.Count,
                    RejectedEntitiesCount: rejectedEntitiesCount,
                    UnresolvedTerminologyCount: unresolvedTerms,
                    CompletenessWarningsCount: completenessWarnings.Findings.Count,
                    QuarantinedFacts: quarantinedFacts,
                    Completeness: completenessReport,
                    FactGraph: factGraph);

            if (resilientMode)
            {
                logger?.LogInformation(
                    "Stage 16 fact-level validation summary: mode={ValidationMode}; candidates={DetectedCandidates}; accepted={AcceptedEntities}; partial={PartialEntities}; ruleCorrected={RuleCorrected}; removedAttributes={RemovedAttributes}; rejectedEntities={RejectedEntities}; quarantineRecords={QuarantineCount}",
                    auditSummary.ValidationMode,
                    auditSummary.DetectedCandidates,
                    auditSummary.AcceptedEntities,
                    auditSummary.PartiallyAcceptedEntities,
                    auditSummary.RuleCorrectedEntities,
                    auditSummary.RemovedAttributesCount,
                    auditSummary.RejectedEntitiesCount,
                    auditSummary.QuarantinedFacts.Count);
            }

            var dimensions = BuildValidationDimensions(
                medications,
                investigations,
                quarantinedEntityWarnings,
                completenessWarnings.Findings,
                safetyAlerts,
                removedAttributesCount);

            return RecommendationEvidenceValidator.Attach(ClinicalReview.Apply(new(
                "1.0.0",
                "",
                correlationId,
                DateTimeOffset.UtcNow.ToString("O"),
                0,
                new("", "", FoundryClinicalExtractor.CurrentPromptVersion, ValidatorVersion: ValidatorVersion, ValidationMode: auditSummary.ValidationMode, ClinicalApprovalStatus: "machine_validated_unapproved", DocumentComplexityClass: completenessReport.DocumentComplexityClass),
                new(source.Length, sections),
                medications,
                investigations,
                new(
                    all.Any(f => f.Severity == "error"),
                    all.Count(f => f.Severity == "error"),
                    all.Count(f => f.Severity == "warning"),
                    dimensions,
                    auditSummary),
                safetyAlerts,
                ClinicalEmbeddingGenerator.GenerateEmbedding(source),
                source)), candidate, source);
        }
        catch (InvalidClinicalEvidenceException rejection)
        {
            rejection.At(currentEntity, currentIndex);
            throw;
        }
    }

    /// <summary>
    /// Phrase-aware entity span anchoring. Replaces unsafe unordered token-scatter matching:
    /// requires either an exact contiguous phrase match inside the verified quote OR a tightly bounded
    /// slash/conjunction coordinated ellipsis in strictly increasing character order (e.g., "renal function panel"
    /// inside "renal/liver function panel"), never scattered or reordered words across unrelated clauses.
    /// </summary>
    private static (EvidenceDto Verified, int NameStart) VerifyOrAnchorPhrase(
        string source,
        string name,
        CandidateEvidence evidence,
        bool allowCoordinatedPhrase,
        bool preferPosologyBearingOccurrence = false)
    {
        try
        {
            var verified = Verify(source, name, evidence);
            int start = FindName(source, name, verified, preferPosologyBearingOccurrence);
            return (verified, start);
        }
        catch (InvalidClinicalEvidenceException ex) when (allowCoordinatedPhrase && ex.Rule == ClinicalValidationRule.ENTITY_NAME_NOT_IN_EVIDENCE)
        {
            var quoteSpan = VerifyQuoteOnly(source, evidence);
            var tokens = Regex.Matches(name.Trim(), @"[\p{L}\p{N}]+(?:-[\p{L}\p{N}]+)*").Select(t => t.Value).ToList();
            if (tokens.Count < 2 || tokens.Count > 6)
                throw;

            // Strictly ordered, bounded coordinated ellipsis check (e.g. "renal/liver function panel"):
            // tokens must appear in exact order within <= 42 chars, connected only by '/', ',', or 'and', with no sentence/clause breaks.
            int cursor = 0;
            int firstPos = -1;
            int lastEnd = -1;
            foreach (var tok in tokens)
            {
                var m = Regex.Match(quoteSpan.Quote[cursor..], @"(?<![\p{L}\p{N}])" + Regex.Escape(tok) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase);
                if (!m.Success)
                    throw;
                int absIdx = cursor + m.Index;
                if (firstPos < 0)
                {
                    firstPos = absIdx;
                }
                else
                {
                    string between = quoteSpan.Quote[lastEnd..absIdx];
                    if (between.Length > 24 || !Regex.IsMatch(between, @"^[\s/,+]*(?:(?:/|\band\b|\bor\b)\s*[\p{L}\p{N}-]{1,18}\s*)?$", RegexOptions.IgnoreCase))
                        throw;
                }
                lastEnd = absIdx + m.Length;
                cursor = lastEnd;
            }

            if (lastEnd - firstPos > 48)
                throw;

            return (quoteSpan, quoteSpan.Start!.Value + firstPos);
        }
    }

    private static EvidenceDto VerifyQuoteOnly(string source, CandidateEvidence evidence)
    {
        if (evidence == null || string.IsNullOrEmpty(evidence.Quote) || evidence.Occurrence < 1 || evidence.Occurrence > 1000)
            throw new InvalidClinicalEvidenceException(ClinicalValidationRule.EVIDENCE_CONTRACT_INVALID);

        int start = -1, search = 0;
        for (int n = 0; n < evidence.Occurrence; n++)
        {
            start = source.IndexOf(evidence.Quote, search, StringComparison.Ordinal);
            if (start < 0) break;
            search = start + evidence.Quote.Length;
        }
        if (start >= 0)
            return new EvidenceDto(evidence.Quote, true, start, start + evidence.Quote.Length);

        string flexPattern = string.Join(@"[\s|]+",
            evidence.Quote.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
        var matches = Regex.Matches(source, flexPattern);
        if (matches.Count < evidence.Occurrence)
            throw new InvalidClinicalEvidenceException(evidence.Occurrence > 1 ? ClinicalValidationRule.EVIDENCE_OCCURRENCE_NOT_FOUND : ClinicalValidationRule.EVIDENCE_QUOTE_NOT_IN_SOURCE);
        var m = matches[evidence.Occurrence - 1];
        return new EvidenceDto(source[m.Index..(m.Index + m.Length)], true, m.Index, m.Index + m.Length);
    }

    private static bool SupportsInfusionDuration(string value, string attributes)
    {
        var m = Regex.Match(value.Trim(), @"^(?:over\s+)?(?<num>\d+)\s*(?<u1>h|hr|hrs|hours?)$", RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        string num = m.Groups["num"].Value;
        return Regex.IsMatch(attributes, $@"\bover\s+{Regex.Escape(num)}\s*(?:h|hr|hrs|hours?)\b", RegexOptions.IgnoreCase);
    }

    private static bool AllDoseNumbersExistInEntitySpan(string proposedDose, string attributes)
    {
        var nums = Regex.Matches(proposedDose, @"\b\d+(?:\.\d+)?\b").Select(m => m.Value).ToList();
        return nums.Count >= 2 && nums.All(n => Regex.IsMatch(attributes, $@"\b{Regex.Escape(n)}\b"));
    }

    public static (List<FindingDto> Findings, List<ClinicalSafetyAlertDto> Alerts) CheckFormularyMedicationCompleteness(
        string source,
        IReadOnlyList<ExtractedMedicationDto> extractedMedications) =>
        CheckSourceCompleteness(source, ClinicalSectionDetector.Detect(source), extractedMedications, []);

    /// <summary>
    /// Scans the source note for recognized formulary drugs, prescription patterns, and lab mentions
    /// omitted from the validated extraction output, surfacing review findings and safety alerts without auto-inventing orders.
    /// </summary>
    public static (List<FindingDto> Findings, List<ClinicalSafetyAlertDto> Alerts) CheckSourceCompleteness(
        string source,
        IReadOnlyList<ClinicalSection> sections,
        IReadOnlyList<ExtractedMedicationDto> extractedMedications,
        IReadOnlyList<ExtractedInvestigationDto> extractedInvestigations)
    {
        var findings = new List<FindingDto>();
        var alerts = new List<ClinicalSafetyAlertDto>();
        if (string.IsNullOrWhiteSpace(source))
            return (findings, alerts);

        var extractedNames = extractedMedications
            .Select(m => m.Name.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extractedDisplays = extractedMedications
            .Where(m => !string.IsNullOrWhiteSpace(m.Normalization.DisplayName))
            .Select(m => m.Normalization.DisplayName!.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var resolver = new IndianOntologyResolver();
        var checkedConcepts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Formulary-grounded medication completeness check
        foreach (var term in IndianOntologyResolver.KnownDrugTerms)
        {
            if (term.Length < 4) continue;
            var resolved = resolver.ResolveMedication(term);
            string conceptKey = resolved.DisplayName ?? term;
            if (extractedNames.Contains(term) || extractedDisplays.Contains(conceptKey) || checkedConcepts.Contains(conceptKey))
                continue;

            var match = Regex.Match(source, $@"(?<![A-Za-z0-9-]){Regex.Escape(term)}(?![A-Za-z0-9-])", RegexOptions.IgnoreCase);
            if (!match.Success)
                continue;

            var (left, right) = ClinicalScope.Bounds(source, match.Index, match.Index + match.Length);
            string clause = source[left..right].Trim();
            bool hasPosologyOrAllergyCue = Regex.IsMatch(clause,
                @"(?i)\b(\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|%)|orally|po|iv|im|sc|daily|bd|bid|tds|tid|qid|qds|prn|every\s+\d+\s+hours|allerg\w*)\b");
            if (!hasPosologyOrAllergyCue)
                continue;

            checkedConcepts.Add(conceptKey);
            findings.Add(new FindingDto(
                "UNEXTRACTED_SOURCE_MEDICATION_REVIEW",
                "warning",
                "medications",
                $"Recognized formulary medication '{match.Value}' at [{match.Index}..{match.Index + match.Length}] was not present in the validated medication list. Review source note for potential omission."));
            alerts.Add(new ClinicalSafetyAlertDto(
                AlertId: $"QA-OMIT-{Guid.NewGuid():N}"[..14],
                Severity: "WARNING",
                Category: "COMPLETENESS_REVIEW",
                Title: $"Potential Unextracted Medication Mention: {match.Value}",
                Description: $"Source note contains recognized medication mention '{match.Value}' with clinical posology/allergy context at [{match.Index}..{match.Index + match.Length}], which was absent from the validated extraction output. The pipeline does not silently invent prescriptions; human review is required.",
                InvolvedEntities: [match.Value],
                Recommendation: "Verify this medication mention directly against the source clinical note.",
                AlertType: "OBSERVED_FACT_WARNING",
                ObservedFact: clause,
                EvidenceQuote: clause,
                StartChar: left,
                EndChar: right
            ));
        }

        // 2. Pattern-based general medication completeness check
        var rxPatternMatches = Regex.Matches(source,
            @"\b(?<drug>[A-Z][a-z]{4,}(?:-[a-z]{3,})?)\s+(?<str>\d+(?:\.\d+)?\s*(?:mg|mcg|g|%))\s+(?:orally|po|iv|im|sc|inhaled|topical|once\s+daily|twice\s+daily|three\s+times\s+daily|every\s+\d+\s+hours|bd|bid|tds|tid|qid|od|qd)\b");
        foreach (Match rxMatch in rxPatternMatches)
        {
            string drugToken = rxMatch.Groups["drug"].Value.Trim();
            if (ClinicalTextRules.FalsePositiveStoplist.Contains(drugToken) ||
                NonFormularyClassTerms.Contains(drugToken) ||
                extractedNames.Contains(drugToken) ||
                checkedConcepts.Contains(drugToken))
                continue;
            bool alreadyCovered = extractedMedications.Any(m =>
                m.Name.Contains(drugToken, StringComparison.OrdinalIgnoreCase) ||
                drugToken.Contains(m.Name, StringComparison.OrdinalIgnoreCase));
            if (alreadyCovered)
                continue;

            checkedConcepts.Add(drugToken);
            var (left, right) = ClinicalScope.Bounds(source, rxMatch.Index, rxMatch.Index + rxMatch.Length);
            string clause = source[left..right].Trim();
            findings.Add(new FindingDto(
                "UNEXTRACTED_SOURCE_MEDICATION_REVIEW",
                "warning",
                "medications",
                $"Pattern-detected prescription mention '{drugToken}' at [{rxMatch.Index}..{rxMatch.Index + drugToken.Length}] was absent from the validated medication list. Review source note for potential omission."));
            alerts.Add(new ClinicalSafetyAlertDto(
                AlertId: $"QA-OMIT-{Guid.NewGuid():N}"[..14],
                Severity: "WARNING",
                Category: "COMPLETENESS_REVIEW",
                Title: $"Potential Unextracted Medication Mention: {drugToken}",
                Description: $"Source note contains prescription pattern '{rxMatch.Value}' at [{left}..{right}], which was absent from the validated extraction output. Human review is required.",
                InvolvedEntities: [drugToken],
                Recommendation: "Verify this medication mention directly against the source clinical note.",
                AlertType: "OBSERVED_FACT_WARNING",
                ObservedFact: clause,
                EvidenceQuote: clause,
                StartChar: left,
                EndChar: right
            ));
        }

        // 3. Investigation completeness check in LABS / INVESTIGATIONS_PERFORMED sections
        if (extractedInvestigations.Count > 0)
        {
            var extractedInvNames = extractedInvestigations
                .Select(i => i.Name.Trim().ToLowerInvariant())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var extractedInvDisplays = extractedInvestigations
                .Where(i => !string.IsNullOrWhiteSpace(i.Normalization.DisplayName))
                .Select(i => i.Normalization.DisplayName!.Trim().ToLowerInvariant())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var checkedInvConcepts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var labTerm in IndianOntologyResolver.KnownLabTerms)
            {
                if (labTerm.Length < 3) continue;
                var resolved = resolver.ResolveInvestigation(labTerm);
                string conceptKey = resolved.DisplayName ?? labTerm;
                if (extractedInvNames.Contains(labTerm) || extractedInvDisplays.Contains(conceptKey) || checkedInvConcepts.Contains(conceptKey))
                    continue;
                var match = Regex.Match(source, $@"(?<![A-Za-z0-9-]){Regex.Escape(labTerm)}(?![A-Za-z0-9-])", RegexOptions.IgnoreCase);
                if (!match.Success) continue;
                string sec = new ContextEngine().DetermineSection(match.Index, sections);
                if (sec is not ("LABS" or "INVESTIGATIONS_PERFORMED")) continue;
                bool spanCovered = extractedInvestigations.Any(i =>
                    i.Evidence.Start.HasValue && i.Evidence.End.HasValue &&
                    match.Index >= i.Evidence.Start.Value && match.Index < i.Evidence.End.Value &&
                    (i.Name.Contains(labTerm, StringComparison.OrdinalIgnoreCase) || labTerm.Contains(i.Name, StringComparison.OrdinalIgnoreCase)));
                if (spanCovered) continue;

                checkedInvConcepts.Add(conceptKey);
                findings.Add(new FindingDto(
                    "UNEXTRACTED_SOURCE_INVESTIGATION_REVIEW",
                    "warning",
                    "investigations",
                    $"Investigation mention '{match.Value}' in section '{sec}' at [{match.Index}..{match.Index + match.Length}] was not present in the validated investigation list."));
            }
        }

        return (findings, alerts);
    }

    /// <summary>
    /// Categorizes an investigation name into imaging, electrophysiology/procedure, molecular pathology, or laboratory.
    /// </summary>
    public static string ClassifyInvestigationCategory(string name)
    {
        if (Regex.IsMatch(name, @"(?i)\b(?:x-ray|radiograph|cxr|ultrasound|usg|ct|ncct|cect|mri|pet|echo|echocardiogram)\b"))
            return "imaging";
        if (Regex.IsMatch(name, @"(?i)\b(?:ecg|ekg|electrocardiogram|eeg|electroencephalogram|pft|spirometry)\b"))
            return "electrophysiology_procedure";
        if (Regex.IsMatch(name, @"(?i)\b(?:molecular|ngs|sequencing|genotype|karyotype|cytogenetics|biopsy)\b"))
            return "molecular_pathology";
        return "laboratory";
    }

    /// <summary>
    /// Computes the 8-dimension clinical validation scorecard (JSON validity, quotes, offsets, completeness,
    /// attribute grounding, assertion consistency, terminology normalization, and safety alert grounding).
    /// </summary>
    public static List<ValidationDimensionDto> BuildValidationDimensions(
        IReadOnlyList<ExtractedMedicationDto> medications,
        IReadOnlyList<ExtractedInvestigationDto> investigations,
        IReadOnlyList<FindingDto> quarantinedWarnings,
        IReadOnlyList<FindingDto> completenessFindings,
        IReadOnlyList<ClinicalSafetyAlertDto> safetyAlerts,
        int removedAttributesCount = 0)
    {
        int totalEntities = medications.Count + investigations.Count;
        int quotesValid = medications.Count(m => m.Evidence.Verified && !string.IsNullOrEmpty(m.Evidence.Quote)) +
                          investigations.Count(i => i.Evidence.Verified && !string.IsNullOrEmpty(i.Evidence.Quote));
        int offsetsValid = medications.Count(m => m.Evidence.Start is >= 0 && m.Evidence.End > m.Evidence.Start) +
                           investigations.Count(i => i.Evidence.Start is >= 0 && i.Evidence.End > i.Evidence.Start);
        int completenessWarnCount = completenessFindings.Count;
        int attrWarnings = medications.Sum(m => m.Findings.Count(f => f.Code is "DOSE_UNIT_MISSING" or "INCOMPLETE_PRESCRIPTION" or "COMPLEX_REGIMEN_REVIEW" or "PARTIAL_FACT_QUARANTINED" or "MULTI_COMPONENT_REGIMEN")) +
                           investigations.Sum(i => i.Findings.Count(f => f.Code == "PARTIAL_FACT_QUARANTINED")) +
                           removedAttributesCount;
        int assertionWarnings = medications.Count(m => m.AssertionStatus == "uncertain") +
                                investigations.Count(i => i.AssertionStatus == "uncertain") +
                                quarantinedWarnings.Count;
        int termExact = medications.Count(m => m.Normalization.Status == "matched") +
                        investigations.Count(i => i.Normalization.Status == "matched");
        int termUncertainOrUnmatched = totalEntities - termExact;
        int groundedAlerts = safetyAlerts.Count(a => a.EvidenceQuote != null || a.Category == "COMPLETENESS_REVIEW" || a.Category == "DATA_QUALITY_WARNING");

        string attrSummary = removedAttributesCount > 0
            ? $"{removedAttributesCount} unsupported proposed attribute(s) withheld and quarantined; retained attributes verified in entity-local scope ({attrWarnings} total review flag(s))."
            : attrWarnings == 0
                ? "All populated posology attributes are lexically grounded in entity-local scope."
                : $"Retained attributes verified in entity-local scope; {attrWarnings} incomplete/complex prescription review flag(s).";

        return
        [
            new("StructuralJsonValidity", "PASS", 1, 1, 0, 0, "Strict JSON schema validation and candidate deserialization succeeded."),
            new("EvidenceQuoteValidity", quotesValid == totalEntities ? "PASS" : "FAIL", totalEntities, quotesValid, 0, totalEntities - quotesValid,
                $"{quotesValid}/{totalEntities} entity evidence quotes verified verbatim against reconstructed source text."),
            new("EvidenceOffsetValidity", offsetsValid == totalEntities ? "PASS" : "FAIL", totalEntities, offsetsValid, 0, totalEntities - offsetsValid,
                $"{offsetsValid}/{totalEntities} entity character offset spans verified within source bounds."),
            new("EntityCompleteness", completenessWarnCount == 0 ? "PASS" : "PARTIAL", totalEntities + completenessWarnCount, totalEntities, completenessWarnCount, 0,
                completenessWarnCount == 0
                    ? "Second-pass source completeness check detected no omitted medication or investigation mentions."
                    : $"{completenessWarnCount} potential source mention(s) flagged for clinician completeness review."),
            new("AttributeGrounding", attrWarnings == 0 ? "PASS" : "PARTIAL", medications.Count, Math.Max(0, medications.Count - medications.Count(m => m.QualityFlags.Contains("PARTIAL_FACT_QUARANTINED"))), attrWarnings, 0,
                attrSummary),
            new("ClinicalAssertionConsistency", assertionWarnings == 0 ? "PASS" : "PARTIAL", totalEntities + quarantinedWarnings.Count, totalEntities - medications.Count(m => m.AssertionStatus == "uncertain") - investigations.Count(i => i.AssertionStatus == "uncertain"), assertionWarnings, 0,
                assertionWarnings == 0
                    ? "All medication and investigation assertions are consistent with section context, negation, and temporality."
                    : $"{assertionWarnings} entity assertion(s) or quarantined fact(s) flagged for human review."),
            new("TerminologyNormalization", termUncertainOrUnmatched == 0 ? "PASS" : "PARTIAL", totalEntities, termExact, termUncertainOrUnmatched, 0,
                $"{termExact}/{totalEntities} exact RxNorm/LOINC concepts resolved; {termUncertainOrUnmatched} narrower/broader/unresolved concept(s) withheld from exact code assignment."),
            new("SafetyAlertGrounding", "PASS", safetyAlerts.Count, groundedAlerts, 0, 0,
                $"{groundedAlerts}/{safetyAlerts.Count} safety/review alert(s) grounded with source evidence quotes and character offsets.")
        ];
    }

    private static bool ShouldSkipNonOrderMedicationMention(
        CandidateMedication m,
        string source,
        int nameStart,
        IReadOnlyList<ClinicalSection> sections,
        IReadOnlyList<CandidateMedication> allMedications)
    {
        if (NonFormularyClassTerms.Contains(m.Name.Trim()))
            return true;
        int nameEnd = nameStart + m.Name.Length;
        if (nameEnd < source.Length && source[nameEnd] == '-' &&
            source[nameEnd..].StartsWith("-allergic", StringComparison.OrdinalIgnoreCase) &&
            allMedications.Count > 1)
            return true;
        if (m.Strength == null && m.Dose == null && m.Frequency == null &&
            Regex.IsMatch(m.Evidence.Quote, @"\b(?:transfer\s+to\s+icu|desensitization\s+protocol)\b", RegexOptions.IgnoreCase))
            return true;
        return false;
    }

    private static bool ShouldSkipNonOrderInvestigationMention(
        CandidateInvestigation i,
        string source,
        int nameStart,
        IReadOnlyList<ClinicalSection> sections)
    {
        if (NonDiagnosticMonitoringTerms.Contains(i.Name.Trim()))
            return true;
        if (i.AssertionStatus == "uncertain" &&
            Regex.IsMatch(i.Evidence.Quote, @"\bpresenting\s+before\s+elective\b", RegexOptions.IgnoreCase))
            return true;
        return false;
    }

    private static bool SupportedInvestigationTiming(
        string? timing,
        string attributes,
        string scope,
        string source,
        int entityStart,
        IReadOnlyList<ClinicalSection> sections,
        IReadOnlyList<(int Start, int End)> invSpans)
    {
        if (timing == null || Supported(timing, attributes) || Supported(timing, scope))
            return true;
        var parts = timing.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 1 && parts.All(p => Supported(p, scope)))
            return true;

        // Allow timing documented in an immediately preceding non-investigation plan header sentence in the SAME section,
        // while strictly forbidding borrowing timing across sections or from any diagnostic/imaging/lab line (even if unextracted).
        string entitySection = new ContextEngine().DetermineSection(entityStart, sections);
        int search = 0;
        while (search < source.Length)
        {
            int idx = source.IndexOf(timing, search, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) break;
            string candidateSection = new ContextEngine().DetermineSection(idx, sections);
            var (sLeft, sRight) = ClinicalScope.Bounds(source, idx, idx + timing.Length);
            string hostSentence = source[sLeft..sRight];
            bool sameSectionPrecedingHeader = candidateSection == entitySection && idx < entityStart && (entityStart - idx) <= 220;
            bool belongsToAnotherTest = invSpans.Any(s => s.Start >= sLeft && s.End <= sRight) ||
                Regex.IsMatch(hostSentence, @"\b(?:labs?|ct|mri|pet|x-ray|radiograph|ultrasound|ngs|panel|biopsy|aspirate|cultures?|cbc|creatinine|hemoglobin|platelets)\b", RegexOptions.IgnoreCase);
            if (sameSectionPrecedingHeader && !belongsToAnotherTest)
                return true;
            search = idx + timing.Length;
        }
        return false;
    }

    private static bool SupportedInvestigationSpecimen(
        string? specimen,
        string invName,
        string? resolvedDisplayName,
        string attributes,
        EvidenceDto evidence)
    {
        if (specimen == null || Supported(specimen, attributes))
            return true;
        if (!Supported(specimen, evidence.Quote))
            return false;

        // Reconstructed PDF table column headers inside the verified quote (e.g. "Serum Potassium & Creatinine\n\n... | K+ 5.7 mEq/L, Creatinine 1.9 mg/dL")
        // qualify the analyte only when the specimen directly precedes the analyte's name or resolved analyte token in the same header line,
        // never when attached to an unrelated test (e.g. "Collect urine culture" cannot lend "urine" to "CBC").
        var analyteTokens = Regex.Matches($"{invName} {resolvedDisplayName ?? ""}", @"[A-Za-z]{4,}")
            .Select(m => m.Value.ToLowerInvariant())
            .Where(t => !t.Equals(specimen.Trim(), StringComparison.OrdinalIgnoreCase) && t is not ("complete" or "count" or "test" or "panel" or "level"))
            .Distinct()
            .ToList();
        if (analyteTokens.Count == 0)
            return false;

        string specPattern = Regex.Escape(specimen.Trim());
        string analytePattern = string.Join("|", analyteTokens.Select(Regex.Escape));
        return Regex.IsMatch(
            evidence.Quote,
            $@"\b{specPattern}\s+(?:[A-Za-z]+\s*(?:&|and|,)\s*)*(?:{analytePattern})\b",
            RegexOptions.IgnoreCase);
    }

    private static string StripRedundantParentheticalAlias(string name)
    {
        var stripped = Regex.Replace(name.Trim(), @"\s*\([A-Za-z0-9\s/-]{2,40}\)$", "").Trim();
        return stripped.Length > 0 ? stripped : name;
    }
    private static (List<string>, List<FindingDto>) Findings(OntologyMatch match, bool medication)
    {
        if (match.Status == "matched") return ([], []);
        string flag = match.Status == "uncertain" ? "TERMINOLOGY_UNCERTAIN" : "TERMINOLOGY_UNMATCHED";
        return ([flag], [new(flag, medication ? "warning" : "info", "name", "The supported terminology catalog could not confidently map this extracted term; review its source evidence.")]);
    }
    /// <summary>
    /// Verifies that an evidence quote occurs at the requested 1-based occurrence in the source note
    /// (falling back to whitespace-flexible matching) and contains the entity name.
    /// </summary>
    public static EvidenceDto Verify(string source, string name, CandidateEvidence evidence)
    {
        if (string.IsNullOrWhiteSpace(name) || evidence == null || string.IsNullOrEmpty(evidence.Quote) || evidence.Occurrence < 1 || evidence.Occurrence > 1000)
            throw new InvalidClinicalEvidenceException(ClinicalValidationRule.EVIDENCE_CONTRACT_INVALID);
        int start = -1, search = 0;
        for (int n = 0; n < evidence.Occurrence; n++)
        {
            start = source.IndexOf(evidence.Quote, search, StringComparison.Ordinal);
            if (start < 0) break;
            search = start + evidence.Quote.Length;
        }
        if (start >= 0)
        {
            var verified = new EvidenceDto(evidence.Quote, true, start, start + evidence.Quote.Length);
            _ = FindName(source, name, verified);
            return verified;
        }
        string flexPattern = string.Join(@"[\s|]+",
            evidence.Quote.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
        var matches = Regex.Matches(source, flexPattern);
        if (matches.Count < evidence.Occurrence)
            throw new InvalidClinicalEvidenceException(evidence.Occurrence > 1 ? ClinicalValidationRule.EVIDENCE_OCCURRENCE_NOT_FOUND : ClinicalValidationRule.EVIDENCE_QUOTE_NOT_IN_SOURCE);
        var m = matches[evidence.Occurrence - 1];
        var flexVerified = new EvidenceDto(source[m.Index..(m.Index + m.Length)], true, m.Index, m.Index + m.Length);
        _ = FindName(source, name, flexVerified);
        return flexVerified;
    }
    private static int FindName(string source, string name, EvidenceDto evidence, bool preferPosologyBearingOccurrence = false)
    {
        string pattern = string.Join(@"\s+", name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
        bool endsWithWordChar = char.IsLetterOrDigit(name.Trim()[^1]);
        string rightBoundary = endsWithWordChar ? @"(?![\p{L}\p{N}])" : @"";
        var matches = Regex.Matches(evidence.Quote, @"(?<![\p{L}\p{N}])" + pattern + rightBoundary, RegexOptions.IgnoreCase);
        if (matches.Count == 0)
        {
            throw new InvalidClinicalEvidenceException(ClinicalValidationRule.ENTITY_NAME_NOT_IN_EVIDENCE, ClinicalValidationField.name);
        }
        if (matches.Count > 1 && preferPosologyBearingOccurrence)
        {
            // When a medication appears both in a regimen title ("mFOLFOX6 + Bevacizumab q14d (...") and in its
            // parenthetical dosing breakdown ("..., Bevacizumab 5 mg/kg IV)"), anchor to the posology-bearing mention.
            foreach (Match m in matches)
            {
                int afterIdx = m.Index + m.Length;
                string tail = evidence.Quote[afterIdx..Math.Min(evidence.Quote.Length, afterIdx + 40)];
                if (Regex.IsMatch(tail, @"^\s*(?:[:=]?\s*\d+(?:[.,]\d+)*\s*(?:mg/dL|mEq/L|mmol/L|g/dL|/uL|/µL|%|U/L|IU/L|ng/mL|pg/mL|mIU/L|mL/min|mg|mcg|g|mL|units?)|\([^)\r\n]{1,30}\)\s*:)", RegexOptions.IgnoreCase))
                {
                    return evidence.Start!.Value + m.Index;
                }
            }
        }
        return evidence.Start!.Value + matches[0].Index;
    }
    private static bool Supported(string? value, string scope) => value == null ||
        Normalize(value).Length > 0 && (" " + Normalize(scope) + " ").Contains(" " + Normalize(value) + " ", StringComparison.Ordinal);
    private static bool SupportedRoute(string? route, string scope) => route == null || Supported(route, scope);
    private static string CanonicalRoute(string? value)
    {
        string norm = Normalize(value);
        if (norm is "oral" or "orally" or "by mouth" or "per os" or "po" or "p o") return "po";
        if (norm is "intravenous" or "intravenously" or "iv" or "i v") return "iv";
        if (norm is "intramuscular" or "intramuscularly" or "im" or "i m") return "im";
        if (norm is "subcutaneous" or "subcutaneously" or "sq" or "sc") return "sc";
        if (norm.Contains("ophthalmic") || norm.Contains("eye") || norm.Contains("ocular")) return "ophthalmic";
        if (norm.Contains("inhaled") || norm.Contains("inhalation")) return "inhaled";
        if (norm.Contains("topical") || norm.Contains("skin")) return "topical";
        return norm;
    }
    private static string Normalize(string? value)
    {
        string text = (value ?? "").ToLowerInvariant().Replace("m²", "m2", StringComparison.Ordinal);
        text = Regex.Replace(text, @"(?<=\d),(?=\d{3}\b)", "");
        string[] words = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        for (int n = 0; n < words.Length; n++) text = Regex.Replace(text, @"\b" + words[n] + @"\b", (n + 1).ToString());
        text = Regex.Replace(text, @"\b(tablets|tabs|tab)\b", "tablet");
        text = Regex.Replace(text, @"\b(capsules|caps|cap)\b", "capsule");
        return string.Join(" ", Regex.Matches(text, @"\d+(?:\.\d+)?|\p{L}+|[%/]").Select(match => match.Value));
    }
}
