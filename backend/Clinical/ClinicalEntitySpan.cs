// Defines the lightweight character-offset entity span model shared across local NER,
// scope analysis, assertion classification, and posology binding stages.
namespace Apollo.Backend.Clinical;

/// <summary>
/// Represents a single detected clinical entity span (medication or investigation) in source text,
/// along with its detection provenance, optional NER confidence score, and catalog match state.
/// </summary>
public sealed record LocalEntitySpan(string Category, int Start, int End, string Text,
    double? NerScore, string DetectionSource, string CatalogMatch = "unresolved");
