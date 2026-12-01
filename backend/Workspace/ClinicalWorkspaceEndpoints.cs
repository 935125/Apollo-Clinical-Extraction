using System.Security.Cryptography;
using System.Text;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;

namespace Apollo.Backend.Workspace;

public sealed record ExtractRecommendationRequest(string Uhid, string OpNumber, string OpNoteId, string SourceHash, string SourceVersion);
public sealed record WorkspaceResult(string State, Guid ExtractionId, ClinicalExtractionResponse? Extraction);

public static class ClinicalWorkspaceEndpoints
{
    public static Guid ExecutionId(RecommendationSnapshot source) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
        System.Text.Json.JsonSerializer.Serialize(new[] { "apollo-op-foundry-v1", source.Uhid, source.OpNumber, source.OpNoteId, source.SourceHash, source.SourceVersion })))[..16]);

    public static void MapClinicalWorkspace(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1/emr/clinical-workspace").RequireAuthorization("DoctorEmr");
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.Request.Method == "POST" && !await EmrAuth.CheckCsrf(http))
                return Results.BadRequest(new { code = "CSRF_INVALID", detail = "Reload your session before extracting." });
            return await next(context);
        });
        api.MapGet("/patients", async (string uhid, HttpContext http, IRecommendationSource source, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(uhid) || uhid.Length > 128) return Results.BadRequest(new { detail = "Enter a valid UHID." });
            var patient = await source.Search(EmrAuth.Doctor(http.User), uhid.Trim(), ct);
            return patient is null ? Results.NotFound(new { detail = "Patient not found or access is not authorized." }) : Results.Ok(patient);
        });
        api.MapGet("/recommendations", async (string uhid, string opNumber, string opNoteId, HttpContext http, IRecommendationSource source, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), uhid, opNumber, opNoteId, ct);
            return note is null ? Results.NotFound(new { detail = "OP record not found or access is not authorized." }) : Results.Ok(note);
        });
        api.MapPost("/extract", async (ExtractRecommendationRequest request, HttpContext http, IRecommendationSource source,
            ExtractionWorkflow workflow, IConfiguration configuration, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), request.Uhid, request.OpNumber, request.OpNoteId, ct);
            if (note is null) return Results.NotFound();
            if (note.SourceHash != request.SourceHash || note.SourceVersion != request.SourceVersion)
                return Results.Conflict(new { code = "SOURCE_CHANGED", detail = "Recommendations have changed. Select the OP record again." });
            if (string.IsNullOrWhiteSpace(note.Recommendations)) return Results.BadRequest(new { detail = "No clinical recommendations available for this OP visit." });
            if (!configuration.GetValue("ClinicalWorkspace:CloudProcessingApproved", false)
                || string.IsNullOrWhiteSpace(configuration["ClinicalWorkspace:CloudApprovalReference"]))
                return Results.Problem(statusCode: 403, title: "Cloud processing is not authorized",
                    detail: "Institutional authorization for Microsoft Foundry processing is required.", extensions: new Dictionary<string, object?> { ["code"] = "CLOUD_PROCESSING_NOT_APPROVED" });
            Guid id = ExecutionId(note);
            var provenance = new ClinicalSourceIdentityDto(note.Uhid, note.OpNumber, note.OpNoteId, note.SourceHash, note.SourceVersion);
            var extraction = await workflow.ExtractAndSaveAsync(note.Recommendations, id.ToString("D"), "op_recommendations", null, ct,
                durableExtractionId: id, foundryOnly: true, sourceIdentity: provenance);
            return Results.Ok(new WorkspaceResult(State(extraction), id, extraction));
        });
        // Explicit recovery/read only. No timer, no re-inference, no unscoped extraction-ID access.
        api.MapGet("/result", async (string uhid, string opNumber, string opNoteId, string sourceHash, string sourceVersion,
            HttpContext http, IRecommendationSource source, IExtractionRepository repository, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), uhid, opNumber, opNoteId, ct);
            if (note is null) return Results.NotFound();
            if (note.SourceHash != sourceHash || note.SourceVersion != sourceVersion)
                return Results.Conflict(new { code = "SOURCE_CHANGED", detail = "Recommendations have changed. Select the OP record again." });
            Guid id = ExecutionId(note);
            var extraction = await repository.GetExtractionAsync(id.ToString("D"), ct);
            return Results.Ok(new WorkspaceResult(extraction is null ? "NotCompleted" : State(extraction), id, extraction));
        });
    }
    private static string State(ClinicalExtractionResponse extraction) =>
        extraction.ModelMetadata.ExtractionStatus?.Contains("partial", StringComparison.OrdinalIgnoreCase) == true
        || extraction.ValidationSummary.Audit?.QuarantinedEntitiesCount > 0 ? "Partially Verified" : "Completed";
}
