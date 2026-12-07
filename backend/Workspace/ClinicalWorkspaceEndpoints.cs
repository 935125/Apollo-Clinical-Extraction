// ============================================================================
// ClinicalWorkspaceEndpoints.cs — Doctor EMR Clinical Workspace HTTP Endpoints
//
// Exposes the /api/v1/emr/clinical-workspace API group for authenticated clinicians:
// UHID/OP-number encounter lookup, recommendation note loading, deterministic Foundry
// extraction + hospital write-back (/extract), no-LLM write-back retry (/writeback/retry),
// and persisted result recovery (/result), all guarded by DoctorEmr auth and CSRF checks.
// ============================================================================
using System.Security.Cryptography;
using System.Text;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Apollo.Backend.Exports;

namespace Apollo.Backend.Workspace;

public sealed record ExtractRecommendationRequest(string Uhid, string OpNumber, string OpNoteId, string SourceHash, string SourceVersion);
public sealed record WorkspaceResult(string State, Guid ExtractionId, ClinicalExtractionResponse? Extraction, bool ExportAllowed = false, ClinicalJsonSaveReceipt? HospitalSave = null);

public static class ClinicalWorkspaceEndpoints
{
    // Derives a deterministic UUID for a specific note snapshot (UHID, OP number, note ID,
    // source hash, and source version) so repeated requests bind to the same durable extraction.
    public static Guid ExecutionId(RecommendationSnapshot source) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
        System.Text.Json.JsonSerializer.Serialize(new[] { "apollo-op-foundry-v2-stage18", source.Uhid, source.OpNumber, source.OpNoteId, source.SourceHash, source.SourceVersion })))[..16]);

    // Maps all clinical workspace routes under /api/v1/emr/clinical-workspace with
    // DoctorEmr authorization and an endpoint filter enforcing CSRF tokens on POST calls.
    public static void MapClinicalWorkspace(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1/emr/clinical-workspace").RequireAuthorization("DoctorEmr");
        api.MapExport();
        api.MapJsonSave();
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.Request.Method == "POST" && !await EmrAuth.CheckCsrf(http))
                return Results.BadRequest(new { code = "CSRF_INVALID", detail = "Reload your session before extracting." });
            return await next(context);
        });
        // Look up authorized OP visits for a patient by UHID.
        api.MapGet("/patients", async (string uhid, HttpContext http, IRecommendationSource source, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(uhid) || uhid.Length > 128) return Results.BadRequest(new { detail = "Enter a valid UHID." });
            var patient = await source.Search(EmrAuth.Doctor(http.User), uhid.Trim(), ct);
            return patient is null ? Results.NotFound(new { detail = "Patient not found or access is not authorized." }) : Results.Ok(patient);
        });
        // Look up authorized OP visits by OP number (validated against PostgreSQL character length rules).
        api.MapGet("/encounters", async (string opNumber, HttpContext http, IRecommendationSource source, CancellationToken ct) =>
        {
            string trimmed = opNumber?.Trim() ?? "";
            if (!OpNumberContract.IsValid(trimmed)) return Results.BadRequest(new { detail = "Enter a valid OP number." });
            var patient = await source.SearchByOpNumber(EmrAuth.Doctor(http.User), trimmed, ct);
            return patient is null ? Results.NotFound(new { detail = "OP number not found or access is not authorized." }) : Results.Ok(patient);
        });
        // Read-only incoming recommendations queue with time-window filtering (windowHours or custom from/to),
        // search, and server-side pagination (page/pageSize or limit/offset). Never accepts subject from caller,
        // never invokes Microsoft Foundry, and never writes to hospital tables.
        async Task<IResult> ListIncomingHandler(
            int? windowHours,
            string? from,
            string? to,
            string? search,
            int? page,
            int? pageSize,
            int? limit,
            int? offset,
            HttpContext http,
            IRecommendationSource source,
            IConfiguration configuration,
            TimeProvider clock,
            CancellationToken ct)
        {
            http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            http.Response.Headers.Pragma = "no-cache";
            http.Response.Headers.Expires = "0";

            if (source is not IIncomingRecommendationsSource queueSource)
                throw IncomingRecommendationFormatting.QueueNotConfigured();

            int maxRangeDays = Math.Clamp(configuration.GetValue("ClinicalWorkspace:IncomingQueue:MaxRangeDays", 31), 1, 366);
            DateTimeOffset nowUtc = clock.GetUtcNow();
            DateTimeOffset fromUtc;
            DateTimeOffset toUtc;
            int? resolvedWindowHours = null;

            if (windowHours.HasValue && string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to))
            {
                if (windowHours.Value is not (1 or 5 or 24))
                    return Results.BadRequest(new { code = "INVALID_TIME_RANGE", detail = "Window hours must be 1, 5, or 24." });
                resolvedWindowHours = windowHours.Value;
                toUtc = nowUtc;
                fromUtc = toUtc.AddHours(-windowHours.Value);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(to))
                {
                    toUtc = nowUtc;
                }
                else if (!DateTimeOffset.TryParse(to, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out toUtc))
                {
                    return Results.BadRequest(new { code = "INVALID_TIME_RANGE", detail = "Provide a valid ISO-8601 end timestamp." });
                }

                if (string.IsNullOrWhiteSpace(from))
                {
                    resolvedWindowHours = 1;
                    fromUtc = toUtc.AddHours(-1);
                }
                else if (!DateTimeOffset.TryParse(from, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out fromUtc))
                {
                    return Results.BadRequest(new { code = "INVALID_TIME_RANGE", detail = "Provide a valid ISO-8601 start timestamp." });
                }

                if (fromUtc > toUtc)
                    return Results.BadRequest(new { code = "INVALID_TIME_RANGE", detail = "Start timestamp must be earlier than or equal to end timestamp." });

                if ((toUtc - fromUtc) > TimeSpan.FromDays(maxRangeDays))
                    return Results.BadRequest(new { code = "TIME_RANGE_TOO_LARGE", detail = $"Selected time range cannot exceed {maxRangeDays} days." });
            }

            string? trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            if (trimmedSearch is { Length: > 128 })
                return Results.BadRequest(new { code = "INVALID_SEARCH_TERM", detail = "Search term must be 128 characters or fewer." });

            int maxPageSize = Math.Clamp(configuration.GetValue("ClinicalWorkspace:IncomingQueue:MaxPageSize", 100), 1, 100);
            int defaultPageSize = Math.Clamp(configuration.GetValue("ClinicalWorkspace:IncomingQueue:DefaultPageSize", 25), 1, maxPageSize);
            int resolvedPageSize = limit ?? pageSize ?? defaultPageSize;
            if (resolvedPageSize < 1 || resolvedPageSize > maxPageSize)
                return Results.BadRequest(new { code = "INVALID_PAGE_SIZE", detail = $"Page size must be between 1 and {maxPageSize}." });

            int resolvedPage;
            int resolvedOffset;
            if (offset.HasValue)
            {
                if (offset.Value < 0 || offset.Value > 100_000)
                    return Results.BadRequest(new { code = "INVALID_PAGINATION", detail = "Offset must be between 0 and 100000." });
                resolvedOffset = offset.Value;
                resolvedPage = (resolvedOffset / resolvedPageSize) + 1;
            }
            else
            {
                resolvedPage = page ?? 1;
                if (resolvedPage < 1 || resolvedPage > 10_000)
                    return Results.BadRequest(new { code = "INVALID_PAGINATION", detail = "Page must be between 1 and 10000." });
                resolvedOffset = (resolvedPage - 1) * resolvedPageSize;
                if (resolvedOffset > 100_000)
                    return Results.BadRequest(new { code = "INVALID_PAGINATION", detail = "Pagination offset exceeds the maximum allowed bound." });
            }

            var query = new IncomingRecommendationQuery(fromUtc, toUtc, trimmedSearch, resolvedPage, resolvedPageSize, resolvedOffset, resolvedWindowHours);
            var result = await queueSource.ListIncoming(EmrAuth.Doctor(http.User), query, ct);
            return Results.Ok(result);
        }

        api.MapGet("/incoming-recommendations", ListIncomingHandler);
        api.MapGet("/queue", ListIncomingHandler);
        // Real read-only database/source health check for the Multiple Notes live connection indicator.
        api.MapGet("/source-health", async (HttpContext http, IRecommendationSource source, IConfiguration configuration, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            http.Response.Headers.Pragma = "no-cache";
            http.Response.Headers.Expires = "0";
            if (source is not IIncomingRecommendationsSource queueSource)
                return Results.Ok(new WorkspaceSourceHealth(
                    "ConfigurationRequired",
                    configuration["ClinicalWorkspace:SourceKind"] ?? "EhisProcedure",
                    false,
                    DateTimeOffset.UtcNow,
                    "The approved incoming-recommendations query is not configured."));
            return Results.Ok(await queueSource.CheckSourceHealth(ct));
        });
        // Load the exact source recommendation snapshot for a selected encounter note.
        api.MapGet("/recommendations", async (string uhid, string opNumber, string opNoteId, HttpContext http, IRecommendationSource source, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), uhid, opNumber, opNoteId, ct);
            return note is null ? Results.NotFound(new { detail = "OP record not found or access is not authorized." }) : Results.Ok(note);
        });
        // Run Microsoft Foundry extraction for a verified note snapshot (enforcing source hash/version
        // match and institutional cloud-processing approval) and attempt governed hospital write-back.
        api.MapPost("/extract", async (ExtractRecommendationRequest request, HttpContext http, IRecommendationSource source,
            ExtractionWorkflow workflow, IClinicalExtractionWriteBackService writer, IExtractionRepository repository, TimeProvider clock, IConfiguration configuration, IHostEnvironment environment, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), request.Uhid, request.OpNumber, request.OpNoteId, ct);
            if (note is null) return Results.NotFound();
            if (note.SourceHash != request.SourceHash || note.SourceVersion != request.SourceVersion)
                return Results.Conflict(new { code = "SOURCE_CHANGED", detail = "Recommendations have changed. Select the OP record again." });
            if (string.IsNullOrWhiteSpace(note.Recommendations)) return Results.BadRequest(new { detail = "No clinical recommendations available for this OP visit." });
            if (!WorkspaceCloudAuthorization.Allows(note, configuration, environment))
                return Results.Problem(statusCode: 403, title: "Cloud processing is not authorized",
                    detail: "Institutional authorization for Microsoft Foundry processing is required.", extensions: new Dictionary<string, object?> { ["code"] = "CLOUD_PROCESSING_NOT_APPROVED" });
            Guid id = ExecutionId(note);
            var provenance = note.Identity();
            var extraction = await workflow.ExtractAndSaveAsync(note.Recommendations, id.ToString("D"), "op_recommendations", null, ct,
                durableExtractionId: id, sourceIdentity: provenance);
            var result = Result(extraction,id,note,http,configuration);
            var receipt = await CompleteHospitalSave(EmrAuth.Doctor(http.User), note, id, repository, writer, configuration, clock, ct);
            return Results.Ok(result with { HospitalSave = receipt });
        });
        // Explicit writeback retry using only the persisted Apollo extraction; never invokes the LLM.
        api.MapPost("/writeback/retry", async (ExtractRecommendationRequest request, HttpContext http, IRecommendationSource source,
            IClinicalExtractionWriteBackService writer, IExtractionRepository repository, TimeProvider clock, IConfiguration configuration, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), request.Uhid, request.OpNumber, request.OpNoteId, ct);
            if (note is null) return Results.NotFound();
            if (note.SourceHash != request.SourceHash || note.SourceVersion != request.SourceVersion)
                return Results.Conflict(new { code = "SOURCE_CHANGED", detail = "Recommendations have changed. Select the OP record again." });
            Guid id = ExecutionId(note);
            var extraction = await repository.GetExtractionAsync(id.ToString("D"), ct);
            if (extraction is null)
                return Results.NotFound(new { code = "EXTRACTION_NOT_FOUND", detail = "No persisted extraction exists for this note." });
            if (!ClinicalExportEndpoint.Bound(extraction, note))
                return Results.Conflict(new { code = "EXISTING_EXTRACTION_REQUIRES_REVIEW", detail = "The saved extraction does not match the selected source. Existing data were preserved." });
            extraction = extraction with { ModelMetadata = extraction.ModelMetadata with { ReusedPersistedResult = true } };
            var result = Result(extraction, id, note, http, configuration);
            var receipt = await CompleteHospitalSave(EmrAuth.Doctor(http.User), note, id, repository, writer, configuration, clock, ct);
            return Results.Ok(result with { HospitalSave = receipt });
        });
        // Explicit recovery/read only. No timer, no re-inference, no unscoped extraction-ID access.
        api.MapGet("/result", async (string uhid, string opNumber, string opNoteId, string sourceHash, string sourceVersion,
            HttpContext http, IRecommendationSource source, IExtractionRepository repository, IConfiguration configuration, CancellationToken ct) =>
        {
            var note = await source.Load(EmrAuth.Doctor(http.User), uhid, opNumber, opNoteId, ct);
            if (note is null) return Results.NotFound();
            if (note.SourceHash != sourceHash || note.SourceVersion != sourceVersion)
                return Results.Conflict(new { code = "SOURCE_CHANGED", detail = "Recommendations have changed. Select the OP record again." });
            Guid id = ExecutionId(note);
            var extraction = await repository.GetExtractionAsync(id.ToString("D"), ct);
            if (extraction is not null)
            {
                if (!ClinicalExportEndpoint.Bound(extraction,note))
                    return Results.Conflict(new { code="EXISTING_EXTRACTION_REQUIRES_REVIEW",detail="The saved extraction does not match the selected source. Existing data were preserved." });
                extraction=extraction with { ModelMetadata=extraction.ModelMetadata with { ReusedPersistedResult=true } };
            }
            return Results.Ok(Result(extraction,id,note,http,configuration));
        });
    }
    // Projects the persisted Apollo extraction into the canonical export document and invokes
    // the governed hospital write-back service without re-running inference or leaking driver errors.
    private static async Task<ClinicalJsonSaveReceipt> CompleteHospitalSave(Guid subject, RecommendationSnapshot note, Guid id,
        IExtractionRepository repository, IClinicalExtractionWriteBackService writer, IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        string key = id.ToString("D");
        var capabilities = ClinicalExtractionWriteBackService.Capabilities(configuration);
        if (!capabilities.SafeWriteBackEligible)
            return new("Disabled", false, EhisClinicalExtractionStoredProcedureWriter.IsSuppliedV1(capabilities.ConfiguredProcedure)
                ? capabilities.BlockReason!
                : "Hospital write-back is not configured for this source.", key);
        try
        {
            var saved = await repository.GetPersistedExportAsync(key, ct);
            if (saved is null || !Guid.TryParse(saved.Extraction.ExtractionId, out var actual) || actual != id ||
                !ClinicalExportEndpoint.Bound(saved.Extraction, note) ||
                note.Recommendations.Length > configuration.GetValue("ClinicalWorkspace:Export:MaxSourceCharacters", 2_000_000))
                return new("InvalidExtraction", false, "The persisted extraction could not be validated for hospital saving.", key);
            var canonical = ClinicalExportProjection.Build(saved, note.Recommendations, clock.GetUtcNow());
            return (await writer.Save(subject, note, canonical, ct)).Receipt;
        }
        catch (Exception error) when (error is InvalidOperationException or System.Text.Json.JsonException or ExportSizeLimitException)
        {
            return new("InvalidExtraction", false, "Hospital saving was blocked during extraction validation.", key);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A persisted Apollo extraction remains available. Never expose driver payloads or retry an uncertain commit.
            return new("DatabaseUnavailable", null, "Hospital save confirmation is unavailable.", key);
        }
    }

    // Builds the workspace UI response envelope, computing completion state and export eligibility.
    private static WorkspaceResult Result(ClinicalExtractionResponse? extraction, Guid id, RecommendationSnapshot note, HttpContext http, IConfiguration configuration)
    {
        var state = extraction is null ? "NotCompleted" : State(extraction);
        bool allowed = extraction is not null && ClinicalExportEndpoint.Bound(extraction,note) && ClinicalExportEndpoint.RoleAllowed(http.User,configuration)
            && (state != "Partially Verified" || ClinicalExportEndpoint.PartialAllowed(configuration, note, http.RequestServices.GetRequiredService<IHostEnvironment>()));
        return new(state,id,extraction,allowed);
    }
    private static string State(ClinicalExtractionResponse extraction) =>
        extraction.ModelMetadata.ExtractionStatus?.Contains("partial", StringComparison.OrdinalIgnoreCase) == true
        || extraction.ValidationSummary.Audit?.QuarantinedEntitiesCount > 0 || extraction.RecommendationCoverage?.Complete == false ? "Partially Verified" : "Completed";
}
