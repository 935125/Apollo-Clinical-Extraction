using Apollo.Backend.Exports;
using Apollo.Backend.Storage;

namespace Apollo.Backend.Workspace;

public static class ClinicalJsonSaveEndpoints
{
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
