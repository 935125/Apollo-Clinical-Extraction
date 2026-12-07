// ============================================================================
// ClinicalExportEndpoint.cs — Authorized Clinical Export Download & Audit Trail
//
// Serves GET /api/v1/emr/clinical-workspace/export (and legacy save-json downloads)
// in compact JSON, audit JSON, FHIR R4, or CSV formats. Enforces role authorization,
// no-store headers, concurrency throttling, pre- and post-render source reauthorization
// (to catch revocations or concurrent edits), partial-verification policy checks,
// and durable PostgreSQL export auditing (SqlClinicalExportAudit).
// ============================================================================
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Claims;
using Apollo.Backend.Emr;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Npgsql;

namespace Apollo.Backend.Exports;

// Audit DTO and PostgreSQL writer recording every completed clinical export download.
public sealed record ExportAuditRecord(Guid ExportId, Guid ExtractionId, Guid SubjectId, string Format,
    DateTimeOffset ExportedAt, string SourceHash, string VerificationStatus, int ByteCount, string PayloadSha256);
public interface IClinicalExportAudit { Task Record(ExportAuditRecord record, CancellationToken ct); }
public sealed class SqlClinicalExportAudit(string connectionString) : IClinicalExportAudit
{
    public async Task Record(ExportAuditRecord record, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            INSERT INTO clinical_export_audit(export_id,extraction_id,subject_id,format,exported_at,source_hash,verification_status,byte_count,payload_sha256)
            VALUES(@export,@extraction,@subject,@format,@at,@hash,@verification,@bytes,@payload)
            """,connection);
        command.Parameters.AddWithValue("export",record.ExportId); command.Parameters.AddWithValue("extraction",record.ExtractionId);
        command.Parameters.AddWithValue("subject",record.SubjectId); command.Parameters.AddWithValue("format",record.Format);
        command.Parameters.AddWithValue("at",record.ExportedAt); command.Parameters.AddWithValue("hash",record.SourceHash);
        command.Parameters.AddWithValue("verification",record.VerificationStatus); command.Parameters.AddWithValue("bytes",record.ByteCount);
        command.Parameters.AddWithValue("payload",record.PayloadSha256); await command.ExecuteNonQueryAsync(ct);
    }
}
// Handles authorization, source binding checks, projection, formatting, and audit logging for exports.
public static class ClinicalExportEndpoint
{
    // Caps concurrent export serializations to protect backend memory and CPU under load.
    private static readonly SemaphoreSlim Capacity = new(4,4);
    // Checks export feature flag and allowed clinical/admin roles.
    public static bool RoleAllowed(ClaimsPrincipal user, IConfiguration configuration) => configuration.GetValue("ClinicalWorkspace:Export:Enabled",true)
        && (user.IsInRole("Doctor") || user.IsInRole("ClinicalReviewer") || user.IsInRole("Administrator"));
    // Determines whether partially verified extractions may be downloaded (policy flag or demo synthetic fixture).
    public static bool PartialAllowed(IConfiguration configuration, RecommendationSnapshot note, IHostEnvironment environment) =>
        configuration.GetValue("ClinicalWorkspace:Export:AllowPartiallyVerified", false)
        || (Apollo.Backend.Security.ClinicalApiSecurity.IsDemo(configuration, environment)
            && configuration.GetValue("ClinicalWorkspace:Export:AllowVerifiedSyntheticPartialDownloads", false)
            && note.VerifiedSyntheticDatasetId == SyntheticWorkspaceManifest.DatasetId
            && SyntheticWorkspaceManifest.Matches(note));
    // Verifies that a persisted extraction is strictly bound to the currently authorized source note.
    public static bool Bound(ClinicalExtractionResponse extraction, RecommendationSnapshot note) => extraction.Saved
        && Guid.TryParse(extraction.ExtractionId,out _)
        && extraction.ModelMetadata.SourceIdentity == note.Identity()
        && (extraction.NoteText is null || extraction.NoteText == note.Recommendations);
    public static void MapExport(this RouteGroupBuilder api)
    {
        api.MapGet("/export", Download);
    }

    // Core export handler: validates format/role/source, builds the canonical projection, renders the
    // requested format within configured size limits, re-verifies source access, logs audit, and streams bytes.
    public static async Task<IResult> Download(Guid extractionId,string format,string uhid,string opNumber,string opNoteId,string sourceHash,string sourceVersion,
            HttpContext http,IRecommendationSource source,IExtractionRepository repository,IClinicalExportAudit audit,IConfiguration configuration,TimeProvider clock,CancellationToken ct,
            DateTimeOffset? auditExportedAt = null, string? auditSha256 = null)
    {
        http.Response.Headers.CacheControl="no-store, private"; http.Response.Headers.Pragma="no-cache";
        http.Response.Headers["X-Content-Type-Options"]="nosniff";
        if (format is not ("json" or "compact-json" or "audit-json" or "fhir" or "csv")) return Results.BadRequest(new { code="EXPORT_FORMAT_INVALID",detail="Choose JSON, Audit JSON, FHIR or CSV." });
        bool referenced = auditExportedAt.HasValue || auditSha256 is not null;
        if (referenced && (format != "audit-json" || !auditExportedAt.HasValue || auditSha256 is not { Length: 64 }
            || !auditSha256.All(Uri.IsHexDigit) || auditExportedAt.Value > clock.GetUtcNow().AddMinutes(1)))
            return Results.BadRequest(new { code="AUDIT_REFERENCE_INVALID", detail="Supply the compact export timestamp and SHA-256 together when resolving its full audit artifact." });
        if (!RoleAllowed(http.User,configuration)) return Results.Problem(statusCode:403,title:"Export is not authorized");
        if (new[] { uhid,opNumber,opNoteId,sourceHash,sourceVersion }.Any(s=>string.IsNullOrWhiteSpace(s) || s.Length>256)) return Results.BadRequest();
        var subject = EmrAuth.Doctor(http.User);
        var note = await source.Load(subject,uhid,opNumber,opNoteId,ct);
        if (note is null) return Results.NotFound();
        if (note.SourceHash != sourceHash || note.SourceVersion != sourceVersion)
            return Results.Conflict(new { code="SOURCE_CHANGED",detail="Recommendations have changed. Select the OP record again." });
        // Authorized source first, then compare every persisted binding. Historical workflow IDs may differ.
        if (!await Capacity.WaitAsync(0,ct)) { http.Response.Headers.RetryAfter="2"; return Results.StatusCode(429); }
        try
        {
            var saved = await repository.GetPersistedExportAsync(extractionId.ToString("D"),ct);
            if (saved is null || !Guid.TryParse(saved.Extraction.ExtractionId,out var persistedId) || persistedId != extractionId || !Bound(saved.Extraction,note)) return Results.NotFound();
            if (note.Recommendations.Length > configuration.GetValue("ClinicalWorkspace:Export:MaxSourceCharacters",2_000_000))
                return Results.Problem(statusCode:413,title:"Source exceeds the configured export size limit");
            var projection = ClinicalExportProjection.Build(saved,note.Recommendations,auditExportedAt?.ToUniversalTime() ?? clock.GetUtcNow());
            if (projection.Extraction.VerificationStatus == "partially_verified" && !PartialAllowed(configuration, note, http.RequestServices.GetRequiredService<IHostEnvironment>()))
                return Results.Problem(statusCode:409,title:"Clinical review required",detail:"Policy does not allow exporting this partially verified extraction.",extensions:new Dictionary<string,object?> { ["code"]="PARTIAL_EXPORT_NOT_APPROVED" });
            ExportFile file;
            try { file = ClinicalExportFormats.Render(projection,format,configuration.GetValue("ClinicalWorkspace:Export:MaxFileBytes",32*1024*1024)); }
            catch (ExportSizeLimitException) { return Results.Problem(statusCode:413,title:"Export exceeds the configured file size limit"); }
            // Preserve the published SHA-256 definition: exact UTF-8 full-audit bytes, including exportedAt.
            // Reauthorize normally, and never return different bytes as the referenced audit artifact.
            if (referenced && !CryptographicOperations.FixedTimeEquals(SHA256.HashData(file.Bytes), Convert.FromHexString(auditSha256!)))
                return Results.Conflict(new { code="AUDIT_REFERENCE_UNAVAILABLE", detail="The saved audit state has changed. Download a fresh compact export; no mismatched audit artifact was returned." });
            // Reauthorize after generation as well, including revocation and changed source versions.
            var latest = await source.Load(subject,uhid,opNumber,opNoteId,ct);
            if (latest is null) return Results.NotFound();
            if (latest.SourceHash != note.SourceHash || latest.SourceVersion != note.SourceVersion)
                return Results.Conflict(new { code="SOURCE_CHANGED",detail="Recommendations changed while preparing the export. Reload the OP record." });
            await audit.Record(new(Guid.NewGuid(),extractionId,subject,format,clock.GetUtcNow(),note.SourceHash,
                projection.Extraction.VerificationStatus,file.Bytes.Length,Convert.ToHexString(SHA256.HashData(file.Bytes))),ct);
            if (format is "json" or "compact-json")
            {
                using var compact = System.Text.Json.JsonDocument.Parse(file.Bytes);
                http.Response.Headers["X-Apollo-Audit-Exported-At"] = projection.ExportMetadata.ExportedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
                http.Response.Headers["X-Apollo-Audit-Sha256"] = compact.RootElement.GetProperty("auditRef").GetProperty("auditExportSha256").GetString();
            }
            return Results.File(file.Bytes,file.ContentType,$"apollo-extraction-{extractionId:D}.{file.Extension}",enableRangeProcessing:false);
        }
        finally { Capacity.Release(); }
    }
}
