// ============================================================================
// WorkspaceCloudAuthorization.cs — Institutional Cloud & Synthetic Fixture Gate
//
// Enforces institutional approval before sending clinical workspace notes to
// Microsoft Foundry in the cloud. Includes SyntheticWorkspaceManifest, which
// loads the embedded SHA-256-verified 15-patient fictional fixture so local
// development/demo environments can test Foundry without real patient PHI.
// ============================================================================
using System.Text.Json;
using Apollo.Backend.Emr;
using Apollo.Backend.Security;

namespace Apollo.Backend.Workspace;

/// <summary>Content-addressed, compiled allowlist of the fictional 15-patient development fixture.</summary>
public static class SyntheticWorkspaceManifest
{
    public const string DatasetId = "apollo-synthetic-workspace-15-v1";
    public const string ResourceName = "Apollo.Backend.Workspace.synthetic-workspace-15-v1.json";
    private static readonly Lazy<Dictionary<(string Uhid, string Op, string Note), RecommendationSnapshot>> Records = new(Load);

    // Loads and verifies the embedded synthetic fixture JSON once, validating dataset ID,
    // synthetic-only markers, and per-encounter source hashes on load.
    private static Dictionary<(string, string, string), RecommendationSnapshot> Load()
    {
        using var stream = typeof(SyntheticWorkspaceManifest).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Synthetic workspace manifest is missing.");
        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        if (root.GetProperty("datasetId").GetString() != DatasetId || !root.GetProperty("syntheticOnly").GetBoolean())
            throw new InvalidOperationException("Invalid synthetic workspace manifest.");
        var records = new Dictionary<(string, string, string), RecommendationSnapshot>();
        foreach (var patient in root.GetProperty("patients").EnumerateArray())
        {
            if (!patient.GetProperty("synthetic").GetBoolean()) throw new InvalidOperationException("Non-synthetic manifest entry.");
            string uhid = patient.GetProperty("uhid").GetString()!;
            foreach (var note in patient.GetProperty("encounters").EnumerateArray())
            {
                string text = note.GetProperty("recommendations").GetString()!;
                string hash = EmrHash.Text(text);
                if (hash != note.GetProperty("sourceHash").GetString()) throw new InvalidOperationException("Synthetic manifest hash mismatch.");
                var snapshot = new RecommendationSnapshot(uhid, note.GetProperty("opNumber").GetString()!,
                    note.GetProperty("opNoteId").GetString()!, note.GetProperty("visitDate").GetDateTimeOffset(), text, hash, hash);
                records.Add((snapshot.Uhid, snapshot.OpNumber, snapshot.OpNoteId), snapshot);
            }
        }
        return records;
    }

    // Returns true only when the live snapshot exactly matches an embedded synthetic encounter.
    public static bool Matches(RecommendationSnapshot source) =>
        Records.Value.TryGetValue((source.Uhid, source.OpNumber, source.OpNoteId), out var expected)
        && source.VisitDate == expected.VisitDate && source.Recommendations == expected.Recommendations
        && source.SourceHash == expected.SourceHash && source.SourceVersion == expected.SourceVersion;
}

// Gatekeeper deciding whether a loaded workspace note may be sent to cloud inference.
public static class WorkspaceCloudAuthorization
{
    // Grants cloud processing if institutional approval + reference are configured, or if
    // running in demo mode with explicit opt-in flags and a manifest-verified synthetic note.
    public static bool Allows(RecommendationSnapshot source, IConfiguration config, IHostEnvironment environment)
    {
        if (config.GetValue("ClinicalWorkspace:CloudProcessingApproved", false)
            && !string.IsNullOrWhiteSpace(config["ClinicalWorkspace:CloudApprovalReference"])) return true;

        // Narrow Development exception for exactly the database-verified synthetic fixture.
        // PHI screening, explicit submission, Foundry-only routing and the inference ledger remain mandatory.
        return ClinicalApiSecurity.IsDemo(config, environment)
            && config.GetValue("ClinicalWorkspace:AllowVerifiedSyntheticFoundry", false)
            && config.GetValue("Security:SyntheticData:AllowExternalFoundryForVerifiedSynthetic", false)
            && source.VerifiedSyntheticDatasetId == SyntheticWorkspaceManifest.DatasetId
            && SyntheticWorkspaceManifest.Matches(source);
    }
}
