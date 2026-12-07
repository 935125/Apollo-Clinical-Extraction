// Enforces record-level authorization (IDOR/tenant boundary) for clinical extraction endpoints,
// defaulting to deny-all when no institutional entitlement provider is configured.
using System.Security.Claims;

namespace Apollo.Backend.Security;

// Describes an incoming clinical resource operation to be evaluated by IClinicalDataAccess.
public record ClinicalDataAccessRequest(string Operation, string? ExtractionId, string ResourceRoute);
// Immutable binding linking an extraction record to its institutional tenant, patient, and encounter.
public record InstitutionalClinicalBinding(string TenantId, string PatientId, string EncounterId, string ExtractionId);

/// <summary>
/// Institutional adapter must resolve immutable extraction -> tenant/patient/encounter
/// bindings and current subject entitlement from trusted storage. Client IDs/headers
/// and role membership alone are never evidence of record access.
/// </summary>
public interface IClinicalDataAccess
{
    Task<bool> AuthorizeAsync(ClaimsPrincipal user, ClinicalDataAccessRequest request, CancellationToken ct);
}

// Fail-closed default implementation used until an institutional entitlement adapter is registered.
public sealed class DenyUnconfiguredClinicalAccess : IClinicalDataAccess
{
    public Task<bool> AuthorizeAsync(ClaimsPrincipal user, ClinicalDataAccessRequest request, CancellationToken ct) => Task.FromResult(false);
}

// Middleware that enforces doctor-session linkage checks and institutional record-level access control.
public static class ClinicalDataAccessBoundary
{
    // Runs after authentication/authorization to verify per-record clinical entitlements on protected routes.
    public static void UseClinicalDataAccessBoundary(this WebApplication app)
    {
        app.Use(async (http, next) =>
        {
            // Enforce doctor-session CSRF and encounter-linked extraction checks even in Development demo mode.
            if (!await Apollo.Backend.Emr.EmrAuth.CheckLinkedExtraction(http)) return;
            // EMR and queue routes enforce their own encounter-assignment joins; doctor sessions were already checked above.
            if (http.Request.Path.StartsWithSegments("/api/v1/emr") || http.Request.Path.StartsWithSegments("/api/v1/queue") || Apollo.Backend.Emr.EmrAuth.IsDoctorSession(http.User))
            { await next(); return; }
            // Bypass institutional record checks for local demo mode, explicitly anonymous endpoints, and non-clinical paths.
            if (ClinicalApiSecurity.IsDemo(app.Configuration, app.Environment) ||
                http.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null ||
                !(http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/v1/ner") || http.Request.Path.StartsWithSegments("/predict")))
            { await next(); return; }

            string? id = http.Request.RouteValues["id"]?.ToString();
            // Current repository queries return unscoped collections. A boolean grant
            // cannot safely authorize those queries, including for administrators.
            bool collection = id == null && http.Request.Path.StartsWithSegments("/api/v1/extractions") &&
                (http.Request.Method == "GET" || http.Request.Path.Value?.EndsWith("/search", StringComparison.OrdinalIgnoreCase) == true);
            bool allowed = !collection && await http.RequestServices.GetRequiredService<IClinicalDataAccess>()
                .AuthorizeAsync(http.User, new(http.Request.Method, id, (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? ""), http.RequestAborted);
            if (!allowed)
            {
                // Return 404 when a specific record ID was requested to avoid confirming whether unauthorized IDs exist.
                http.Response.StatusCode = id == null ? 403 : 404;
                await http.Response.WriteAsJsonAsync(new { code = "CLINICAL_ACCESS_DENIED", detail = "Clinical data access is not authorized." });
                return;
            }
            await next();
        });
    }
}
