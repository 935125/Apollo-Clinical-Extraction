// Extracts an immutable field snapshot and evidence span for a single medication or investigation
// entity so clinician review audit rows preserve the exact pre-review extraction state.
using Apollo.Backend.Models;
namespace Apollo.Backend.Storage;
// Helper for capturing original entity attributes prior to storing a clinician review decision.
public static class EntityReviewSnapshot
{
    // Builds a normalized key-value snapshot and retrieves the source evidence DTO for the specified entity index.
    public static (Dictionary<string, object?> Snapshot, EvidenceDto Evidence) BuildEntitySnapshot(
        ClinicalExtractionResponse extraction,
        string entityType,
        int entityIndex)
    {
        if (entityType.Equals("MEDICATION", StringComparison.OrdinalIgnoreCase))
        {
            if (entityIndex < 0 || entityIndex >= extraction.Medications.Count)
                throw new ArgumentOutOfRangeException(nameof(entityIndex), $"Medication index {entityIndex} is out of bounds.");
            // Capture clinically relevant medication attributes plus resolved RxNorm/semantic normalization state.
            var m = extraction.Medications[entityIndex];
            return (new Dictionary<string, object?>
            {
                ["name"] = m.Name,
                ["strength"] = m.Strength,
                ["dose"] = m.Dose,
                ["doseUnit"] = m.DoseUnit,
                ["formulation"] = m.Formulation,
                ["route"] = m.Route,
                ["frequency"] = m.Frequency,
                ["duration"] = m.Duration,
                ["instructions"] = m.Instructions,
                ["action"] = m.Action,
                ["assertionStatus"] = m.AssertionStatus,
                ["rxNormCode"] = m.Normalization.MatchedCode ?? m.Normalization.CandidateCode,
                ["semanticStatus"] = m.Normalization.SemanticStatus,
                ["origin"] = m.Origin
            }, m.Evidence);
        }

        if (entityType.Equals("INVESTIGATION", StringComparison.OrdinalIgnoreCase))
        {
            if (entityIndex < 0 || entityIndex >= extraction.Investigations.Count)
                throw new ArgumentOutOfRangeException(nameof(entityIndex), $"Investigation index {entityIndex} is out of bounds.");
            // Capture investigation attributes plus LOINC normalization, category, and extracted result value.
            var inv = extraction.Investigations[entityIndex];
            return (new Dictionary<string, object?>
            {
                ["name"] = inv.Name,
                ["timing"] = inv.Timing,
                ["specimen"] = inv.Specimen,
                ["method"] = inv.Method,
                ["assertionStatus"] = inv.AssertionStatus,
                ["loincCode"] = inv.Normalization.MatchedCode ?? inv.Normalization.CandidateCode,
                ["semanticStatus"] = inv.Normalization.SemanticStatus,
                ["clinicalCategory"] = inv.ClinicalCategory,
                ["resultValue"] = inv.ResultValue,
                ["origin"] = inv.Origin
            }, inv.Evidence);
        }

        throw new ArgumentException($"Unsupported entityType '{entityType}'. Expected MEDICATION or INVESTIGATION.");
    }

}
