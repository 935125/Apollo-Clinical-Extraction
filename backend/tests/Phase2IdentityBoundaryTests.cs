using System.Net;

namespace Apollo.Backend.Tests;

public sealed class Phase2IdentityBoundaryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StandardProductionJwtHandler_DeniesMissingSigningKeysAndFutureNotBefore(bool missingKeys)
    {
        using var factory = new SecureApiFactory { EnvironmentName = "Production", NoSigningKeys = missingKeys,
            IdentityConfiguration = new() { ["Security:LedgerEncryptionKey"] = "synthetic-strong-phase2-test-only-key-1234567890" } };
        using var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", SecureApiFactory.Token("Doctor", notYetValid: !missingKeys));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/emr/auth/me")).StatusCode);
    }
}
