// Stage 18 validator and coverage auditor for follow-up appointments, care advice, and other clinical recommendations:
// enforces verbatim source anchoring, category separation, attribute grounding, and completeness tracking.
using System.Text.RegularExpressions;
using Apollo.Backend.Models;

namespace Apollo.Backend.Clinical;

/// <summary>Stage 18 extension of the existing evidence validator. It never generates clinical recommendations.</summary>
public static class RecommendationEvidenceValidator
{
    public const string Version = "recommendation-coverage-v2";
    private static bool Has(string value, string pattern) => Regex.IsMatch(value, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, string> CarePatterns = new()
    {
        ["walking"] = @"\bwalk\w*\b",
        ["weight_management"] = @"\bweight\s+(?:management|loss|reduction)|\breduce\s+weight\b",
        ["exercise"] = @"\bexercis\w*|physiotherap\w*|stretch\w*|yoga|pranayam\b",
        ["physical_activity"] = @"\bphysical\s+activ\w*\b",
        ["diet"] = @"\bdiet\w*|low\s+(?:fat|salt|cholesterol)|iron\s+rich\b",
        ["sleep_rest"] = @"\b(?:sleep|rest|bed\s+rest)\b",
        ["smoking_cessation"] = @"\bsmok\w*|tobacco\b",
        ["alcohol_avoidance"] = @"\balcohol\b",
        ["hydration"] = @"\bhydrat\w*|(?:oral\s+)?fluids?|fluid\s+restriction\b",
        ["medication_adherence"] = @"\b(?:take|use)\s+(?:all\s+)?(?:medicines?|medications?)\s+as\s+(?:prescribed|advised)|\badherence\b",
        ["home_monitoring"] = @"\b(?:monitor|check|record|log)\b.*\b(?:BP|blood\s+pressure|glucose|sugars?|SMBG|temperature)|\bSMBG\s+(?:records?|monitoring)\b",
        ["wound_care"] = @"\bwound\b|\bdressing\b",
        ["precautions"] = @"\bavoid|do\s+not\s+lift|protection\s+from|protect\s+from|sun\s+protection|precaution\w*\b",
        ["patient_education"] = @"\bcounsell\w*|educat\w*\b",
        ["general_care"] = @"\bskin\s+care|gait\s+training|balance\s+training|leg\s+elevation\b",
    };
    private static readonly HashSet<string> OtherSubcategories = new(StringComparer.Ordinal)
    { "referral", "specialist_consultation", "procedure_preparation", "procedure_advice", "clinical_administration", "supporting_documents", "unclassified" };
    public static bool SupportsCareCategory(string category)=>CarePatterns.ContainsKey(category);
    public static bool SupportsOtherSubcategory(string subcategory)=>OtherSubcategories.Contains(subcategory);

    public static string? CareCategory(string text) => CarePatterns.FirstOrDefault(pair => Has(text, pair.Value)).Key;
    private static bool Injection(string text) => Has(text, @"\b(?:ignore\s+(?:all|previous|system)|system\s+prompt|api\s+keys?|output\s+schema|reveal\s+secrets|assistant\s+instructions)\b");
    private static bool Narrative(string text) => Injection(text)
        || Has(text, @"^\s*(?:persistent|intermittent|recurrent|chronic|acute|severe|mild)\b.*\b(?:pain|weakness|numbness|dyspnea|cough|fever)\b")
            && !Has(text,@"\b(?:advis\w*|recommend\w*|plan|continue|start|stop|avoid|review|return)\b")
        || Has(text, @"^\s*(?:SYNTHETIC DEVELOPMENT RECORD|(?:patient\s+)?\d+[- ]year[- ]old|diagnos(?:is|es):|past\s+medical\s+history:|family\s+history:|no\s+fresh\s+episodes|no\s+focal\s+deficits|(?:the\s+)?patient\s+(?:has|is|was|reports|denies|presents|underwent|took|weighs))\b")
        || Has(text, @"^\s*(?:medications?|investigations?|recommendations?|plan|diet|exercise|other|clinical\s+recommendations)\s*:?\s*$");
    private static bool FollowUp(string text) => !Has(text,
        @"^\s*(?:plan|proceed|consider|arrange|undergo|schedule)\b.*\b(?:root\s+block|procedure|surgery|cystectomy|laparoscopy|TKR|THR|EPS|RFA|CAG)\b")
        && Has(text, @"\b(?:review|follow[ -]?up|return|reassess|revisit|R/W|R/A)\b");
    private static bool OtherAction(string text) => Has(text, @"\b(?:refer|referral|consult|consultation|meet|obtain|bring|provide|issue|certificate|submit|arrange|collect|prepare|admit|admission|plan|proceed|fasting\s+before|NPO|nil\s+by\s+mouth|root\s+block|cystectomy|laparoscopy|TKR|THR|EPS|RFA|CAG|radiotherapy|do\s+the\s+needful|continue\s+(?:as\s+before|usual\s+care)|as\s+advised)\b");
    private static bool Conditional(string text) => Has(text, @"\b(?:if|unless|when|depending\s+on|in\s+case|provided\s+that)\b");
    private static string OtherSubtype(string text) => Has(text, @"\brefer\w*\b") ? "referral"
        : Has(text, @"\bconsult\w*|\bmeet\b|\bopinion\b") ? "specialist_consultation"
        : Has(text, @"\bcertificate\w*|\bdocuments?\b|\bold\s+(?:records|papers)\b") ? "supporting_documents"
        : Has(text, @"\bprepare\b|\bNPO\b|\bnil\s+by\s+mouth\b|\bfasting\s+before\b") ? "procedure_preparation"
        : Has(text, @"\bprocedure|surgery|admission|admit|laparoscopy|cystectomy|root\s+block|TKR|THR|EPS|RFA|CAG|radiotherapy\b") ? "procedure_advice"
        : Has(text, @"\bsubmit|issue|arrange|provide|obtain|collect\b") ? "clinical_administration" : "unclassified";
    private static string Assertion(string text) => Has(text, @"\bpreviously\s+advised|\blast\s+visit\b|\bhistorically\b") ? "historical"
        : Has(text, @"\b(?:no\s+(?:further\s+)?(?:review|follow[ -]?up)|not\s+(?:required|recommended)|no\s+need)\b") ? "negated"
        : Conditional(text) ? "conditional" : "recommended";

    /// <summary>
    /// Represents an actionable clinical phrase detected in the source note for recommendation coverage auditing.
    /// </summary>
    public sealed record SourceAction(int Start, int End, string Text, string? Category);
    /// <summary>
    /// Segments the source note into clause-level and coordinated action spans (filtering narrative/headers/injections)
    /// to audit whether every documented clinical recommendation is represented in the output.
    /// </summary>
    public static IReadOnlyList<SourceAction> SourceActions(string source)
    {
        var actions = new List<SourceAction>();
        // UTF-16 offsets deliberately match the existing EvidenceDto and Angular source indexing.
        foreach (Match clause in Regex.Matches(source, @"[^\r\n;]+?(?:[.!?](?=\s|$)|(?=[\r\n;]|$))"))
        {
            int start = clause.Index;
            string text = clause.Value;
            int lead = text.Length - text.TrimStart().Length;
            start += lead; text = text.Trim();
            if (text.Length == 0 || Narrative(text)) continue;
            var cuts = Regex.Matches(text, @"\s+and\s+|,\s*", RegexOptions.IgnoreCase)
                .Where(m => {
                    string right = Regex.Split(text[(m.Index + m.Length)..], @",|\band\b", RegexOptions.IgnoreCase)[0].Trim();
                    return CareCategory(right) != null
                        || Has(right, @"^(?:review|return|follow[ -]?up|refer|consult|bring|obtain|provide|plan|prepare|start|continue|stop|hold|repeat|order)\b");
                })
                .Select(m => (m.Index, m.Length)).ToArray();
            int offset = 0;
            foreach (var cut in cuts.Append((text.Length, 0)))
            {
                string atom = text[offset..cut.Item1];
                int trim = atom.Length - atom.TrimStart().Length;
                atom = atom.Trim();
                if (atom.Length > 0 && !Narrative(atom))
                {
                    string? category = FollowUp(atom) ? "followUps" : CareCategory(atom) != null ? "careAdvice" : OtherAction(atom) ? "otherRecommendations" : null;
                    var terms = VersionedClinicalTerminology.Recognize(atom, "MEDICATION")
                        .Concat(VersionedClinicalTerminology.Recognize(atom, "INVESTIGATION")).ToList();
                    if (category == "otherRecommendations" && terms.Count > 0
                        && !Has(atom, @"\brefer\w*|consult\w*|certificate|documents?|procedure|surgery|prepare|NPO|admission\b")) category = null;
                    bool drugAction = Has(atom, @"\b(?:start|continue|stop|hold|prescribe|increase|decrease|repeat|order|TAB|CAP|INJ)\b");
                    // Core entity spans are separate audit actions, so a missing sibling test cannot hide behind one broad quote.
                    if (category == null && terms.Count > 0 && (drugAction || !Has(atom, @"\b(?:history|diagnos\w*|baseline|result|normal|negative)\b")))
                    {
                        foreach (var term in terms.DistinctBy(t => (t.Start, t.End)))
                            actions.Add(new(start + offset + trim + term.Start, start + offset + trim + term.End,
                                atom[term.Start..term.End], term.Category == "MEDICATION" ? "medications" : "investigations"));
                    }
                    else if (category != null || drugAction)
                        actions.Add(new(start + offset + trim, start + offset + trim + atom.Length, atom, category));
                }
                offset = cut.Item1 + cut.Item2;
            }
        }
        return actions;
    }

    /// <summary>
    /// Validates, deduplicates, and attaches follow-ups, care advice, and other recommendations to an extraction response,
    /// flagging contradictory follow-up instructions and computing the Stage 18 RecommendationCoverage audit.
    /// </summary>
    public static ClinicalExtractionResponse Attach(ClinicalExtractionResponse result, ClinicalCandidate candidate, string source)
    {
        if (candidate.FollowUps == null && candidate.CareAdvice == null && candidate.OtherRecommendations == null) return result;
        if (candidate.FollowUps == null || candidate.CareAdvice == null || candidate.OtherRecommendations == null
            || candidate.FollowUps.Count + candidate.CareAdvice.Count + candidate.OtherRecommendations.Count > 1000)
            throw new InvalidClinicalEvidenceException(ClinicalValidationRule.CANDIDATE_COLLECTION_INVALID);

        var followUps = new List<FollowUpRecommendationDto>();
        var careAdvice = new List<CareAdviceRecommendationDto>();
        var other = new List<OtherRecommendationDto>();
        var rejected = new List<RecommendationRejectionDto>();
        var acceptedSpans = new List<(string Category, int Start, int End, string Status)>();
        var sourceActions = SourceActions(source);

        (EvidenceDto Evidence, int Start, int End, string Scope)? Anchor(string instruction, CandidateEvidence evidence, string category)
        {
            try
            {
                // New recommendation quotes must be exact, even where older core entities permit PDF whitespace reconstruction.
                if (evidence == null || !source.Contains(evidence.Quote, StringComparison.Ordinal)) throw new InvalidClinicalEvidenceException();
                var verified = ClinicalResultValidator.Verify(source, instruction, evidence);
                int relative = verified.Quote.IndexOf(instruction, StringComparison.Ordinal);
                if (relative < 0 || instruction.Trim().Length < 2 || Narrative(instruction)) throw new InvalidClinicalEvidenceException();
                int start = verified.Start!.Value + relative, end = start + instruction.Length;
                var containing = sourceActions.Where(a => a.Start <= start && a.End >= end).OrderBy(a => a.End - a.Start).FirstOrDefault();
                string scope = containing?.Text ?? verified.Quote;
                bool overlapsCore = result.Medications.Any(m => CoreOverlap(m.Name, m.Evidence, start, end))
                    || result.Investigations.Any(i => CoreOverlap(i.Name, i.Evidence, start, end));
                bool rightCategory = category switch
                {
                    "followUps" => FollowUp(instruction),
                    "careAdvice" => CareCategory(instruction) != null,
                    _ => !FollowUp(instruction) && CareCategory(instruction) == null && OtherAction(instruction),
                };
                if (!rightCategory || overlapsCore && category != "followUps") { rejected.Add(new(category, "RECOMMENDATION_CATEGORY_OR_DUPLICATE_CONFLICT", verified, "Quarantined")); return null; }
                if (acceptedSpans.Any(s => s.Category != category && s.Start < end && s.End > start))
                { rejected.Add(new(category, "RECOMMENDATION_CATEGORY_OR_DUPLICATE_CONFLICT", verified, "Quarantined")); return null; }
                return (verified, start, end, scope);
            }
            catch (InvalidClinicalEvidenceException)
            {
                rejected.Add(new(category, "RECOMMENDATION_EVIDENCE_REJECTED", null));
                return null;
            }
        }
        bool CoreOverlap(string name, EvidenceDto evidence, int start, int end)
        {
            if (evidence.Start is not int quoteStart) return false;
            int at = evidence.Quote.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            return at >= 0 && start < quoteStart + at + name.Length && end > quoteStart + at;
        }
        string? Attribute(string? value, string scope, string field, List<string> reasons)
        {
            if (value == null) return null;
            int at = scope.IndexOf(value, StringComparison.OrdinalIgnoreCase);
            bool boundary = at >= 0 && (at == 0 || !char.IsLetterOrDigit(scope[at - 1]) || !char.IsLetterOrDigit(value.FirstOrDefault()))
                && (at + value.Length == scope.Length || !char.IsLetterOrDigit(scope[at + value.Length]) || !char.IsLetterOrDigit(value.LastOrDefault()));
            bool semantic = field switch
            {
                "timing" => Has(value, @"\b(?:after|before|in|on|at|next|today|tomorrow|earlier|later|week\w*|day\w*|month\w*|year\w*|hour\w*|morning|night|evening|breakfast|lunch|dinner|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday|January|February|March|April|May|June|July|August|September|October|November|December)\b|\b\d{1,4}[/.-]\d{1,2}[/.-]\d{1,4}\b"),
                "frequency" => Has(value, @"\b(?:daily|weekly|monthly|regular\w*|once|twice|three\s+times|every|OD|BD|BID|TDS|SOS)\b"),
                "duration" => Has(value, @"\b(?:days?|weeks?|months?|years?|hours?|minutes?|until)\b"),
                "documents" => Has(value, @"\breports?|documents?|records?|papers?|results?|images?|scans?|diar\w*|logs?|certificates?|summar\w*\b"),
                "specialty" => Has(value, @"\b(?:Dr|doctor|physician|surgeon|specialist|cardiolog\w*|neurolog\w*|orthopaed\w*|oncolog\w*|renal|nephrolog\w*|endocrinolog\w*|dermatolog\w*|gynaecolog\w*|pain\s+clinic)\b"),
                "reason" => Has(scope, @"\b(?:for|because|due\s+to|regarding)\b"),
                _ => true,
            };
            if (!string.IsNullOrWhiteSpace(value) && boundary && semantic) return scope.Substring(at, value.Length);
            reasons.Add($"Unsupported {field} withheld; clinical review required."); return null;
        }
        string Status(List<string> reasons) => reasons.Count > 0 ? "Partially verified" : "Verified";
        string? Condition(string? value, string scope, List<string> reasons)
        {
            if (value == null) return null;
            var clause = Regex.Match(scope, @"\b(?:if|unless|when|depending\s+on|in\s+case|provided\s+that)\b.*$", RegexOptions.IgnoreCase);
            if (!clause.Success || !clause.Value.Contains(value, StringComparison.OrdinalIgnoreCase)) { reasons.Add("Unsupported condition withheld."); return null; }
            return Attribute(value, scope, "condition", reasons);
        }
        foreach (var item in candidate.FollowUps)
        {
            if (item == null) { rejected.Add(new("followUps", "RECOMMENDATION_ENTITY_NULL", null)); continue; }
            var anchor = Anchor(item.Instruction, item.Evidence, "followUps"); if (anchor is not { } a) continue;
            var reasons = new List<string>();
            string? timing = Attribute(item.Timing, a.Scope, "timing", reasons), reason = Attribute(item.Reason, a.Scope, "reason", reasons),
                specialty = Attribute(item.Specialty, a.Scope, "specialty", reasons), condition = Condition(item.Condition, a.Scope, reasons);
            var documents = (item.DocumentsToBring ?? []).Select(d => Attribute(d, a.Scope, "documents", reasons)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool conditional = Conditional(a.Scope);
            if (item.Conditional != conditional) reasons.Add("Conditionality corrected from source; clinical review required.");
            var duplicate = followUps.FirstOrDefault(f => f.Instruction.Equals(item.Instruction, StringComparison.OrdinalIgnoreCase)
                && f.Timing == timing && f.Condition == condition && f.Reason == reason && f.Specialty == specialty
                && f.Conditional == conditional && f.DocumentsToBring.SequenceEqual(documents) && f.VerificationStatus == Status(reasons)
                && f.AssertionStatus == Assertion(a.Scope) && f.ReviewReasons.SequenceEqual(reasons));
            if (duplicate != null) { duplicate.AdditionalEvidence.Add(a.Evidence); acceptedSpans.Add(("followUps", a.Start, a.End, duplicate.VerificationStatus)); continue; }
            string status = Status(reasons);
            followUps.Add(new(item.Instruction, timing, reason, documents, specialty, conditional, condition, a.Evidence, status, Assertion(a.Scope), reasons, []));
            acceptedSpans.Add(("followUps", a.Start, a.End, status));
        }
        foreach (var item in candidate.CareAdvice)
        {
            if (item == null) { rejected.Add(new("careAdvice", "RECOMMENDATION_ENTITY_NULL", null)); continue; }
            var anchor = Anchor(item.Instruction, item.Evidence, "careAdvice"); if (anchor is not { } a) continue;
            var reasons = new List<string>();
            if (CareCategory(item.Instruction) != item.Category) { rejected.Add(new("careAdvice", "RECOMMENDATION_SUBCATEGORY_CONFLICT", a.Evidence, "Quarantined")); continue; }
            var frequency = Attribute(item.Frequency, a.Scope, "frequency", reasons);
            var duration = Attribute(item.Duration, a.Scope, "duration", reasons);
            var goal = Attribute(item.Goal, a.Scope, "goal", reasons);
            var condition = Condition(item.Condition, a.Scope, reasons);
            var duplicate = careAdvice.FirstOrDefault(c => c.Instruction.Equals(item.Instruction, StringComparison.OrdinalIgnoreCase)
                && c.Category == item.Category && c.Condition == condition && c.Frequency == frequency && c.Duration == duration
                && c.Goal == goal && c.VerificationStatus == Status(reasons) && c.AssertionStatus == Assertion(a.Scope) && c.ReviewReasons.SequenceEqual(reasons));
            if (duplicate != null) { duplicate.AdditionalEvidence.Add(a.Evidence); acceptedSpans.Add(("careAdvice", a.Start, a.End, duplicate.VerificationStatus)); continue; }
            string status = Status(reasons);
            careAdvice.Add(new(item.Category, item.Instruction, frequency, duration, goal, condition, a.Evidence, status, Assertion(a.Scope), reasons, []));
            acceptedSpans.Add(("careAdvice", a.Start, a.End, status));
        }
        foreach (var item in candidate.OtherRecommendations)
        {
            if (item == null) { rejected.Add(new("otherRecommendations", "RECOMMENDATION_ENTITY_NULL", null)); continue; }
            var anchor = Anchor(item.Instruction, item.Evidence, "otherRecommendations"); if (anchor is not { } a) continue;
            var reasons = new List<string>();
            var timing = Attribute(item.Timing, a.Scope, "timing", reasons);
            var condition = Condition(item.Condition, a.Scope, reasons);
            string subcategory = item.Subcategory;
            if (!OtherSubcategories.Contains(subcategory)) { subcategory = "unclassified"; reasons.Add("Unrecognized subcategory requires clinical review."); }
            if (subcategory != OtherSubtype(item.Instruction)) reasons.Add("Subcategory is not established by the instruction; clinical review required.");
            bool ambiguous = subcategory == "unclassified" || Has(item.Instruction, @"\b(?:do\s+the\s+needful|usual\s+care|as\s+before|as\s+advised)\b");
            if (ambiguous) reasons.Add("Instruction meaning requires clinical review; no interpretation has been assumed.");
            var duplicate = other.FirstOrDefault(o => o.Instruction.Equals(item.Instruction, StringComparison.OrdinalIgnoreCase)
                && o.Subcategory == subcategory && o.Timing == timing && o.Condition == condition
                && o.VerificationStatus == (ambiguous ? "Requires review" : Status(reasons))
                && o.AssertionStatus == Assertion(a.Scope) && o.ReviewReasons.SequenceEqual(reasons));
            if (duplicate != null) { duplicate.AdditionalEvidence.Add(a.Evidence); acceptedSpans.Add(("otherRecommendations", a.Start, a.End, duplicate.VerificationStatus)); continue; }
            string status = ambiguous ? "Requires review" : Status(reasons);
            other.Add(new(item.Instruction, subcategory, timing, condition, a.Evidence, status, Assertion(a.Scope), reasons, []));
            acceptedSpans.Add(("otherRecommendations", a.Start, a.End, status));
        }

        // Flag conflicting follow-up recommendations (same specialty/reason both negated and recommended/conditional).
        foreach (var group in followUps.GroupBy(f => (f.Specialty, f.Reason)))
        {
            if (!group.Any(f => f.AssertionStatus == "negated") || !group.Any(f => f.AssertionStatus is "recommended" or "conditional")) continue;
            foreach (var item in group.ToList())
            {
                int index = followUps.IndexOf(item);
                followUps[index] = item with { VerificationStatus = "Requires review",
                    ReviewReasons = [.. item.ReviewReasons, "Conflicting follow-up instructions require clinician reconciliation."] };
            }
            for (int index = 0; index < acceptedSpans.Count; index++)
                if (acceptedSpans[index].Category == "followUps") acceptedSpans[index] = acceptedSpans[index] with { Status = "Requires review" };
        }
        // Audit every source action against accepted spans and core medication/investigation extractions.
        var coverage = new List<RecommendationCoverageItemDto>();
        foreach (var action in sourceActions)
        {
            var matches = acceptedSpans.Where(s => s.Start < action.End && s.End > action.Start && (action.Category == null || s.Category == action.Category)).ToList();
            bool core = action.Category == "medications" && result.Medications.Any(m => CoreOverlap(m.Name, m.Evidence, action.Start, action.End))
                || action.Category == "investigations" && result.Investigations.Any(i => CoreOverlap(i.Name, i.Evidence, action.Start, action.End));
            bool represented = core || matches.Count > 0 && matches.All(m => m.Status == "Verified");
            coverage.Add(new(new(action.Text, true, action.Start, action.End), action.Category,
                represented ? "represented" : "requires_review", represented ? null : "Source instruction is missing, ambiguous, or only partially verified; review the exact source."));
        }
        foreach (var rejectedItem in rejected.Where(r => r.Evidence != null))
        {
            var evidence = rejectedItem.Evidence!;
            if (Narrative(evidence.Quote) || coverage.Any(c => c.Evidence.Start < evidence.End && c.Evidence.End > evidence.Start)) continue;
            // An unfamiliar but grounded candidate must remain visible for review even when the action lexicon cannot classify it.
            coverage.Add(new(evidence, null, "requires_review", "Grounded candidate could not be safely classified; clinician review is required."));
        }
        int missing = coverage.Count(c => c.Disposition == "requires_review");
        var audit = new RecommendationCoverageDto(Version, coverage.Count, coverage.Count - missing, missing, missing == 0, coverage, rejected);
        int warnings = missing + rejected.Count + followUps.Count(f => f.VerificationStatus != "Verified")
            + careAdvice.Count(c => c.VerificationStatus != "Verified") + other.Count(o => o.VerificationStatus != "Verified");
        var dimension = new ValidationDimensionDto("RecommendationCoverage", warnings == 0 ? "passed" : "review_required",
            coverage.Count, coverage.Count - missing, warnings, 0, warnings == 0 ? "Detected source instructions accounted for." : "Source-grounded recommendation coverage requires review.");
        return result with
        {
            SchemaVersion = "2.0.0", FollowUps = followUps, CareAdvice = careAdvice, OtherRecommendations = other, RecommendationCoverage = audit,
            ValidationSummary = result.ValidationSummary with { WarningCount = result.ValidationSummary.WarningCount + warnings,
                Dimensions = [.. result.ValidationSummary.Dimensions ?? [], dimension] },
        };
    }
}
