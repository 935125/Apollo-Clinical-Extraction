// Evaluates end-to-end extraction completeness via a secondary terminology coverage pass,
// classifies document complexity, and constructs the structured Clinical Fact Graph.
using System.Text.RegularExpressions;
using Apollo.Backend.Models;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Wave 2 &amp; Section 9 Clinical Completeness Evaluator, Document Complexity Classifier,
/// Two-Pass Secondary Coverage Comparator, and Clinical Fact Graph Builder.
/// Distinguishes the 6 mandatory clinical completeness states without auto-promoting unverified secondary mentions.
/// </summary>
public static class ClinicalCompletenessEvaluator
{
    public const string FactGraphVersion = "stage17-factgraph-v1";

    /// <summary>
    /// Six canonical slot-level completeness classifications distinguishing source omissions,
    /// parser misses, validation rejections, ambiguity, and unresolved terminology.
    /// </summary>
    public static class SlotStates
    {
        public const string NotDocumentedInSource = "not_documented_in_source";
        public const string DocumentedButMissed = "documented_but_missed";
        public const string ExtractedButIncorrectlyParsed = "extracted_but_incorrectly_parsed";
        public const string ExtractedButRejected = "extracted_but_rejected";
        public const string ExtractedButAmbiguous = "extracted_but_ambiguous";
        public const string ValidlyExtractedTerminologyUnresolved = "validly_extracted_terminology_unresolved";
    }

    /// <summary>
    /// Assigns a coarse clinical complexity tier (oncology, complex inpatient, ambiguous, routine lab,
    /// or simple outpatient) based on high-risk regimens, infusion rates, and narrative ambiguity cues.
    /// </summary>
    public static string ClassifyDocumentComplexity(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return "simple_outpatient";

        bool hasOncologyRegimen = Regex.IsMatch(
            source,
            @"\b(?:m?FOLFOX\d*|FOLFIRI(?:NOX)?|CAPOX|XELOX|R-?CHOP|ABVD|7\+3|chemotherapy|adjuvant|neoadjuvant|cytarabine|daunorubicin|oxaliplatin|bevacizumab|paclitaxel|trastuzumab|cisplatin|pemetrexed)\b|\b\d+(?:\.\d+)?\s*(?:mg|mcg|g)\s*/\s*(?:m2|m²)\b",
            RegexOptions.IgnoreCase);
        if (hasOncologyRegimen)
            return "high_risk_oncology_chemotherapy";

        bool hasComplexInpatient = Regex.IsMatch(
            source,
            @"\b(?:hospital\s+course|discharge\s+summary|intensive\s+care|icu|febrile\s+neutropenia)\b|\b\d+(?:\.\d+)?\s*(?:mcg|mg|units?|mL)\s*/\s*(?:kg\s*/\s*min|hr|h)\b|\b(?:bolus\s+(?:then|followed\s+by)|taper\w*|titrat\w*)\b",
            RegexOptions.IgnoreCase);
        if (hasComplexInpatient)
            return "complex_inpatient";

        bool hasAmbiguity = Regex.IsMatch(
            source,
            @"\b(?:unclear|conflicting|possibly|cannot\s+confirm|differential\s+treatment)\b",
            RegexOptions.IgnoreCase);
        if (hasAmbiguity)
            return "ambiguous_narrative";

        bool hasMeds = Regex.IsMatch(source, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|tablets?|capsules?)\b", RegexOptions.IgnoreCase);
        if (!hasMeds && Regex.IsMatch(source, @"\b(?:cbc|creatinine|hba1c|tsh|x-ray|ct|mri|ultrasound|ecg|culture)\b", RegexOptions.IgnoreCase))
            return "routine_investigation";

        return "simple_outpatient";
    }

