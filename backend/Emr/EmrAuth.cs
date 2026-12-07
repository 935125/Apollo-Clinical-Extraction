// Configures Doctor EMR cookie authentication, anti-forgery (CSRF) validation, login rate limiting,
// extraction-linkage authorization for doctor sessions, and PostgreSQL-backed session lifecycle management.
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Apollo.Backend.Security;

namespace Apollo.Backend.Emr;

// Authentication, CSRF, and record-linkage helpers for the Doctor OP EMR subsystem.
public static class EmrAuth
{
    // Cookie authentication scheme name for server-validated doctor sessions.
    public const string Scheme = "ApolloDoctor";
    // Extracts the authenticated doctor's UUID from the "sub" claim.
    public static Guid Doctor(ClaimsPrincipal user) => IsDoctorSession(user) && Guid.TryParse(user.FindFirstValue("sub"), out var local) && local != Guid.Empty
        ? local : ClinicalSubjectIdentity.TryGet(user, out var mapped) ? mapped
        : throw new Apollo.Backend.Clinical.ClinicalExtractionException("CLINICAL_SUBJECT_NOT_MAPPED", 403, "An approved clinical subject mapping is required.");
    // Returns true when the current principal was issued by the local EMR session authority.
    public static bool IsDoctorSession(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true
        && user.Identity.AuthenticationType == Scheme && user.FindFirstValue("iss") == "apollo-local-emr";
    // Registers EMR storage/session services, Strict SameSite antiforgery cookies, dual Cookie/JWT policy scheme,
    // DoctorEmr authorization policy, login rate limiter, and messaging worker services.
    public static void AddDoctorEmr(this WebApplicationBuilder builder)
    {
        string bearerScheme = builder.Configuration["Security:AuthenticationScheme"] ?? JwtBearerDefaults.AuthenticationScheme;
        builder.Services.AddSingleton<EmrStore>();
        builder.Services.AddSingleton<DoctorSessions>();
        // Antiforgery token delivered via X-XSRF-TOKEN header paired with a SameSite=Strict cookie.
        builder.Services.AddAntiforgery(o => { o.HeaderName = "X-XSRF-TOKEN"; o.Cookie.Name = "Apollo.Antiforgery"; o.Cookie.SameSite = SameSiteMode.Strict; o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always; });
        // Route Bearer headers to JWT authentication; route Doctor cookies and /api/v1/emr|/queue paths to the cookie scheme.
        builder.Services.AddAuthentication(o =>
        {
            o.DefaultScheme = "ApolloSessionOrBearer"; o.DefaultChallengeScheme = "ApolloSessionOrBearer";
        }).AddPolicyScheme("ApolloSessionOrBearer", null, o => o.ForwardDefaultSelector = http =>
            http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? bearerScheme
                : http.Request.Cookies.ContainsKey("Apollo.Doctor") || http.Request.Path.StartsWithSegments("/api/v1/emr") || http.Request.Path.StartsWithSegments("/api/v1/queue") ? Scheme : bearerScheme)
        // HttpOnly, SameSite=Strict, non-sliding 30-minute cookie whose session ID ("sid") is revalidated in PostgreSQL on every request.
        .AddCookie(Scheme, o =>
        {
            o.Cookie.Name = "Apollo.Doctor"; o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(30); o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = async ctx =>
            {
                if (!builder.Environment.IsDevelopment() && ctx.Principal?.FindFirstValue("iss") == "apollo-local-emr" ||
                    !Guid.TryParse(ctx.Principal?.FindFirstValue("sid"), out var sid) ||
                    !await ctx.HttpContext.RequestServices.GetRequiredService<DoctorSessions>().Valid(sid, ctx.HttpContext.RequestAborted))
                { ctx.RejectPrincipal(); await ctx.HttpContext.SignOutAsync(Scheme); }
            };
        });
        builder.Services.AddAuthorization(o => o.AddPolicy("DoctorEmr", p => p.AddAuthenticationSchemes(Scheme, bearerScheme)
            .RequireAuthenticatedUser().RequireAssertion(c =>
                (IsDoctorSession(c.User) || ClinicalSubjectIdentity.TryGet(c.User, out _))
                && (c.User.IsInRole("Doctor") || c.User.IsInRole("ClinicalReviewer") || c.User.IsInRole("Administrator")))));
        // Throttle doctor sign-in attempts to 8 requests per minute per client IP to mitigate credential stuffing.
        builder.Services.AddRateLimiter(o => o.AddPolicy("doctor-login", http => RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions
            { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true })));
        builder.Services.AddSingleton<SimulatedNoteBroker>();
        builder.Services.AddSingleton<INoteBroker>(sp =>
            builder.Configuration["Emr:Messaging:Mode"] == "Simulated" && builder.Environment.IsDevelopment()
                ? sp.GetRequiredService<SimulatedNoteBroker>()
                : SignedNoteProcessing.Enabled(builder.Configuration, builder.Environment)
                    ? new AzureNoteBroker(builder.Configuration, sp.GetRequiredService<Azure.Core.TokenCredential>())
                    : new DisabledNoteBroker());
        builder.Services.AddSingleton<INoteOutbox, DurableNoteOutbox>();
        builder.Services.AddTransient<EmrConsumer>();
        builder.Services.AddTransient<IEmrEventConsumer>(sp => sp.GetRequiredService<EmrConsumer>());
        builder.Services.AddHostedService<EmrMessagingService>();
    }
    // Validates the anti-forgery cookie and X-XSRF-TOKEN header on state-changing requests.
    public static async Task<bool> CheckCsrf(HttpContext http)
    {
        try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); return true; }
        catch(AntiforgeryValidationException) { return false; }
    }
    // Enforces CSRF and encounter-linked extraction ownership when a Doctor session accesses /api/v1/extractions/*.
    // Applied to the existing extraction API even in Development demo mode.
    public static async Task<bool> CheckLinkedExtraction(HttpContext http)
    {
        if (!IsDoctorSession(http.User) || http.Request.Path.StartsWithSegments("/api/v1/emr") || http.Request.Path.StartsWithSegments("/api/v1/queue")) return true;
        if (!(http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/predict") || http.Request.Path.StartsWithSegments("/v1/ner"))) return true;
        if (http.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && !await CheckCsrf(http))
        {
            http.Response.StatusCode = 400;
            await http.Response.WriteAsJsonAsync(new
            {
                code = "CSRF_INVALID",
                title = "Security Token Expired",
                detail = "Your verification token has expired or is invalid. Please reload the page."
            });
            return false;
        }
        if (http.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null) return true;
        string? raw = http.Request.RouteValues["id"]?.ToString();
        bool allowed = http.Request.Path.StartsWithSegments("/api/v1/extractions") && Guid.TryParse(raw, out var id)
            && await http.RequestServices.GetRequiredService<EmrStore>().HasExtraction(Doctor(http.User), id, http.RequestAborted);
        // No unscoped history/search, quarantine or arbitrary synchronous inference for a doctor session.
        if (!allowed)
        {
            http.Response.StatusCode = raw == null ? 403 : 404;
            await http.Response.WriteAsJsonAsync(new
            {
                code = "CLINICAL_ACCESS_DENIED",
                title = "Direct Extraction Restricted",
                detail = raw == null
                    ? "Direct extraction is reserved for clinical review staff. Outpatient clinical notes must be documented and signed within assigned encounters in OP EMR."
                    : "The requested extraction record does not exist or is not associated with your assigned encounters."
            });
        }
        return allowed;
    }
}

// Manages server-side doctor login, brute-force account lockout, session validation, and logout in PostgreSQL.
public sealed class DoctorSessions(EmrStore store)
{
    private readonly PasswordHasher<string> hasher = new();
    // Dummy hash verified when a login does not exist so response timing does not leak valid usernames.
    private readonly string dummy = new PasswordHasher<string>().HashPassword("", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    // Authenticates a doctor inside a FOR UPDATE row-locked transaction; locks the account for 15 minutes after 5 consecutive failures.
    public async Task<(DoctorProfile Profile, Guid Session)?> Login(string login, string password, CancellationToken ct)
    {
        await using var c = await store.Open(ct); await using var tx = await c.BeginTransactionAsync(ct);
        Guid? id = null; string hash = dummy; string name="", role=""; int failures=0; bool enabled=false, locked=false;
        await using(var command = EmrStore.Command(c, "SELECT id,password_hash,display_name,role,failed_attempts,enabled,locked_until>now() FROM emr_doctors WHERE login=@login FOR UPDATE",tx,("login",login)))
        await using(var r = await command.ExecuteReaderAsync(ct))
        {
            if(await r.ReadAsync(ct)) { id=r.GetGuid(0); hash=r.GetString(1); name=r.GetString(2); role=r.GetString(3); failures=r.GetInt32(4); enabled=r.GetBoolean(5); locked=!r.IsDBNull(6)&&r.GetBoolean(6); }
        }
        bool correct = hasher.VerifyHashedPassword(login,hash,password) != PasswordVerificationResult.Failed;
        if(id is null || !correct || !enabled || locked)
        {
            if(id is not null && !locked) await EmrStore.Execute(c,"UPDATE emr_doctors SET failed_attempts=CASE WHEN @n>=5 THEN 0 ELSE @n END,locked_until=CASE WHEN @n>=5 THEN now()+interval '15 minutes' ELSE NULL END WHERE id=@id",ct,tx,("id",id),("n",failures+1));
            await EmrStore.Execute(c,"INSERT INTO emr_security_events(id,doctor_id,event_type) VALUES(@event,@doctor,'LoginRejected')",ct,tx,("event",Guid.NewGuid()),("doctor",id));
            await tx.CommitAsync(ct); return null;
        }
        Guid session = Guid.NewGuid();
        await EmrStore.Execute(c,"""
            UPDATE emr_doctors SET failed_attempts=0,locked_until=NULL WHERE id=@id;
            INSERT INTO emr_sessions(id,doctor_id,expires_at) VALUES(@session,@id,now()+interval '30 minutes');
            INSERT INTO emr_security_events(id,doctor_id,event_type) VALUES(@event,@id,'LoginSucceeded');
            """,ct,tx,("id",id),("session",session),("event",Guid.NewGuid()));
        await tx.CommitAsync(ct); return (new(id.Value,login,name,role),session);
    }
    // Checks that the server-side session is unrevoked, unexpired, and belongs to an enabled doctor account.
    public async Task<bool> Valid(Guid session, CancellationToken ct)
    {
        await using var c = await store.Open(ct); await using var cmd = EmrStore.Command(c,"SELECT EXISTS(SELECT 1 FROM emr_sessions s JOIN emr_doctors d ON d.id=s.doctor_id WHERE s.id=@id AND s.revoked_at IS NULL AND s.expires_at>now() AND d.enabled)",null,("id",session));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
    // Issues a 30-minute session for an enabled synthetic clinician account (used strictly by the Dev loopback endpoint).
    public async Task<(DoctorProfile Profile, Guid Session)?> CreateDevelopmentLoopbackSession(string? preferredLogin, CancellationToken ct)
    {
        await using var c = await store.Open(ct); await using var tx = await c.BeginTransactionAsync(ct);
        Guid? id = null; string login = "", name = "", role = "";
        await using (var command = EmrStore.Command(c, """
            SELECT id, login, display_name, role
            FROM emr_doctors
            WHERE enabled = true AND (locked_until IS NULL OR locked_until <= now())
            ORDER BY CASE WHEN @preferred IS NOT NULL AND lower(login) = lower(@preferred) THEN 0 ELSE 1 END, created_at ASC
            LIMIT 1
            """, tx, ("preferred", preferredLogin)))
        await using (var r = await command.ExecuteReaderAsync(ct))
        {
            if (await r.ReadAsync(ct))
            {
                id = r.GetGuid(0); login = r.GetString(1); name = r.GetString(2); role = r.GetString(3);
            }
        }
        if (id is null) { await tx.RollbackAsync(ct); return null; }
        Guid session = Guid.NewGuid();
        await EmrStore.Execute(c, """
            INSERT INTO emr_sessions(id,doctor_id,expires_at) VALUES(@session,@id,now()+interval '30 minutes');
            INSERT INTO emr_security_events(id,doctor_id,event_type) VALUES(@event,@id,'DevLoopbackSessionIssued');
            """, ct, tx, ("id", id), ("session", session), ("event", Guid.NewGuid()));
        await tx.CommitAsync(ct);
        return (new DoctorProfile(id.Value, login, name, role), session);
    }
    // Revokes the active session in emr_sessions and records an auditable Logout security event.
    public async Task Logout(Guid doctor, Guid session, CancellationToken ct)
    {
        await using var c=await store.Open(ct); await using var tx=await c.BeginTransactionAsync(ct);
        await EmrStore.Execute(c,"UPDATE emr_sessions SET revoked_at=now() WHERE id=@id AND doctor_id=@doctor; INSERT INTO emr_security_events(id,doctor_id,event_type) VALUES(@event,@doctor,'Logout');",ct,tx,("id",session),("doctor",doctor),("event",Guid.NewGuid()));
        await tx.CommitAsync(ct);
    }
}
