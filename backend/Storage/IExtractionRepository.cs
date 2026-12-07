// Persistence abstraction for clinical extraction runs, pgvector semantic search, OOV terminology
// quarantine queues, clinician entity review audit logs, and immutable export snapshots.
using Apollo.Backend.Models;

namespace Apollo.Backend.Storage;

// Contract implemented by durable extraction repositories (PostgreSQL production store and test doubles).
public interface IExtractionRepository
{
    // Persists an extraction run, its child entities, and any OOV quarantine items in a single atomic transaction.
    Task SaveExtractionAsync(string runId, ClinicalExtractionResponse response, CancellationToken ct = default, IReadOnlyList<QuarantineItemDto>? quarantineItems = null);
    // Loads a persisted extraction run along with its medications, investigations, and entity review audit history.
    Task<ClinicalExtractionResponse?> GetExtractionAsync(string extractionId, CancellationToken ct = default);
    // Returns the persisted extraction together with its immutable export JSON snapshot and any legacy limitations.
    async Task<PersistedExportData?> GetPersistedExportAsync(string extractionId, CancellationToken ct = default)
    {
        var saved = await GetExtractionAsync(extractionId, ct);
        return saved is null ? null : new(saved, System.Text.Json.JsonSerializer.SerializeToElement(saved, System.Text.Json.JsonSerializerOptions.Web), []);
    }
    // Lists the most recent extraction runs ordered by extraction timestamp descending.
    Task<IReadOnlyList<ClinicalExtractionResponse>> ListExtractionsAsync(int limit = 50, CancellationToken ct = default);
    // Runs cosine-similarity vector search over stored note embeddings and returns matches above minSimilarity.
    Task<IReadOnlyList<SemanticSearchResultDto>> SearchBySemanticSimilarityAsync(string query, int limit = 10, double minSimilarity = 0.05, CancellationToken ct = default);
    // Inserts an out-of-vocabulary clinical mention into the quarantine review queue.
    Task<QuarantineItemDto> AddQuarantineItemAsync(QuarantineItemDto item, CancellationToken ct = default);
    // Lists quarantine items optionally filtered by review status (pending, approved, rejected).
    Task<IReadOnlyList<QuarantineItemDto>> ListQuarantineItemsAsync(string? status = null, int limit = 100, CancellationToken ct = default);
    // Applies a reviewer's terminology mapping or rejection decision to a quarantined item.
    Task<QuarantineItemDto?> ResolveQuarantineItemAsync(string quarantineId, QuarantineResolutionRequest resolution, CancellationToken ct = default);
    // Appends a versioned clinician review decision for a single extracted entity with optimistic concurrency checking.
    Task<EntityReviewRecordDto> AddEntityReviewAsync(string extractionId, EntityReviewSubmissionRequest request, string reviewerIdentity, string authMode, CancellationToken ct = default);
    // Returns the chronological entity review audit trail for the given extraction run.
    Task<IReadOnlyList<EntityReviewRecordDto>> ListEntityReviewsAsync(string extractionId, CancellationToken ct = default);
    // Performs a lightweight storage connectivity check.
    Task<bool> HealthCheckAsync(CancellationToken ct = default);
    // Verifies required database schema columns exist; fails closed if migrations are missing.
    Task VerifySchemaCompatibilityAsync(CancellationToken ct = default) => Task.CompletedTask;
}

// Thrown when an entity review submission's ExpectedVersion does not match the current latest audit version.
public sealed class ReviewConflictException : Exception;

// Carries a loaded extraction response, its raw persisted JSON payload, and any export fidelity limitations.
public sealed record PersistedExportData(ClinicalExtractionResponse Extraction, System.Text.Json.JsonElement PersistedData, IReadOnlyList<string> Limitations);
