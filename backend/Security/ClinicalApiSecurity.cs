// Configures API-wide authentication (JWT Bearer + Doctor EMR session bridge), fail-closed fallback
// authorization, per-principal/IP rate limiting, HTTPS/HSTS enforcement, security headers, and Origin checks.
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

namespace Apollo.Backend.Security;

// Central registration and middleware pipeline for clinical API security policies.
public static class ClinicalApiSecurity
{
    // Local demo mode is strictly gated to Development AND Security:LocalDemoMode (never active in Staging/Production).
    public static bool IsDemo(IConfiguration config, IHostEnvironment environment) =>
        environment.IsDevelopment() && config.GetValue("Security:LocalDemoMode", true);

    // Registers JWT Bearer authentication, role-based fallback authorization, default-deny clinical access, and rate limiting.
    public static void AddClinicalApiSecurity(this WebApplicationBuilder builder)
    {
        bool demo = IsDemo(builder.Configuration, builder.Environment);
        string? authority = builder.Configuration["Security:Authority"];
        string? audience = builder.Configuration["Security:Audience"];
        string bearerScheme = builder.Configuration["Security:AuthenticationScheme"] ?? JwtBearerDefaults.AuthenticationScheme;
        string subjectClaim = builder.Configuration["Security:SubjectClaim"] ?? "sub";
        if (string.IsNullOrWhiteSpace(bearerScheme) || bearerScheme is "ApolloDoctor" or "ApolloSessionOrBearer"
            || string.IsNullOrWhiteSpace(subjectClaim) || subjectClaim is "email" or "preferred_username" or "name")
            throw new InvalidOperationException("Configure a distinct JWT authentication scheme and an immutable subject claim.");
        // Fail fast at startup outside demo mode if institutional HTTPS OIDC authority/audience are missing.
        if (!demo && (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || uri.Scheme != "https" || string.IsNullOrWhiteSpace(audience)))
            throw new InvalidOperationException("Secure mode requires an HTTPS Security:Authority and Security:Audience. Local demo is Development-only.");

        // Default to deny-all until an institutional IClinicalDataAccess implementation is explicitly wired.
        builder.Services.AddSingleton<IClinicalDataAccess, DenyUnconfiguredClinicalAccess>();
        builder.Services.Configure<ClinicalSubjectMappingOptions>(builder.Configuration.GetSection("Security:ClinicalSubjectMapping"));
        builder.Services.AddSingleton<IClinicalSubjectResolver, ConfiguredClinicalSubjectResolver>();
        // Enforce signed, non-expired JWTs over HTTPS metadata with raw OIDC claim names ("sub", "roles") and 30s clock skew.
        builder.Services.AddAuthentication(bearerScheme).AddJwtBearer(bearerScheme, options =>
        {
            options.Authority = authority;
            options.Audience = audience;
            options.RequireHttpsMetadata = true;
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
                ValidateIssuerSigningKey = true, RequireSignedTokens = true, RequireExpirationTime = true,
                NameClaimType = subjectClaim, RoleClaimType = "roles", ClockSkew = TimeSpan.FromSeconds(30)
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    var mapping = context.HttpContext.RequestServices.GetRequiredService<IClinicalSubjectResolver>().Resolve(context.Principal!);
                    ClinicalSubjectIdentity.Apply(context.Principal!, mapping);
                    return Task.CompletedTask;
                }
            };
        });
        // Fallback authorization policy applied to all non-anonymous endpoints:
        // Doctor cookie sessions are scoped by role; institutional JWTs require sub + method/route-appropriate clinical roles.
        builder.Services.AddAuthorization(options => options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAssertion(context =>
            {
                if (Apollo.Backend.Emr.EmrAuth.IsDoctorSession(context.User))
                    return context.User.IsInRole("Doctor") || context.User.IsInRole("ClinicalReviewer") || context.User.IsInRole("Administrator");
                if (demo) return true;
                if (context.User.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(context.User.FindFirstValue("sub"))) return false;
                var http = context.Resource as HttpContext;
                if (http?.Request.Method is "GET" or "HEAD")
                    return context.User.IsInRole("ClinicalReader") || context.User.IsInRole("ClinicalReviewer") || context.User.IsInRole("ClinicalAdministrator");
                if (http?.Request.Path.StartsWithSegments("/api/v1/quarantine") == true)
                    return context.User.IsInRole("ClinicalAdministrator");
                return context.User.IsInRole("ClinicalReviewer") || context.User.IsInRole("ClinicalAdministrator");
            }).Build());
        // Fixed-window rate limiter partitioned by authenticated (iss|sub) identity or caller IP address.
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                RateLimitPartition.GetFixedWindowLimiter(
                    http.User.Identity?.IsAuthenticated == true ? $"{http.User.FindFirstValue("iss")}|{http.User.FindFirstValue("sub")}" : http.Connection.RemoteIpAddress?.ToString() ?? "local-test",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = builder.Configuration.GetValue("Security:RequestsPerMinute", 240),
                        Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true
                    }));
            options.OnRejected = async (context, ct) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                await context.HttpContext.Response.WriteAsJsonAsync(new { code = "RATE_LIMITED", detail = "Request limit reached. Retry later." }, ct);
            };
        });
    }

    // Installs transport security, non-cacheable headers, loopback-only demo enforcement, Origin checks,
    // auth/rate-limit middleware, and the record-level clinical data access boundary in strict order.
    public static void UseClinicalApiSecurity(this WebApplication app, Action<WebApplication>? servePublicAssets = null)
    {
        bool demo = IsDemo(app.Configuration, app.Environment);
        if (!demo) { app.UseHsts(); app.UseHttpsRedirection(); }
        app.Use(async (http, next) =>
        {
            // Reject plaintext HTTP requests in non-demo deployments before reaching application handlers.
            if (!demo && !http.Request.IsHttps)
            {
                http.Response.StatusCode = 400;
                await http.Response.WriteAsJsonAsync(new { code = "HTTPS_REQUIRED" });
                return;
            }
            // Prevent clinical payloads from being cached or MIME-sniffed by browsers/proxies.
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            // Restrict local demo mode strictly to loopback connections so dev sessions are never exposed on LAN.
            if (demo && http.Connection.RemoteIpAddress is { } address && !System.Net.IPAddress.IsLoopback(address))
            {
                http.Response.StatusCode = 403;
                await http.Response.WriteAsJsonAsync(new { code = "LOCAL_DEMO_LOOPBACK_ONLY" });
                return;
            }
            // Enforce an explicit Origin allowlist on state-changing cross-origin requests.
            if (http.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && http.Request.Headers.Origin.FirstOrDefault() is { } origin &&
                !(app.Configuration.GetSection("Security:AllowedOrigins").Get<string[]>() ?? ["http://localhost:4200", "http://127.0.0.1:4200", "http://127.0.0.1:5000"]).Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                http.Response.StatusCode = 403;
                await http.Response.WriteAsJsonAsync(new { code = "ORIGIN_NOT_ALLOWED" });
                return;
            }
            await next();
        });
        // Built public SPA assets must load before fallback authorization, after transport/header checks.
        servePublicAssets?.Invoke(app);
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseClinicalDataAccessBoundary();
    }

    // Formats a stable audit-friendly reviewer identity ("iss|sub") for entity review records.
    public static string Reviewer(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true && user.FindFirstValue("sub") is { Length: > 0 } sub
        ? $"{user.FindFirstValue("iss")}|{sub}"
        : "Unauthenticated Session (Local Demonstration Mode)";
}
