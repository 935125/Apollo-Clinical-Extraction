// Centralizes PostgreSQL connection string hardening: enforces TLS VerifyFull for non-loopback hosts,
// rejects custom CA bundles or Trust Server Certificate overrides, and caps pool/timeout limits.
using System.Net;
using System.Text.RegularExpressions;
using Npgsql;

namespace Apollo.Backend.Configuration;

/// <summary>
/// Enforces platform-default TLS without custom certificate validation callbacks or custom CA bundle loading.
/// Production requires standard OS-verified <see cref="SslMode.VerifyFull"/>; Development may explicitly disable
/// certificate verification via <see cref="SslMode.Require"/>.
/// </summary>
public static class PostgresConnectionPolicy
{
    // Rejects any raw connection string attempting to bypass server certificate validation.
    private static readonly Regex DisallowedTrustServerCertificate = new(
        @"(^|;)\s*trust\s*server\s*certificate\s*=",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Allows opting down to SslMode.Require only in Development when explicitly enabled in configuration.
    public static bool DisableCertificateVerificationInDevelopment(IConfiguration configuration, IHostEnvironment? environment) =>
        environment?.IsDevelopment() == true
        && configuration.GetValue("ClinicalWorkspace:DisableCertificateVerificationInDevelopment", false);

    // Normalizes a PostgreSQL connection string under strict default TLS verification rules.
    public static string Normalize(string connectionString) => Normalize(connectionString, disableCertificateVerificationInDevelopment: false);

    // Validates TLS requirements for remote hosts and clamps sensitive logging, pooling, and timeout settings.
    public static string Normalize(string connectionString, bool disableCertificateVerificationInDevelopment)
    {
        if (DisallowedTrustServerCertificate.IsMatch(connectionString ?? string.Empty))
            throw new InvalidOperationException("PostgreSQL connections must not use Trust Server Certificate.");

        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (!string.IsNullOrWhiteSpace(settings.RootCertificate))
            throw new InvalidOperationException("Custom CA bundle loading (Root Certificate) is not supported by this application.");

        // Loopback connections may omit TLS; all remote hosts require OS-verified VerifyFull unless dev opt-out is set.
        bool loopback = string.Equals(settings.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(settings.Host, out var address) && IPAddress.IsLoopback(address));
        if (!loopback)
        {
            if (disableCertificateVerificationInDevelopment)
                settings.SslMode = SslMode.Require;
            else if (settings.SslMode != SslMode.VerifyFull)
                throw new InvalidOperationException("Remote PostgreSQL connections require SSL Mode=VerifyFull with standard OS trust-store verification.");
        }

        // Suppress SQL parameter/detail leakage in exceptions and cap pool size and timeouts to protect shared DB resources.
        settings.IncludeErrorDetail = false;
        settings.LogParameters = false;
        settings.PersistSecurityInfo = false;
        settings.MaxPoolSize = Math.Min(settings.MaxPoolSize, 64);
        if (settings.Timeout == 0 || settings.Timeout > 15) settings.Timeout = 15;
        if (settings.CommandTimeout == 0 || settings.CommandTimeout > 30) settings.CommandTimeout = 30;
        return settings.ConnectionString;
    }
}
