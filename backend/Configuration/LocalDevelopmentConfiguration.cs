// Loads optional local Development environment defaults (.env file and bundled Azure CLI PATH)
// at a lower configuration precedence than User Secrets, OS environment variables, and CLI arguments.
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;

namespace Apollo.Backend.Configuration;

// Extension helpers that bootstrap local-only developer tooling and .env defaults.
public static class LocalDevelopmentConfiguration
{
    // No-op outside Development; prepends local Apollo Azure CLI tools to PATH and inserts parsed .env
    // entries into IConfiguration beneath User Secrets and process environment variables.
    public static void AddLocalDevelopmentDefaults(this WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment()) return;
        // Prepend the optional locally provisioned Azure CLI bin directory when present on disk.
        string apolloAz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ApolloTools", "AzureCLI", "bin");
        if (Directory.Exists(apolloAz))
        {
            string currentPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            if (!currentPath.Contains(apolloAz, StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable("PATH", apolloAz + Path.PathSeparator + currentPath);
            }
        }
        // Probe repo root, content root, and current working directory for a local .env file.
        string path = Path.Combine(builder.Environment.ContentRootPath, "..", ".env");
        if (!File.Exists(path)) path = Path.Combine(builder.Environment.ContentRootPath, ".env");
        if (!File.Exists(path)) path = Path.Combine(Directory.GetCurrentDirectory(), ".env");
        if (!File.Exists(path)) return;
        var values = new Dictionary<string, string?>();
        foreach (string line in File.ReadLines(path))
        {
            string text = line.Trim(); int equals = text.IndexOf('=');
            if (text.StartsWith('#') || equals <= 0) continue;
            string value = text[(equals + 1)..].Trim();
            // Strip matching surrounding single or double quotes and convert "__" hierarchy separators to ":".
            if (value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\'')) value = value[1..^1];
            values[text[..equals].Trim().Replace("__", ":")] = value;
        }
        // Local file is a Development default, below User Secrets, real environment and CLI.
        int index = builder.Configuration.Sources.ToList().FindIndex(s => s is JsonConfigurationSource j && j.Path == "secrets.json" ||
            s is EnvironmentVariablesConfigurationSource e && string.IsNullOrEmpty(e.Prefix));
        builder.Configuration.Sources.Insert(index < 0 ? builder.Configuration.Sources.Count : index, new MemoryConfigurationSource { InitialData = values });
    }
}
