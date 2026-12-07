using System.Text;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Security;

public static class LedgerKeyConfiguration
{
    public static string Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        string? material = configuration["Security:LedgerEncryptionKey"];
        if (material is null && environment.IsDevelopment()) material = configuration.GetConnectionString("Postgres");
        Validate(material, requireStrongPrimary: !environment.IsDevelopment());
        return material!;
    }

    public static void Validate([NotNull] string? material, bool requireStrongPrimary)
    {
        var ring = material?.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        // Keep historical secondary passphrases decryptable. Only the first key encrypts new payloads.
        if (material is null || ring.Length == 0 || ring.Any(k => k.Any(char.IsControl))
            || requireStrongPrimary && (Encoding.UTF8.GetByteCount(ring[0]) < 32 || ring[0].Distinct().Count() < 8))
            throw new OptionsValidationException("Security", typeof(LedgerKeyConfiguration),
                ["A persistent ledger key ring with a strong primary key (at least 32 UTF-8 bytes) is required. Key material is never included in diagnostics."]);
    }
}

public sealed class LedgerKeyStartupValidation(IConfiguration configuration, IHostEnvironment environment) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) _ = LedgerKeyConfiguration.Resolve(configuration, environment);
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
