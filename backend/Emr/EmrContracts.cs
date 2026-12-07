// Immutable DTOs, event contracts, domain exceptions, and SHA-256 text hashing helper shared across
// the Doctor EMR endpoints, PostgreSQL store, queue projections, and outbox/messaging pipeline.
using System.Security.Cryptography;
using System.Text;

namespace Apollo.Backend.Emr;

// Authenticated clinician profile returned to the UI and embedded in session claims.
public sealed record DoctorProfile(Guid Id, string Login, string DisplayName, string Role);
// Credentials submitted to /api/v1/emr/auth/login.
public sealed record LoginRequest(string? Login, string? Password);
// Payload for creating/updating a draft clinical note or submitting a signed-note correction with optimistic locking.
public sealed record DraftRequest(string? Text, int ExpectedVersion = 0);
// Payload for signing a draft note; ExpectedVersion prevents signing stale text.
public sealed record SignRequest(int ExpectedVersion);
// Assigned encounter summary paired with its latest clinical note and extraction status.
public sealed record EncounterDto(Guid Id, string Reference, string PatientReference, DateTimeOffset EncounterDate,
    string Context, Guid? NoteId, int? Version, string? NoteStatus, string? ExtractionStatus, Guid? ExtractionId);
// Full clinician-facing view of a clinical note, its version/signing state, and linked extraction outcome.
public sealed record NoteDto(Guid Id, Guid EncounterId, string PatientReference, string EncounterReference,
    DateTimeOffset EncounterDate, string Context, string Text, int Version, string Status,
    DateTimeOffset UpdatedAt, DateTimeOffset? SignedAt, string? ExtractionStatus, Guid? ExtractionId, string? Error);
// Single event-level row returned in the /api/v1/queue list projection (one row per outbox submission event).
public sealed record QueueItemDto(
    Guid NoteId,
    int NoteVersion,
    string PatientReference,
    string EncounterReference,
    DateTimeOffset EncounterDate,
    DateTimeOffset ReceivedAt,
    string SourcePreview,
    int WordCount,
    string NoteStatus,
    string QueueState,
    bool VerificationRecommended,
    string? RawProcessingStatus,
    Guid? ExtractionId,
    string? Provider,
    string? Model,
    bool FallbackTriggered,
    int? WarningCount,
    int? ErrorCount,
    string? Error,
    Guid PatientId = default,
    Guid EncounterId = default,
    Guid? EventId = null,
    int PatientNoteCount = 1);
// Paginated response envelope for /api/v1/queue including server clock and configured primary extraction provider.
public sealed record QueueListResponse(
    IReadOnlyList<QueueItemDto> Items,
    int Total,
    DateTimeOffset ServerTimeUtc,
    string RequestedPrimaryProvider);
// Compact note/version selector item scoped strictly to a single patient within the detail view.
public sealed record PatientNoteOptionDto(
    Guid NoteId,
    Guid EncounterId,
    string EncounterReference,
    int NoteVersion,
    DateTimeOffset ReceivedAt,
    string NoteStatus,
    string QueueState,
    Guid? ExtractionId);
// Metadata and exact source text header loaded from EMR tables before hydrating the linked extraction payload.
public sealed record QueueEntryHeaderDto(
    Guid NoteId,
    Guid EncounterId,
    int NoteVersion,
    string PatientReference,
    string EncounterReference,
    DateTimeOffset EncounterDate,
    string Context,
    string NoteStatus,
    string SourceText,
    string? SourceHash,
    DateTimeOffset? SignedAt,
    DateTimeOffset UpdatedAt,
    string QueueState,
    bool VerificationRecommended,
    string? RawProcessingStatus,
    Guid? ExtractionId,
    string? Error,
    Guid PatientId = default,
    Guid? EventId = null);
// Combined patient-scoped queue detail response containing the source note, persisted extraction, and sibling patient notes.
public sealed record QueueEntryDetailDto(
    Guid NoteId,
    Guid EncounterId,
    int NoteVersion,
    string PatientReference,
    string EncounterReference,
    DateTimeOffset EncounterDate,
    string Context,
    string NoteStatus,
    string SourceText,
    string? SourceHash,
    DateTimeOffset? SignedAt,
    DateTimeOffset UpdatedAt,
    string QueueState,
    bool VerificationRecommended,
    string? RawProcessingStatus,
    string? Error,
    Apollo.Backend.Models.ClinicalExtractionResponse? Extraction,
    Guid PatientId = default,
    Guid? EventId = null,
    Guid? ExtractionId = null,
    IReadOnlyList<PatientNoteOptionDto>? PatientNotes = null);
// Outbox and message-broker event contract emitted atomically when a doctor signs a clinical note version.
public sealed record ClinicalNoteSigned(Guid EventId, string EventType, int SchemaVersion, Guid NoteId,
    int NoteVersion, Guid CorrelationId, DateTimeOffset OccurredAtUtc)
{
    // Validates structural invariants before the consumer acquires a DB lock or attempts extraction.
    public bool IsValid => EventId != Guid.Empty && NoteId != Guid.Empty && CorrelationId != Guid.Empty &&
        EventType == "ClinicalNoteSigned" && SchemaVersion == 1 && NoteVersion > 0 && OccurredAtUtc != default;
}
// Lease-claimed outbox event awaiting publication to the configured message broker.
public sealed record OutboxClaim(ClinicalNoteSigned Event, Guid LeaseId, int AttemptCount);
// Immutable signed note snapshot and synthetic-patient provenance loaded by EmrConsumer from PostgreSQL.
public sealed record SignedSource(
    string Text,
    string Hash,
    Guid EncounterId,
    Guid PatientId = default,
    string? PatientReference = null,
    bool PatientSynthetic = false);
// Thrown on optimistic version conflicts or invalid draft/signed state transitions (mapped to HTTP 409).
public sealed class EmrConflictException : Exception;
// Thrown when an encounter or note does not exist or is not assigned to the requesting doctor (mapped to HTTP 404).
public sealed class EmrNotFoundException : Exception;
// Thrown when an extraction result violates event source-text or correlation invariants (permanent dead-letter failure).
public sealed class InvalidEmrEventException : Exception;
// Deterministic SHA-256 hex hashing over raw UTF-8 note text for tamper detection between signing and extraction.
public static class EmrHash
{
    // Computes uppercase hex SHA-256 of the exact clinical note text without whitespace normalization.
    public static string Text(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
