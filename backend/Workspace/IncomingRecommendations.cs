// ============================================================================
// IncomingRecommendations.cs — Read-Only Incoming Queue Contracts & Formatting
//
// Defines the shared DTOs, interface (IIncomingRecommendationsSource), and safe
// preview/masking helpers for the Multiple Notes live incoming recommendations
// queue. Strictly read-only: never invokes Microsoft Foundry, never writes to
// EHIS/Wards, never exposes raw unmasked UHIDs in queue responses, and truncates
// clinical message previews so full notes are retrieved only on explicit Open.
// ============================================================================
using System.Text.Json;
using System.Text.RegularExpressions;
using Apollo.Backend.Clinical;

namespace Apollo.Backend.Workspace;

public sealed record IncomingRecommendationQuery(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    string? Search,
    int Page,
    int PageSize,
    int Offset = 0,
    int? WindowHours = null);

public sealed record IncomingRecommendationIdentity(
    string SourceSystem,
    string OpNumber,
    string OpNoteId);

public sealed record IncomingRecommendationItem(
    IncomingRecommendationIdentity Identity,
    string MaskedUhid,
    string OpNumber,
    string? EncounterId,
    string NotePreview,
    DateTimeOffset ReceivedAtUtc);

public sealed record IncomingRecommendationsPage(
    IReadOnlyList<IncomingRecommendationItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    DateTimeOffset RetrievedAtUtc,
    string SourceSystem,
    string DatabaseStatus,
    int Limit = 25,
    int Offset = 0,
    int? WindowHours = null);

public sealed record WorkspaceSourceHealth(
    string Status,
    string SourceKind,
    bool QueueConfigured,
    DateTimeOffset CheckedAtUtc,
    string Detail);

public interface IIncomingRecommendationsSource
{
    Task<IncomingRecommendationsPage> ListIncoming(Guid subject, IncomingRecommendationQuery query, CancellationToken ct);
    Task<WorkspaceSourceHealth> CheckSourceHealth(CancellationToken ct);
}

public static partial class IncomingRecommendationFormatting
{
    public const int DefaultPreviewMaxChars = 180;
    public const string MaskedUhidValue = "••••••••";
    public const string UnavailableIndicator = "Unavailable";

    public static ClinicalExtractionException QueueNotConfigured() => new(
        "INCOMING_QUEUE_NOT_CONFIGURED",
        503,
        "The approved incoming-recommendations query is not configured.");

    public static ClinicalExtractionException DatabaseUnavailable() => new(
        "DATABASE_UNAVAILABLE",
        503,
        "Unable to retrieve recommendations. Please refresh or contact support.");

    // Applies Apollo's patient masking policy consistently with Single Note mode.
    public static string MaskUhid(string? uhid) =>
        string.IsNullOrWhiteSpace(uhid) ? UnavailableIndicator : MaskedUhidValue;

    // Escapes PostgreSQL LIKE/ILIKE wildcards for safe parameterized search predicates.
    public static string EscapeLikePattern(string term) =>
        "%" + term.Replace("\\", "\\\\", StringComparison.Ordinal)
                  .Replace("%", "\\%", StringComparison.Ordinal)
                  .Replace("_", "\\_", StringComparison.Ordinal) + "%";

    // Produces a compact, safe single-line preview of the recommendation without sending
    // full clinical text in queue list responses. Handles both plain text and JSONB envelopes.
    public static string BuildPreview(string? raw, bool isJsonb, int maxChars = DefaultPreviewMaxChars)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";

        string extracted;
        try
        {
            extracted = EhisRecommendationSource.ExtractRecommendations(raw, isJsonb);
        }
        catch (ClinicalExtractionException)
        {
            // A long JSONB message truncated server-side by the list procedure may no longer be
            // complete JSON; safely extract the string prefix of a known text key if present.
            extracted = TryExtractTruncatedJsonPreview(raw) ?? "";
        }

        string normalized = WhitespaceRegex().Replace(extracted.Trim(), " ");
        if (string.IsNullOrEmpty(normalized)) return "";
        if (normalized.Length <= maxChars) return normalized;
        return normalized[..Math.Max(1, maxChars - 1)].TrimEnd() + "…";
    }

    private static string? TryExtractTruncatedJsonPreview(string raw)
    {
        var match = JsonPreviewFieldRegex().Match(raw);
        if (!match.Success) return null;
        string captured = match.Groups["val"].Value;
        // Decode JSON escape sequences safely without throwing on incomplete trailing escapes.
        try
        {
            string safe = captured.EndsWith('\\') ? captured[..^1] : captured;
            return JsonSerializer.Deserialize<string>("\"" + safe + "\"");
        }
        catch (JsonException)
        {
            return captured.Replace("\\n", " ", StringComparison.Ordinal)
                           .Replace("\\r", " ", StringComparison.Ordinal)
                           .Replace("\\t", " ", StringComparison.Ordinal)
                           .Replace("\\\"", "\"", StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"""(?:recommendations|notes|note|text|message)""\s*:\s*""(?<val>(?:\\.|[^""\\])*)", RegexOptions.CultureInvariant)]
    private static partial Regex JsonPreviewFieldRegex();
}