    /// <summary>
    /// Runs an independent secondary terminology scan to surface potential omissions, classifies missing
    /// medication/investigation slots into the 6-state taxonomy, and builds the cross-linked Clinical Fact Graph.
    /// </summary>
    public static (ClinicalCompletenessReportDto Completeness, ClinicalFactGraphDto FactGraph) EvaluateAndBuildGraph(
        string source,
        IReadOnlyList<ClinicalSection> sections,
        IReadOnlyList<ExtractedMedicationDto> medications,
        IReadOnlyList<ExtractedInvestigationDto> investigations,
        IReadOnlyList<QuarantinedFactRecordDto> quarantinedFacts,
        IReadOnlyList<FindingDto> completenessFindings,
        bool inputTruncated = false)
    {
        string complexity = ClassifyDocumentComplexity(source);
        var sectionCodes = sections.Select(s => s.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sectionsWithEntities = medications
            .Select(m => m.Provenance?.ClinicalContext?.Section)
            .Concat(investigations.Select(i => i.Provenance?.ClinicalContext?.Section))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Pass B: Independent secondary local coverage scan (catalog + phrase grammar; never auto-promoted to active orders)
        var secondaryMeds = VersionedClinicalTerminology.Recognize(source, "MEDICATION").ToList();
        var secondaryInvs = VersionedClinicalTerminology.Recognize(source, "INVESTIGATION").ToList();
        var disagreements = new List<SecondaryCandidateCoverageDto>();
        var contextEngine = new ContextEngine();

        foreach (var secMed in secondaryMeds)
        {
            bool covered = medications.Any(m =>
                (m.Provenance?.ClinicalContext is { } ctx && ctx.SourceStart < secMed.End && ctx.SourceEnd > secMed.Start) ||
                m.Name.Equals(secMed.Text, StringComparison.OrdinalIgnoreCase));
            if (covered) continue;

            string secCode = contextEngine.DetermineSection(secMed.Start, sections);
            var (l, r) = ClinicalScope.Bounds(source, secMed.Start, secMed.End);
            string clause = source[l..r];
            bool hasClinicalActionOrDose = Regex.IsMatch(
                clause,
                @"(?i)\b(\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|%|units?)|po|orally|iv|im|sc|daily|bd|bid|tds|tid|qid|prn|allerg\w*|discontinu\w*|hold|start|continue)\b");
            string disagreementType = hasClinicalActionOrDose ? "confirmed_omission" : "ambiguous_mention";
            disagreements.Add(new SecondaryCandidateCoverageDto(
                "MEDICATION",
                secMed.Text,
                secCode,
                secMed.Start,
                secMed.End,
                disagreementType,
                hasClinicalActionOrDose ? "flagged_for_completeness_review_not_auto_promoted" : "unqualified_mention_abstained"));
        }

        foreach (var secInv in secondaryInvs)
        {
            bool covered = investigations.Any(i =>
                (i.Provenance?.ClinicalContext is { } ctx && ctx.SourceStart < secInv.End && ctx.SourceEnd > secInv.Start) ||
                i.Name.Equals(secInv.Text, StringComparison.OrdinalIgnoreCase) ||
                i.Name.Contains(secInv.Text, StringComparison.OrdinalIgnoreCase));
            if (covered) continue;

            string secCode = contextEngine.DetermineSection(secInv.Start, sections);
            if (secCode is not ("LABS" or "INVESTIGATIONS_PERFORMED" or "INVESTIGATIONS_PLANNED" or "FOLLOW_UP_PLAN" or "ASSESSMENT_PLAN"))
                continue;
            var (l, r) = ClinicalScope.Bounds(source, secInv.Start, secInv.End);
            if (InvestigationMentionRules.IsThreshold(source[l..r]))
                continue;

            disagreements.Add(new SecondaryCandidateCoverageDto(
                "INVESTIGATION",
                secInv.Text,
                secCode,
                secInv.Start,
                secInv.End,
                "confirmed_omission",
                "flagged_for_completeness_review_not_auto_promoted"));
        }

        // Slot-level 6-state completeness classification + Fact Graph construction
        var slotClassifications = new List<CompletenessItemClassificationDto>();
        foreach (var d in disagreements.Where(x => x.DisagreementType == "confirmed_omission"))
        {
            slotClassifications.Add(new(
                d.Category.ToLowerInvariant(),
                d.Mention,
                "entity",
                SlotStates.DocumentedButMissed,
                $"Secondary candidate coverage detected {d.Category.ToLowerInvariant()} '{d.Mention}' in {d.Section} omitted by primary pass (not auto-promoted)."));
        }
        var medNodes = new List<MedicationFactNodeDto>();
        var invNodes = new List<InvestigationFactNodeDto>();
        var crossLinks = new List<ClinicalRelationshipLinkDto>();

        // Normalize all accepted entity coordinates so attribute scopes respect neighboring entity boundaries.
        var allFactSpans = new List<LocalEntitySpan>();
        foreach (var mSpan in medications)
        {
            int ms = mSpan.Provenance?.ClinicalContext?.SourceStart
                     ?? (mSpan.Evidence.Start is int es && mSpan.Evidence.Quote.IndexOf(mSpan.Name, StringComparison.OrdinalIgnoreCase) is int rel && rel >= 0 ? es + rel : mSpan.Evidence.Start ?? 0);
            int me = mSpan.Provenance?.ClinicalContext?.SourceEnd
                     ?? Math.Min(source.Length, ms + Math.Max(1, mSpan.Name.Length));
            if (me > ms && me <= source.Length)
                allFactSpans.Add(new LocalEntitySpan("MEDICATION", ms, me, mSpan.Name, null, "fact_graph"));
        }
        foreach (var iSpan in investigations)
        {
            int isIdx = iSpan.Provenance?.ClinicalContext?.SourceStart
                        ?? (iSpan.Evidence.Start is int es && iSpan.Evidence.Quote.IndexOf(iSpan.Name, StringComparison.OrdinalIgnoreCase) is int rel && rel >= 0 ? es + rel : iSpan.Evidence.Start ?? 0);
            int ieIdx = iSpan.Provenance?.ClinicalContext?.SourceEnd
                        ?? Math.Min(source.Length, isIdx + Math.Max(1, iSpan.Name.Length));
            if (ieIdx > isIdx && ieIdx <= source.Length)
                allFactSpans.Add(new LocalEntitySpan("INVESTIGATION", isIdx, ieIdx, iSpan.Name, null, "fact_graph"));
        }
        allFactSpans = allFactSpans.DistinctBy(s => (s.Start, s.End)).OrderBy(s => s.Start).ToList();

        for (int idx = 0; idx < medications.Count; idx++)
        {
            var m = medications[idx];
            string nodeId = $"med-{idx}";
            var ctx = m.Provenance?.ClinicalContext;
            string section = ctx?.Section ?? "OTHER";
            int sStart = ctx?.SourceStart
                         ?? (m.Evidence.Start is int es && m.Evidence.Quote.IndexOf(m.Name, StringComparison.OrdinalIgnoreCase) is int rel && rel >= 0 ? es + rel : m.Evidence.Start ?? 0);
            int sEnd = ctx?.SourceEnd ?? Math.Min(source.Length, sStart + Math.Max(1, m.Name.Length));
            var (bLeft, bRight) = sEnd > sStart && sEnd <= source.Length
                ? LocalClinicalScope.Attributes(source, new LocalEntitySpan("MEDICATION", sStart, sEnd, m.Name, null, "fact_graph"), allFactSpans)
                : (0, 0);
            string localClause = bRight > bLeft ? source[bLeft..bRight] : m.Evidence.Quote;

            var components = ctx?.AdministrationComponents ?? [];
            var rels = ctx?.RelationshipLinks?.ToList() ?? [];

            bool hadRejectedField = m.QualityFlags.Contains("PARTIAL_FACT_QUARANTINED");
            bool isComplexOrAmbiguous = m.QualityFlags.Contains("COMPLEX_REGIMEN_REVIEW") ||
                                        m.QualityFlags.Contains("MULTI_COMPONENT_REGIMEN") ||
                                        m.AssertionStatus == "uncertain";
            bool termUnresolved = m.Normalization.Status != "matched";

            string verificationOutcome = hadRejectedField
                ? "PartiallyVerified"
                : isComplexOrAmbiguous
                    ? "RequiresClinicalVerification"
                    : m.AssertionStatus == "uncertain"
                        ? "Unresolved"
                        : "Verified";

            // Evaluate missing dose/route/frequency on active orders using the 6-state taxonomy
            if (m.AssertionStatus is "new_order" or "current_medication")
            {
                if (m.Dose == null && m.Strength == null && components.Count == 0)
                {
                    bool stripped = quarantinedFacts.Any(q => q.EntityType == "medication" && q.Field is "dose" or "strength");
                    bool sourceHasDose = Regex.IsMatch(localClause, @"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|units?|tablets?|capsules?)\b", RegexOptions.IgnoreCase);
                    string cls = stripped ? SlotStates.ExtractedButRejected
                        : isComplexOrAmbiguous ? SlotStates.ExtractedButAmbiguous
                        : sourceHasDose ? SlotStates.DocumentedButMissed
                        : SlotStates.NotDocumentedInSource;
                    slotClassifications.Add(new("medication", m.Name, "dose", cls,
                        cls == SlotStates.NotDocumentedInSource ? "Source note did not document a dose or strength for this medication." : $"Dose unresolved ({cls})."));
                }

                if (m.Route == null)
                {
                    bool stripped = quarantinedFacts.Any(q => q.EntityType == "medication" && q.Field == "route");
                    bool sourceHasRoute = Regex.IsMatch(localClause, @"\b(?:PO|oral|orally|IV|intravenous|IM|SC|subcutaneous|inhaled|topical|ophthalmic)\b", RegexOptions.IgnoreCase);
                    string cls = stripped ? SlotStates.ExtractedButRejected
                        : sourceHasRoute ? SlotStates.DocumentedButMissed
                        : SlotStates.NotDocumentedInSource;
                    slotClassifications.Add(new("medication", m.Name, "route", cls,
                        cls == SlotStates.NotDocumentedInSource ? "Route not documented in source clause." : $"Route unresolved ({cls})."));
                }

                if (m.Frequency == null)
                {
                    bool stripped = quarantinedFacts.Any(q => q.EntityType == "medication" && q.Field == "frequency");
                    bool sourceHasFreq = ClinicalAttributeGrounding.Frequencies(localClause).Count > 0;
                    string cls = stripped ? SlotStates.ExtractedButRejected
                        : isComplexOrAmbiguous ? SlotStates.ExtractedButAmbiguous
                        : sourceHasFreq ? SlotStates.DocumentedButMissed
                        : SlotStates.NotDocumentedInSource;
                    slotClassifications.Add(new("medication", m.Name, "frequency", cls,
                        cls == SlotStates.NotDocumentedInSource ? "Frequency not documented in source clause." : $"Frequency unresolved ({cls})."));
                }

                if (m.Duration == null)
                {
                    bool stripped = quarantinedFacts.Any(q => q.EntityType == "medication" && q.Field == "duration");
                    bool sourceHasDur = Regex.IsMatch(localClause, @"\b(?:for\s+\d+\s*(?:days?|weeks?|months?|hours?|h|cycles?)|days?\s+\d+\s*[-–]\s*\d+|over\s+\d+\s*(?:h|hr|hours?))\b", RegexOptions.IgnoreCase);
                    string cls = stripped ? SlotStates.ExtractedButRejected
                        : sourceHasDur ? SlotStates.DocumentedButMissed
                        : SlotStates.NotDocumentedInSource;
                    slotClassifications.Add(new("medication", m.Name, "duration", cls,
                        cls == SlotStates.NotDocumentedInSource ? "Duration not documented in source clause." : $"Duration unresolved ({cls})."));
                }
            }

            if (termUnresolved)
            {
                slotClassifications.Add(new("medication", m.Name, "terminology", SlotStates.ValidlyExtractedTerminologyUnresolved,
                    m.Normalization.MappingNote ?? "Source mention verified; standard RxNorm code withheld."));
            }

            var (condText, _) = MedicationRelationshipEngine.ExtractConditionality(source, bLeft, bRight);
            var (evtText, _) = MedicationRelationshipEngine.ExtractRelatedClinicalEvent(source, bLeft, bRight);
            string granularAssertion = ctx?.GranularAssertionClass
                ?? MedicationRelationshipEngine.ClassifyGranularMedicationStatus(m.AssertionStatus, m.Action, section, localClause);
            string doseCategory = ctx?.DoseCategory
                ?? MedicationRelationshipEngine.ClassifyDoseCategory(m.Strength, m.Dose, m.DoseUnit);

            bool isBrandMention = m.Normalization.DisplayName != null &&
                                  !m.Normalization.DisplayName.Equals(m.Name, StringComparison.OrdinalIgnoreCase) &&
                                  m.Normalization.Status == "uncertain";

            string medCompleteness = hadRejectedField
                ? "partial_quarantined"
                : m.QualityFlags.Contains("INCOMPLETE_PRESCRIPTION")
                    ? "incomplete_source_or_complex"
                    : termUnresolved
                        ? "verified_terminology_unresolved"
                        : "complete_verified";

            medNodes.Add(new MedicationFactNodeDto(
                NodeId: nodeId,
                Mention: m.Name,
                NormalizedIngredient: m.Normalization.DisplayName,
                DocumentedBrand: isBrandMention ? m.Name : null,
                Section: section,
                AssertionClass: granularAssertion,
                TemporalStatus: ctx?.Temporality ?? (m.AssertionStatus == "historical" ? "past" : "current"),
                DoseCategory: doseCategory,
                Strength: m.Strength,
                Dose: m.Dose,
                DoseUnit: m.DoseUnit,
                Route: m.Route,
                Frequency: m.Frequency,
                Duration: m.Duration,
                Conditionality: condText,
                RelatedClinicalEvent: evtText,
                VerificationOutcome: verificationOutcome,
                NormalizationStatus: m.Normalization.Status,
                CompletenessStatus: medCompleteness,
                Evidence: m.Evidence,
                AdministrationComponents: components,
                Relationships: rels));
        }

        // Detect intra-document cross-section medication transitions / conflicts (e.g., Current Meds: Metformin -> Plan: Discontinue Metformin)
        var medGroups = medNodes
            .GroupBy(n => (n.NormalizedIngredient ?? n.Mention).Trim().ToLowerInvariant())
            .Where(g => g.Count() > 1);
        int crossSectionConflicts = 0;
        foreach (var grp in medGroups)
        {
            var distinctAssertions = grp.Select(x => x.AssertionClass).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinctAssertions.Count > 1)
            {
                crossSectionConflicts++;
                var ordered = grp.ToList();
                crossLinks.Add(new ClinicalRelationshipLinkDto(
                    RelationType: "INTRA_DOCUMENT_MEDICATION_TRANSITION_OR_CONFLICT",
                    SourceNodeId: ordered[0].NodeId,
                    TargetFieldOrNode: ordered[^1].NodeId,
                    Value: $"{ordered[0].Section}:{ordered[0].AssertionClass} -> {ordered[^1].Section}:{ordered[^1].AssertionClass}",
                    Evidence: ordered[^1].Evidence,
                    Status: "preserved_for_chronology_review"));
            }
        }

        // Build investigation fact nodes and classify any unresolved terminology abstentions.
        for (int idx = 0; idx < investigations.Count; idx++)
        {
            var inv = investigations[idx];
            string nodeId = $"inv-{idx}";
            var ctx = inv.Provenance?.ClinicalContext;
            string section = ctx?.Section ?? "OTHER";
            int sStart = ctx?.SourceStart
                         ?? (inv.Evidence.Start is int es && inv.Evidence.Quote.IndexOf(inv.Name, StringComparison.OrdinalIgnoreCase) is int rel && rel >= 0 ? es + rel : inv.Evidence.Start ?? 0);
            int sEnd = ctx?.SourceEnd ?? Math.Min(source.Length, sStart + Math.Max(1, inv.Name.Length));
            var (bLeft, bRight) = sEnd > sStart && sEnd <= source.Length
                ? LocalClinicalScope.Attributes(source, new LocalEntitySpan("INVESTIGATION", sStart, sEnd, inv.Name, null, "fact_graph"), allFactSpans)
                : (0, 0);
            string localClause = bRight > bLeft ? source[bLeft..bRight] : inv.Evidence.Quote;

            bool hadRejectedField = inv.QualityFlags.Contains("PARTIAL_FACT_QUARANTINED");
            string verificationOutcome = hadRejectedField
                ? "PartiallyVerified"
                : inv.AssertionStatus == "uncertain"
                    ? "RequiresClinicalVerification"
                    : "Verified";

            if (inv.Normalization.Status != "matched")
            {
                slotClassifications.Add(new("investigation", inv.Name, "terminology", SlotStates.ValidlyExtractedTerminologyUnresolved,
                    inv.Normalization.MappingNote ?? "Source investigation verified; standard LOINC code withheld."));
            }

            var (condText, _) = MedicationRelationshipEngine.ExtractConditionality(source, bLeft, bRight);
            var (valOnly, unitOnly, relDate) = MedicationRelationshipEngine.ParseInvestigationResultDetails(inv.ResultValue, inv.Timing, inv.Evidence.Quote);
            string intentClass = ctx?.GranularAssertionClass
                ?? MedicationRelationshipEngine.ClassifyGranularInvestigationStatus(inv.AssertionStatus, inv.Status, !string.IsNullOrWhiteSpace(inv.ResultValue), section, localClause);

            invNodes.Add(new InvestigationFactNodeDto(
                NodeId: nodeId,
                Name: inv.Name,
                Category: inv.ClinicalCategory ?? ClinicalResultValidator.ClassifyInvestigationCategory(inv.Name),
                Specimen: inv.Specimen,
                Method: inv.Method,
                IntentClass: intentClass,
                TemporalStatus: ctx?.Temporality ?? (inv.AssertionStatus == "historical" ? "past" : "future"),
                Conditionality: condText,
                ResultStatus: inv.Status ?? "preliminary",
                ResultValue: valOnly,
                ResultUnit: ctx?.ResultUnit ?? unitOnly,
                RelevantDate: ctx?.RelevantDate ?? relDate,
                VerificationOutcome: verificationOutcome,
                NormalizationStatus: inv.Normalization.Status,
                Evidence: inv.Evidence));
        }

        foreach (var q in quarantinedFacts.Where(q => q.Disposition == "entity_rejected_ungrounded"))
        {
            slotClassifications.Add(new(q.EntityType, $"{q.EntityType}[{q.CandidateIndex}]", q.Field, SlotStates.ExtractedButRejected, q.Reason));
        }

        int confirmedOmissions = Math.Max(
            completenessFindings.Count,
            disagreements.Count(d => d.DisagreementType == "confirmed_omission"));

        string overallCompleteness = inputTruncated
            ? "incomplete_input_truncated"
            : confirmedOmissions > 0
                ? "incomplete_omission_suspected"
                : quarantinedFacts.Count > 0
                    ? "partial_facts_quarantined"
                    : slotClassifications.Any(s => s.Classification == SlotStates.ExtractedButAmbiguous)
                        ? "complete_mentions_complex_regimen_requires_verification"
                        : slotClassifications.Any(s => s.Classification == SlotStates.ValidlyExtractedTerminologyUnresolved)
                            ? "complete_facts_with_terminology_abstentions"
                            : "complete_verified";

        var report = new ClinicalCompletenessReportDto(
            CompletenessStatus: overallCompleteness,
            DocumentComplexityClass: complexity,
            InputTruncated: inputTruncated,
            SectionsDetectedCount: sections.Count,
            SectionsWithEntitiesCount: sectionsWithEntities.Count,
            SectionsProcessed: sectionCodes,
            SecondaryMedicationCandidatesCount: secondaryMeds.Count,
            SecondaryInvestigationCandidatesCount: secondaryInvs.Count,
            ConfirmedOmissionsCount: confirmedOmissions,
            CrossSectionConflictsCount: crossSectionConflicts,
            SecondaryDisagreements: disagreements,
            SlotClassifications: slotClassifications);

        var graph = new ClinicalFactGraphDto(
            GraphVersion: FactGraphVersion,
            MedicationFacts: medNodes,
            InvestigationFacts: invNodes,
            CrossEntityLinks: crossLinks);

        return (report, graph);
    }
}
