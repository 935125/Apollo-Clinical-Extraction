using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Apollo.Backend.Emr;
using Apollo.Backend.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Tests;

public sealed class RemediationIdentityTests
{
    private static readonly Guid Subject = Guid.Parse("6848f962-56cb-45dc-8b75-058ef392d135");
    private static ClaimsPrincipal Identity(string issuer = "https://synthetic.invalid", string subject = "immutable-1") =>
        new(new ClaimsIdentity([new("iss", issuer), new("sub", subject), new("roles", "Administrator")], "validated-fixture", "sub", "roles"));

    private static ConfiguredClinicalSubjectResolver Resolver(params ClinicalSubjectMapping[] entries)
    {
        var services = new ServiceCollection();
        services.AddOptions<ClinicalSubjectMappingOptions>().Configure(o => { o.ApprovalReference = "SYNTHETIC-TEST-ONLY"; o.Mappings = [.. entries]; });
        return new(services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<ClinicalSubjectMappingOptions>>(), new ConfigurationBuilder().Build());
    }

    private static ClinicalSubjectMapping Mapping(bool active = true) => new()
    { Issuer = "https://synthetic.invalid", Subject = "immutable-1", ClinicalSubjectId = Subject, Role = "Doctor", Active = active };

    [Fact]
    public void VerifiedIssuerAndImmutableSubjectRequireOneActiveExplicitMapping()
    {
        Assert.Null(Resolver().Resolve(Identity()));
        Assert.Null(Resolver(Mapping(false)).Resolve(Identity()));
        Assert.Null(Resolver(Mapping(), Mapping()).Resolve(Identity()));
        Assert.Null(Resolver(Mapping()).Resolve(Identity("https://other.invalid")));
        Assert.Null(Resolver(Mapping()).Resolve(Identity(subject: "another-user")));
        Assert.Null(Resolver(Mapping()).Resolve(new ClaimsPrincipal(new ClaimsIdentity())));
        var mapping = Resolver(Mapping()).Resolve(Identity());
        Assert.NotNull(mapping); Assert.Equal(Subject, mapping.ClinicalSubjectId);
    }

    [Fact]
    public void MappingCannotBeSpoofedWithAnIssuerClaimOrElevatedInstitutionalRole()
    {
        var user = Identity();
        ((ClaimsIdentity)user.Identity!).AddClaim(new(ClinicalSubjectIdentity.SubjectClaim, Guid.NewGuid().ToString()));
        ClinicalSubjectIdentity.Apply(user, null);
        Assert.False(ClinicalSubjectIdentity.TryGet(user, out _));
        ClinicalSubjectIdentity.Apply(user, Mapping());
        Assert.Equal(Subject, EmrAuth.Doctor(user));
        Assert.True(user.IsInRole("Doctor")); Assert.False(user.IsInRole("Administrator"));
        Assert.False(EmrAuth.IsDoctorSession(user));
    }

    [Fact]
    public void AmbiguousClaimsAndUnapprovedMappingsAreRejected()
    {
        var user = Identity(); ((ClaimsIdentity)user.Identity!).AddClaim(new("sub", "different"));
        Assert.Null(Resolver(Mapping()).Resolve(user));
        var services = new ServiceCollection(); services.AddOptions<ClinicalSubjectMappingOptions>().Configure(o => o.Mappings = [Mapping()]);
        var resolver = new ConfiguredClinicalSubjectResolver(services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<ClinicalSubjectMappingOptions>>(), new ConfigurationBuilder().Build());
        Assert.Null(resolver.Resolve(Identity()));
    }

    [Fact]
    public async Task StandardJwtValidationAndMappingGateProtectTheWorkspace()
    {
        using var factory = new SecureApiFactory { IdentityConfiguration = new()
        {
            ["Security:ClinicalSubjectMapping:ApprovalReference"] = "SYNTHETIC-TEST-ONLY",
            ["Security:ClinicalSubjectMapping:Mappings:0:Issuer"] = "https://synthetic.invalid",
            ["Security:ClinicalSubjectMapping:Mappings:0:Subject"] = "synthetic-test-subject",
            ["Security:ClinicalSubjectMapping:Mappings:0:ClinicalSubjectId"] = Subject.ToString(),
            ["Security:ClinicalSubjectMapping:Mappings:0:Role"] = "Doctor",
            ["Security:ClinicalSubjectMapping:Mappings:0:Active"] = "true"
        }};
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/emr/auth/me")).StatusCode);
        foreach (string token in new[] { "malformed", SecureApiFactory.Token("Doctor", expired: true), SecureApiFactory.Token("Doctor", "wrong-audience"), SecureApiFactory.Token("Doctor", wrongKey: true), SecureApiFactory.Token("Doctor", issuer: "https://other.invalid") })
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/emr/auth/me")).StatusCode);
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SecureApiFactory.Token("Administrator"));
        var response = await client.GetAsync("/api/v1/emr/auth/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Subject.ToString(), await response.Content.ReadAsStringAsync());
        Assert.Contains("Doctor", await response.Content.ReadAsStringAsync());
        using var unmapped = new SecureApiFactory();
        using var denied = unmapped.CreateClient(new() { BaseAddress = new("https://localhost") });
        denied.DefaultRequestHeaders.Authorization = new("Bearer", SecureApiFactory.Token("Doctor"));
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/api/v1/emr/auth/me")).StatusCode);
    }

    [Fact]
    public async Task ProductionCannotActivateDevelopmentLoginEvenWithDemoFlag()
    {
        using var factory = new SecureApiFactory { EnvironmentName = "Production", Demo = true, IdentityConfiguration = new()
        { ["Security:LedgerEncryptionKey"] = "SYNTHETIC-production-key-for-isolated-tests-only-512" } };
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        Assert.False((await client.PostAsync("/api/v1/emr/auth/dev-session", null)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/v1/emr/auth/login", new { login="synthetic", password="synthetic" })).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Subject", Subject.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/emr/auth/me")).StatusCode);
        // Even a correctly protected Development-issued cookie must not trigger database session validation in Production.
        var cookies = factory.Services.GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>().Get(EmrAuth.Scheme);
        var local = new ClaimsPrincipal(new ClaimsIdentity([new("iss", "apollo-local-emr"), new("sub", Subject.ToString()), new("sid", Guid.NewGuid().ToString()), new(ClaimTypes.Role, "Doctor")], EmrAuth.Scheme));
        string protectedTicket = cookies.TicketDataFormat.Protect(new Microsoft.AspNetCore.Authentication.AuthenticationTicket(local, EmrAuth.Scheme));
        client.DefaultRequestHeaders.Add("Cookie", "Apollo.Doctor=" + protectedTicket);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/emr/auth/me")).StatusCode);
    }
}
