// Deterministic rule-based clinical assertion, temporality, and action classifier
// for extracted medication and investigation spans within their local sentence/clause scope.
using System.Text.RegularExpressions;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Represents the resolved clinical assertion status, legacy status bucket, temporality,
/// and ordering action (such as start, stop, hold, or continue) for a single entity mention.
/// </summary>
public sealed record LocalAssertion(string Assertion, string LegacyStatus, string Temporality, string Action);

/// <summary>Explicit cues precede section defaults. Numeric/narrative result detection is entity-local, never an appointment time, and "prior to &lt;future event&gt;" is never misclassified as historical.</summary>
public static class ClinicalAssertionClassifier
{
    /// <summary>
    /// Classifies an entity mention's assertion status, temporality, and action using local scope cues
    /// and document section context, prioritizing explicit negation/uncertainty/order verbs over section defaults.
    /// </summary>
    public static LocalAssertion Classify(string source, LocalEntitySpan entity, IReadOnlyList<LocalEntitySpan> entities, IReadOnlyList<ClinicalSection> sections)
    {
        string scope = LocalClinicalScope.AssertionScope(source, entity, entities);
        string section = new ContextEngine().DetermineSection(entity.Start, sections);
        bool H(string p) => LocalClinicalScope.Has(scope, p);
        bool medication = entity.Category == "MEDICATION";
        LocalAssertion A(string assertion, string legacy, string temporal = "current", string action = "none") => new(assertion, legacy, temporal, action);

        // 1. High-priority cross-category overrides: family history, uncertainty, and false-negation idioms.
        if (section == "FAMILY_HISTORY" || H(@"\b(?:mother|father|sister|brother|family member)\b"))
            return A("other_experiencer", "uncertain", "unspecified");
        if (H(@"\b(?:unclear|uncertain|unknown whether|possibly|may have|cannot confirm)\b|\b(?:may|might|could)\s+(?:start|receive|take|use|require)\b"))
            return A("uncertain", "uncertain", "unspecified");
        if (H(@"\b(?:not only|no change|without delay)\b"))
            scope = Regex.Replace(scope, @"\b(?:not only|no change|without delay)\b", "", RegexOptions.IgnoreCase);

        // Split around the entity mention to evaluate pre-mention and post-mention negation patterns separately.
        int mention = scope.IndexOf(entity.Text, StringComparison.OrdinalIgnoreCase);
        string preceding = mention < 0 ? scope : scope[..mention];
        string following = mention < 0 ? "" : scope[(mention + entity.Text.Length)..];

        bool negated = LocalClinicalScope.Has(preceding, @"\b(?:no|not|never|denies|denied|avoid|without)\s+(?:(?:further|additional|other|more|taking|receiving|prescribed|started|start|repeat|order|known|documented|drug|allergy|allergies|allergic|plan|plans|to|a|an|the|on|use|of|currently|any)\s+){0,6}[ :\-]*$") ||
            LocalClinicalScope.Has(following, @"^\s*(?:(?:was|is|has|were|are|therapy|treatment|course)\s+){0,2}(?:not\s+(?:started|prescribed|taking|required|indicated|ordered|planned|performed)|(?:allergy|use)\s+(?:is\s+)?(?:denied|ruled out))\b") ||
            LocalClinicalScope.Has(following, @"\b(?:not|never)\s+(?:(?:to\s+be|be|being)\s+)?(?:prescribed|started|taking|administered|receiving|given|required|ordered|indicated|planned|performed)\b") || H(@"\bno longer taking\b");
        if (negated) return A("negated", "negated", "unspecified");

        // 2. Medication-specific therapeutic drug monitoring, allergy, education, and conditional cues.
        if (medication && H(@"\b(?:serum|plasma|blood|urine)\b.*\b(?:level|concentration|assay)\b"))
            return A("monitoring", "uncertain", "unspecified");
        if (medication && (section == "ALLERGIES" || H(@"\b(?:allerg\w*|hypersensitiv\w*)\b")))
            return A("allergy", "allergy", "unspecified", "allergy");
        if (section == "EDUCATION" || H(@"\b(?:educational|patient education|example|counsell?ing)\b"))
            return A("educational", "uncertain", "hypothetical");
        if (H(@"\b(?:if|unless|when(?!\s+(?:required|needed)\b)|depending on|in case of|consider|hypothetical|differential (?:diagnosis|treatment|options))\b"))
            return A("conditional", "conditional", "conditional");

        // Distinguish past "prior CT / prior therapy / prior to admission" from future prerequisite "prior to Cycle 1 / prior to initiating / before treatment initiation".
        bool old = section is "PAST_MEDICAL_HISTORY" or "MEDICATION_HISTORY" or "INVESTIGATION_HISTORY" ||
            H(@"\b(?:previously|prior(?!\s+to\b)|prior\s+to\s+(?:admission|hospitali[sz]ation|arrival|presentation)\b|last year|last month|years? ago|months? ago|two weeks ago|weeks? ago|days? ago|history of|(?:finished|finishing|completed)\s+in\s+(?:[A-Za-z]+\s+)?\d{4}|surveillance\s+after|after\s+adjuvant)\b");

        // 3. Medication lifecycle classification: completed courses, holds, stops, plans, and active orders.
        if (medication)
        {
            if (H(@"\b(?:completed|finished|finishing)\b[^.;\n]*\b(?:course|treatment|therapy|adjuvant|cycles?|in\s+[A-Za-z]+\s+\d{4})\b|\b(?:course|treatment|therapy|adjuvant)\b[^.;\n]*\b(?:completed|finished|finishing)\b|\bsuccessfully treated\b"))
                return A("completed_course", "historical", "past");
            if (MedicationRelationshipEngine.IsPreProcedureHoldRestarting(scope))
                return A("current_restarting_post_hold", "current_medication", "current", "continue");
            if (old) return A("historical", "historical", "past");
            if (H(@"\b(?:withheld|withhold|hold|held)\b")) return A("held", "held", "current", "hold");
            if (section == "DISCONTINUED_MEDICATIONS" || LocalClinicalScope.Has(Regex.Replace(scope, @"\bthen\s+(?:stop|cease|discontinue)\b", "", RegexOptions.IgnoreCase), @"\b(?:discontinu\w*|stop(?:ped)?|ceased)\b"))
                return A("discontinued", "discontinued", "past", "stop");
            if (H(@"\b(?:planned|planning|will start)\b") || section == "FOLLOW_UP_PLAN") return A("planned", "conditional", "future");
            if (H(@"\b(?:current\s+(?:home\s+)?med(?:ication)?s?|home\s+med(?:ication)?s?)\b"))
                return A("current", "current_medication", "current", "none");
            if (H(@"\b(?:continu(?:e|es|ed|ing))\b")) return A("continued", "current_medication", "current", "continue");
            if (section == "HOSPITAL_COURSE" && !H(@"\b(?:discharge\s+on|continue\s+at\s+home)\b"))
                return A("administered_inpatient", "historical", "past");
            if (H(@"\b(?:start(?:ed)?|initiat\w*|prescrib\w*|add(?:ed)?|give|administer|increase|decrease)\b"))
                return A("new", "new_order", "current", H(@"\bincrease\b") ? "increase" : H(@"\bdecrease\b") ? "decrease" : "start");
            if (H(@"\b(?:received|administered|was given|managed with)\b")) return A("historical", "historical", "past");
            if (entity.CatalogMatch == "unresolved" && !H(@"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|IU|units?)\b") && !H(@"\b(?:takes|taking|on)\b"))
                return A("uncertain", "uncertain", "unspecified");
            if (section is "MEDICATIONS" or "CHEMOTHERAPY" or "CURRENT_TREATMENT" || H(@"\b(?:takes|taking|on)\b") ||
                H(@"\b\d+(?:\.\d+)?\s*(?:mg|mcg|g|mL|units?)\b")) return A("current", "current_medication");
            return A("uncertain", "uncertain", "unspecified");
        }

        // Investigation classification: explicit order/schedule cues precede historical cues when "prior to <event>" is used.
        var range = LocalClinicalScope.Attributes(source, entity, entities);
        string after = source[entity.End..range.End];
        bool hasOrderVerb = H(@"\b(?:order(?:ed)?|obtain|check|send|advise(?:d)?|repeat|measure)\b");
        bool hasFuturePreTreatmentCue = H(@"\b(?:prior\s+to|before)\s+(?:cycle|treatment|initiat\w*|starting|chemo\w*|dose|surgery|procedure|discharge)\b");

        if (old && !hasOrderVerb && !hasFuturePreTreatmentCue)
        {
            if (FoundryClinicalSupport.HasResult(source, entity, entities))
                return A("result_documented", "historical", "past");
            return A("historical", "historical", "past");
        }

        bool result = FoundryClinicalSupport.HasResult(source, entity, entities);
        if (result && !hasOrderVerb && !H(@"\b(?:report|attend)\b"))
            return A("result_documented", "historical", "past");
        if (H(@"\b(?:performed|done|collected|completed|underwent)\b") || section == "INVESTIGATIONS_PERFORMED")
            return A("completed", "historical", "past");
        if (H(@"\b(?:report|attend|appointment|scheduled|booked|return)\b") ||
            section == "FOLLOW_UP_PLAN" && H(@"\b\d{1,2}/\d{1,2}/\d{4}\b"))
            return A("scheduled", "new_order", "future");
        if (hasOrderVerb || hasFuturePreTreatmentCue)
            return A("newly_ordered", "new_order", "future");
        if (H(@"\b(?:plan(?:ned)?|next week|next month|tomorrow)\b") || section is "FOLLOW_UP_PLAN" or "INVESTIGATIONS_PLANNED" or "ASSESSMENT_PLAN")
            return A("planned", "new_order", "future");
        if (section == "HOSPITAL_COURSE")
            return A("historical", "historical", "past");
        return A("uncertain", "uncertain", "unspecified");
    }
}
