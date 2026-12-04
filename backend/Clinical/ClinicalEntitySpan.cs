namespace Apollo.Backend.Clinical;

public sealed record LocalEntitySpan(string Category, int Start, int End, string Text,
    double? NerScore, string DetectionSource, string CatalogMatch = "unresolved");
