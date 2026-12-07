// Verifies SHA-256 integrity of local model/terminology artifacts against a JSON manifest,
// guarding against tampering and directory traversal escapes before artifacts are loaded.
using System.Security.Cryptography;
using System.Text.Json;

namespace Apollo.Backend.Security;

// Raised when an artifact manifest is missing, malformed, escapes its root directory, or fails SHA-256 checks.
public class ArtifactChecksumException : Exception
{
    public ArtifactChecksumException(string message) : base(message) { }
    public ArtifactChecksumException(string message, Exception inner) : base(message, inner) { }
}

// Computes and validates lowercase hex SHA-256 digests for files declared in an artifact manifest.
public class ArtifactChecksumVerifier
{
    // Streams the target file to compute its lowercase SHA-256 hex digest without buffering the whole file in memory.
    public static string ComputeSha256(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Artifact file not found: {filePath}", filePath);
        }

        using var stream = File.OpenRead(filePath);
        var hashBytes = SHA256.HashData(stream);
        return Convert.ToHexStringLower(hashBytes);
    }

    // Validates every entry under the manifest's "files" map against on-disk SHA-256 digests and aggregates all failures.
    public static Dictionary<string, string> VerifyManifest(string manifestPath, bool allowMissing = false)
    {
        if (!File.Exists(manifestPath))
        {
            throw new ArtifactChecksumException($"Artifact manifest not found: {manifestPath}");
        }

        string baseDir = Path.GetDirectoryName(Path.GetFullPath(manifestPath)) ?? "";
        string jsonContent = File.ReadAllText(manifestPath);

        using var doc = JsonDocument.Parse(jsonContent);
        var root = doc.RootElement;

        if (!root.TryGetProperty("files", out var filesProp) || filesProp.ValueKind != JsonValueKind.Object)
        {
            throw new ArtifactChecksumException("Manifest must declare a non-empty 'files' object mapping.");
        }

        var verified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<string>();

        foreach (var prop in filesProp.EnumerateObject())
        {
            string relPath = prop.Name.Replace('\\', '/');
            string expectedDigest;

            // Support either a bare digest string or an object with a "sha256" property (with optional "sha256:" prefix).
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                expectedDigest = prop.Value.GetString()!.ToLowerInvariant();
            }
            else if (prop.Value.ValueKind == JsonValueKind.Object && prop.Value.TryGetProperty("sha256", out var shaProp))
            {
                expectedDigest = shaProp.GetString()!.ToLowerInvariant();
            }
            else
            {
                failures.Add($"{relPath}: invalid digest specification in manifest");
                continue;
            }

            expectedDigest = expectedDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                ? expectedDigest[7..]
                : expectedDigest;

            // Resolve canonical full paths to block "../" traversal outside the manifest's base directory.
            string baseDirWithSep = baseDir.EndsWith(Path.DirectorySeparatorChar) ? baseDir : baseDir + Path.DirectorySeparatorChar;
            string fullTarget = Path.GetFullPath(Path.Combine(baseDir, relPath));
            if (!fullTarget.StartsWith(baseDirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"{relPath}: path escapes artifact directory");
                continue;
            }

            if (!File.Exists(fullTarget))
            {
                if (!allowMissing)
                {
                    failures.Add($"{relPath}: file missing on disk");
                }
                continue;
            }

            string actualDigest = ComputeSha256(fullTarget);
            if (!string.Equals(expectedDigest, actualDigest, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"{relPath}: SHA-256 mismatch (expected {expectedDigest}, got {actualDigest})");
            }
            else
            {
                verified[relPath] = actualDigest;
            }
        }

        if (failures.Count > 0)
        {
            throw new ArtifactChecksumException("Artifact verification failed:\n" + string.Join("\n", failures));
        }

        return verified;
    }

}
