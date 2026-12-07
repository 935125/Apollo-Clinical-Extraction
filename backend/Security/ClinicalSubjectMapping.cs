using System.Security.Claims;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Security;

public sealed class ClinicalSubjectMappingOptions
{
    public string? ApprovalReference { get; set; }
    public List<ClinicalSubjectMapping> Mappings { get; set; } = [];
}

public sealed class ClinicalSubjectMapping
{
    public string Issuer { get; set; } = "";
    public string Subject { get; set; } = "";
    public Guid ClinicalSubjectId { get; set; }
    public string Role { get; set; } = "";
    public bool Active { get; set; }
}

// Replace this adapter with an institution-approved trusted store when its contract is available.
// The default uses protected server configuration only; it never interprets email/header/OP values.
public interface IClinicalSubjectResolver
{
    ClinicalSubjectMapping? Resolve(ClaimsPrincipal verifiedIdentity);
}

public sealed class ConfiguredClinicalSubjectResolver(IOptionsMonitor<ClinicalSubjectMappingOptions> mappings,
    IConfiguration configuration) : IClinicalSubjectResolver
{
    public ClinicalSubjectMapping? Resolve(ClaimsPrincipal verifiedIdentity)
    {
        if (verifiedIdentity.Identity?.IsAuthenticated != true) return null;
        string subjectClaim = configuration["Security:SubjectClaim"] ?? "sub";
        var issuer = verifiedIdentity.FindAll("iss").ToArray();
        var subject = verifiedIdentity.FindAll(subjectClaim).ToArray();
        if (issuer.Length != 1 || subject.Length != 1 || string.IsNullOrWhiteSpace(subject[0].Value)) return null;
        var current = mappings.CurrentValue;
        if (string.IsNullOrWhiteSpace(current.ApprovalReference)) return null;
        var matches = current.Mappings.Where(m => m.Issuer == issuer[0].Value && m.Subject == subject[0].Value).ToArray();
        // Count before checking Active: duplicate or conflicting mappings always deny access.
        return matches.Length == 1 && matches[0].Active && matches[0].ClinicalSubjectId != Guid.Empty
            && matches[0].Role is "Doctor" or "ClinicalReviewer" or "Administrator" ? matches[0] : null;
    }
}

public static class ClinicalSubjectIdentity
{
    public const string SubjectClaim = "apollo:clinical-subject";
    public const string RoleClaim = "apollo:clinical-role";
    public const string MappingIssuer = "apollo-server-verified-mapping";

    public static bool TryGet(ClaimsPrincipal user, out Guid subject)
    {
        subject = Guid.Empty;
        var claims = user.FindAll(SubjectClaim).ToArray();
        return user.Identity?.IsAuthenticated == true && claims.Length == 1 && claims[0].Issuer == MappingIssuer
            && Guid.TryParse(claims[0].Value, out subject) && subject != Guid.Empty;
    }

    // Only called after standard JWT signature/issuer/audience/lifetime validation.
    public static void Apply(ClaimsPrincipal principal, ClinicalSubjectMapping? mapping)
    {
        foreach (var identity in principal.Identities)
            foreach (var claim in identity.Claims.Where(c => c.Type is SubjectClaim or RoleClaim).ToArray()) identity.RemoveClaim(claim);
        if (mapping is null || principal.Identity is not ClaimsIdentity target) return;
        // Institutional role claims cannot elevate an approved clinical mapping.
        foreach (var identity in principal.Identities)
            foreach (var claim in identity.FindAll(identity.RoleClaimType).ToArray()) identity.RemoveClaim(claim);
        target.AddClaim(new(SubjectClaim, mapping.ClinicalSubjectId.ToString("D"), ClaimValueTypes.String, MappingIssuer));
        target.AddClaim(new(RoleClaim, mapping.Role, ClaimValueTypes.String, MappingIssuer));
        target.AddClaim(new(target.RoleClaimType, mapping.Role, ClaimValueTypes.String, MappingIssuer));
    }
}
