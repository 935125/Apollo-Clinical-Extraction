// Provider configuration validation policy, HTTP error classification, thread-safe circuit breaker,
// and AsyncLocal correlation context for Microsoft Foundry clinical extraction requests.
using Apollo.Backend.Models;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Centralizes Foundry configuration fault detection, transient failure classification,
/// and standardized HTTP error translation for rejected provider attempts.
/// </summary>
public static class ProviderRoutingPolicy
{
    /// <summary>
    /// Returns true for transient provider failure codes eligible to trip the circuit breaker.
    /// </summary>
    public static bool IsTransient(string reason) => reason is "AZURE_TIMEOUT" or "AZURE_UNREACHABLE" or "AZURE_UNAVAILABLE" or "AZURE_RATE_LIMITED" or "AZURE_CIRCUIT_OPEN";
    /// <summary>
    /// Validates Foundry endpoint host allowlist, HTTPS scheme, deployment/model names, timeout/token bounds,
    /// and authentication settings, returning a fault code or null when valid.
    /// </summary>
    public static string? ConfigurationFault(FoundryOptions options)
    {
        if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !(uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            !(uri.AbsolutePath.TrimEnd('/') is "" or "/openai/v1") || string.IsNullOrWhiteSpace(options.EffectiveDeployment) ||
            string.IsNullOrWhiteSpace(options.TargetModel) ||
            !double.IsFinite(options.TimeoutSeconds) || options.TimeoutSeconds <= 0 || options.TimeoutSeconds > 300 ||
            options.MaxCompletionTokens is < 256 or > 64000)
            return "AZURE_NOT_CONFIGURED";
        string mode = options.EffectiveAuthenticationMode;
        if (mode.Equals("ApiKey", StringComparison.OrdinalIgnoreCase)) return string.IsNullOrWhiteSpace(options.ApiKey) ? "AZURE_CREDENTIALS_MISSING" : null;
        return mode.Equals("Entra", StringComparison.OrdinalIgnoreCase) || mode.Equals("EntraId", StringComparison.OrdinalIgnoreCase)
            ? null : "AZURE_AUTHENTICATION_INVALID";
    }
    /// <summary>
    /// Converts a <see cref="FoundryAttemptException"/> into a client-safe <see cref="ClinicalExtractionException"/>
    /// with appropriate 422 or 503 status code and routing provenance.
    /// </summary>
    public static ClinicalExtractionException Reject(FoundryAttemptException failure, ClinicalValidationDiagnosticDto? diagnostic = null) => new(failure.Reason,
        failure.Reason is "AZURE_INVALID_EVIDENCE" or "AZURE_UNUSABLE_JSON" or "AZURE_TRUNCATED" or "AZURE_CONTEXT_LIMIT" ? 422 : 503,
        failure.Reason == "AZURE_INVALID_EVIDENCE"
            ? "Extraction evidence was rejected. Clinical review is required."
            : $"Microsoft Foundry could not complete ({failure.Reason}). No extraction was accepted.")
        { Routing = new("MicrosoftFoundry", [failure.Attempt], false, failure.Reason, "failed_requires_review", diagnostic) };
}

/// <summary>
/// Thread-safe consecutive-failure circuit breaker with half-open single-probe recovery for Foundry calls.
/// </summary>
public sealed class FoundryCircuitBreaker(TimeProvider clock)
{
    private readonly object gate = new();
    private int failures;
    private DateTimeOffset until;
    private bool probe;
    public bool Enter(FoundryOptions options)
    {
        if (options.CircuitFailureThreshold <= 0) return true;
        lock (gate)
        {
            if (until == default) return true;
            if (clock.GetUtcNow() < until || probe) return false;
            probe = true; return true;
        }
    }
    public void Success() { lock (gate) { failures = 0; until = default; probe = false; } }
    public void TransientFailure(FoundryOptions options)
    {
        lock (gate)
        {
            probe = false;
            if (options.CircuitFailureThreshold > 0 && ++failures >= options.CircuitFailureThreshold)
                until = clock.GetUtcNow().AddSeconds(Math.Clamp(options.CircuitBreakSeconds, 1, 300));
        }
    }
}

/// <summary>
/// Ambient AsyncLocal carrier propagating the request correlation ID into outbound Foundry HTTP calls.
/// </summary>
public static class FoundryInvocationContext
{
    private static readonly AsyncLocal<string?> Current = new();
    public static string? CorrelationId => Current.Value;
    public static IDisposable Begin(string correlationId)
    {
        string? prior = Current.Value; Current.Value = correlationId; return new Scope(prior);
    }
    private sealed class Scope(string? prior) : IDisposable { public void Dispose() => Current.Value = prior; }
}
