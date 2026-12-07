// Configuration-only diagnostics, ASP.NET Core health check, and startup fail-fast validator
// for Microsoft Foundry extraction settings (never issues live inference or token requests).
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Builds PHI-free configuration readiness snapshots and validates provider configuration errors.
/// </summary>
public static class ProviderDiagnostics
{
    public static object Snapshot(IConfiguration config, IHostEnvironment environment, ExtractionOptions? extraction = null, FoundryOptions? foundry = null)
    {
        extraction ??= config.GetSection("Extraction").Get<ExtractionOptions>() ?? new();
        foundry ??= config.GetSection("Foundry").Get<FoundryOptions>() ?? new();
        string? error = Error(extraction, foundry);
        string? source = (config as IConfigurationRoot)?.Providers.Reverse().FirstOrDefault(p => p.TryGet("Extraction:Provider", out _))?.GetType().Name;
        var wb = Workspace.ClinicalExtractionWriteBackService.Capabilities(config);
        return new { environment = environment.EnvironmentName, requestedPrimaryProvider = extraction.Provider,
            foundryDeployment = foundry.EffectiveDeployment, targetModel = foundry.TargetModel,
            authenticationMode = foundry.EffectiveAuthenticationMode, configurationError = error,
            configurationReady = error == null, providerConfigurationSource = source,
            writeBack = new { enabled = wb.WriteBackEnabledFlag, eligible = wb.SafeWriteBackEligible, procedure = wb.ConfiguredProcedure, blockReason = wb.BlockReason },
            readinessScope = "Configuration only; no provider request or token acquisition", extractionInferenceExecuted = false };
    }
    public static string? Error(ExtractionOptions extraction, FoundryOptions foundry) =>
        string.Equals(extraction.Provider, "MicrosoftFoundry", StringComparison.OrdinalIgnoreCase) ? ProviderRoutingPolicy.ConfigurationFault(foundry) : "EXTRACTION_PROVIDER_INVALID";
}

/// <summary>
/// Health check that verifies Microsoft Foundry configuration syntax without making external network calls.
/// </summary>
public sealed class ProviderConfigurationHealthCheck(IOptions<ExtractionOptions> extraction, IOptions<FoundryOptions> foundry) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        string? error = ProviderDiagnostics.Error(extraction.Value, foundry.Value);
        return Task.FromResult(error == null ? HealthCheckResult.Healthy("Provider configuration valid; external authorization not probed")
            : HealthCheckResult.Unhealthy(error));
    }
}

/// <summary>
/// Hosted startup service that fails fast during boot if required Microsoft Foundry configuration is invalid.
/// </summary>
public sealed class ProviderStartupDiagnostics(IHostEnvironment environment, IOptions<ExtractionOptions> extraction,
    IOptions<FoundryOptions> foundry, ILogger<ProviderStartupDiagnostics> logger) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        string? error = ProviderDiagnostics.Error(extraction.Value, foundry.Value);
        if (error != null)
        {
            logger.LogCritical("Required Microsoft Foundry configuration is invalid: {Code}", error);
            throw new OptionsValidationException(FoundryOptions.SectionName, typeof(FoundryOptions), [error]);
        }
        logger.LogInformation("Extraction configuration: environment {Environment}; provider MicrosoftFoundry; configuration {ConfigurationStatus}",
            environment.EnvironmentName, error ?? "valid_not_live_verified");
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
