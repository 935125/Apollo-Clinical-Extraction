// ============================================================================
// ClinicalJsonSaveEndpoints.cs — Legacy Clinical Workspace JSON Save/Download Route
//
// Maintains backward compatibility for clients posting to /extractions/{id}/save-json:
// redirects download requests to ClinicalExportEndpoint using the audit-json format
// and rejects non-download hospital-save calls (410 Gone) because write-back is now
// orchestrated directly by /extract and /writeback/retry.
// ============================================================================
using Apollo.Backend.Exports;
using Apollo.Backend.Storage;

namespace Apollo.Backend.Workspace;

public static class ClinicalJsonSaveEndpoints
{
    // Registers the legacy /extractions/{extractionId}/save-json endpoint on the workspace group.
    public static void MapJsonSave(this RouteGroupBuilder api)
    {
        // Older clients can still download via their original URL. It has no hospital writer dependency.
        api.MapPost("/extractions/{extractionId:guid}/save-json", async (Guid extractionId, ExtractRecommendationRequest request,
            bool? download, HttpContext http, IRecommendationSource source, IExtractionRepository repository, IClinicalExportAudit audit,
            IConfiguration configuration, TimeProvider clock, CancellationToken ct) =>
        {
            if (download != true)
                return Results.Problem(statusCode:410, title:"Hospital saving is handled by Extract Note.");
            return await ClinicalExportEndpoint.Download(extractionId, "audit-json", request.Uhid, request.OpNumber, request.OpNoteId,
                request.SourceHash, request.SourceVersion, http, source, repository, audit, configuration, clock, ct);
        });
    }
}
