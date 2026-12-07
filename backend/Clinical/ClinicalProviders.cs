// Configuration options, structured provider candidate DTOs, strict JSON schema validation,
// and provider abstraction contracts for Microsoft Foundry clinical extraction.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using Apollo.Backend.Models;
using Json.Schema;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Pipeline-level runtime settings including provider selection, validation mode,
/// synthetic diagnostic capture, retry caps, and operational kill switches.
/// </summary>
public sealed class ExtractionOptions
{
    public const string SectionName = "Extraction";
    public string Provider { get; set; } = "MicrosoftFoundry";
    /// <summary>
    /// Disabled by default for patient data governance. When enabled strictly for synthetic test runs,
    /// preserves stage-by-stage extraction trace artifacts including raw structured model output.
    /// </summary>
    public bool EnableSyntheticDiagnosticCapture { get; set; } = false;
    public string? SyntheticDiagnosticOutputDirectory { get; set; }
    /// <summary>
    /// Stage 16 controlled validation switch for EMR pipeline: "FactLevelResilient" (default, enforces all
    /// attribute/relationship/assertion/temporal safety invariants while quarantining unsupported optional fields)
    /// or "Strict" (all-or-nothing rejection). Unsafe attribute-bypassing resilience is permanently prohibited.
    /// </summary>
    public string ValidationMode { get; set; } = "FactLevelResilient";
    public int MaxFoundryCallsPerJob { get; set; } = 1;
    public int LedgerLeaseSeconds { get; set; } = 180;
    /// <summary>Operational kill switch: pauses all new extraction processing (returns 503) while retaining signed EMR notes in outbox.</summary>
    public bool PauseAllExtractions { get; set; } = false;
    /// <summary>Operational kill switch: disables outbound Microsoft Foundry cloud calls immediately without restarting unrelated hospital services.</summary>
    public bool DisableCloudInference { get; set; } = false;

}

/// <summary>
/// Connection, authentication, timeout, retry, and circuit-breaker configuration for Microsoft Foundry.
/// </summary>
public sealed class FoundryOptions
{
    public const string SectionName = "Foundry";
    public string? Endpoint { get; set; }
    public string? DeploymentName { get; set; }
    public string? Deployment { get; set; }
    public string? TargetModel { get; set; }
    public string? AuthenticationMode { get; set; }
    public string Authentication { get; set; } = "EntraId";
    public string? ApiKey { get; set; }
    public double TimeoutSeconds { get; set; } = 90;
    public int MaxRetries { get; set; } = 2;
    public int MaxEvidenceRepairRetries { get; set; } = 0;
    public int RetryBaseDelayMs { get; set; } = 250;
    public int MaxCompletionTokens { get; set; } = 16000;
    public int CircuitFailureThreshold { get; set; } = 5;
    public int CircuitBreakSeconds { get; set; } = 30;
    public string TokenScope { get; set; } = "https://ai.azure.com/.default";
    public string? ManagedIdentityClientId { get; set; }

    public string? EffectiveDeployment =>
        !string.IsNullOrWhiteSpace(DeploymentName) ? DeploymentName : Deployment;

    public string EffectiveAuthenticationMode =>
        !string.IsNullOrWhiteSpace(AuthenticationMode) ? AuthenticationMode : Authentication;
}

// The provider returns clinical fields only. IDs, verification, terminology and
// persistence metadata always belong to .NET. Every nullable member is required
// in the strict schema and must be JSON null when it is not documented.
public record CandidateEvidence(string Quote, int Occurrence);
public record CandidateMedication(string Name, string? Strength, string? Dose, string? DoseUnit,
    string? Route, string? Frequency, string? Duration, string? Formulation,
    string? Instructions, string Action, string AssertionStatus, CandidateEvidence Evidence);
public record CandidateInvestigation(string Name, string? Timing, string? Specimen,
    string AssertionStatus, string Status, CandidateEvidence Evidence);
public record CandidateFollowUp(string Instruction, string? Timing, string? Reason, List<string> DocumentsToBring,
    string? Specialty, bool Conditional, string? Condition, CandidateEvidence Evidence);
public record CandidateCareAdvice(string Category, string Instruction, string? Frequency, string? Duration,
    string? Goal, string? Condition, CandidateEvidence Evidence);
public record CandidateOtherRecommendation(string Instruction, string Subcategory, string? Timing,
    string? Condition, CandidateEvidence Evidence);
public record ClinicalCandidate(List<CandidateMedication> Medications, List<CandidateInvestigation> Investigations,
    List<CandidateFollowUp>? FollowUps = null, List<CandidateCareAdvice>? CareAdvice = null,
    List<CandidateOtherRecommendation>? OtherRecommendations = null);

/// <summary>
/// Validates and deserializes raw JSON returned by the LLM extraction provider against the strict
/// exported JSON schema and allowlisted clinical enumeration values.
/// </summary>
public static class ClinicalCandidateJson
{
    private static readonly Lazy<JsonSchema> ResponseSchema = new(() => JsonSchema.FromText(Schema!.ToJsonString()));

    /// <summary>
    /// Parses a live provider JSON payload, enforcing full JSON Schema compliance and rejecting
    /// unrecognized medication actions, assertion statuses, or recommendation categories.
    /// </summary>
    public static ClinicalCandidate ParseLive(string json)
    {
        var node = JsonNode.Parse(json) ?? throw new JsonException("Empty provider document.");
        if (!ResponseSchema.Value.Evaluate(node, new EvaluationOptions { OutputFormat = OutputFormat.Flag }).IsValid)
            throw new JsonException("Provider document does not match the extraction schema.");
        var candidate=JsonSerializer.Deserialize<ClinicalCandidate>(json, Options) ?? throw new JsonException("Empty provider candidate.");
        // Resilient grounding may reconcile known assertions with source evidence, but unsupported wire values are invalid output.
        if(candidate.Medications.Any(m=>m.Action is not ("start" or "continue" or "hold" or "stop" or "increase" or "decrease" or "allergy" or "none")
            || m.AssertionStatus is not ("new_order" or "current_medication" or "held" or "discontinued" or "conditional" or "historical" or "allergy" or "uncertain" or "negated"))
            || candidate.Investigations.Any(i=>i.AssertionStatus is not ("new_order" or "conditional" or "historical" or "uncertain" or "negated") || i.Status is not ("preliminary" or "final" or "unknown"))
            || candidate.CareAdvice!.Any(c=>!RecommendationEvidenceValidator.SupportsCareCategory(c.Category))
            || candidate.OtherRecommendations!.Any(o=>!RecommendationEvidenceValidator.SupportsOtherSubcategory(o.Subcategory)))
            throw new JsonException("Unsupported provider value.");
        return candidate;
    }
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public static readonly JsonNode Schema = Options.GetJsonSchemaAsNode(typeof(ClinicalCandidate),
        new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (_, node) =>
            {
                if (node is JsonObject obj && obj["properties"] is JsonObject properties)
                {
                    foreach (var property in properties)
                        if (property.Value is JsonObject definition) definition.Remove("default");
                    // Live v2 responses always contain arrays. Optional constructor arguments retain v1 ledger compatibility.
                    foreach (string name in new[] { "followUps", "careAdvice", "otherRecommendations" })
                        if (properties[name] is JsonObject array) array["type"] = "array";
                    obj["additionalProperties"] = false;
                    obj["required"] = new JsonArray(properties.Select(p => (JsonNode?)JsonValue.Create(p.Key)).ToArray());
                }
                return node;
            }
        });
}

public record FoundryExtraction(ClinicalCandidate Candidate, ProviderAttemptDto Attempt, string? RawStructuredContent = null);
/// <summary>
/// Contract for invoking the structured clinical extraction provider and optional diagnostic-guided repair.
/// </summary>
public interface IFoundryClinicalExtractor
{
    Task<FoundryExtraction> ExtractAsync(string source, CancellationToken ct);
    Task<FoundryExtraction> RepairAsync(
        string source,
        string priorStructuredJson,
        ClinicalValidationDiagnosticDto diagnostic,
        CancellationToken ct) => ExtractAsync(source, ct);
}
public sealed class FoundryAttemptException(string reason, ProviderAttemptDto attempt, bool operatorFault = false, bool outcomeUnknown = false)
    : Exception(reason)
{
    public string Reason { get; } = reason;
    public ProviderAttemptDto Attempt { get; } = attempt;
    public bool OperatorFault { get; } = operatorFault;
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}
public class ClinicalExtractionException(string code, int status, string safeMessage) : Exception(safeMessage)
{
    public ExtractionFailureProvenance? Routing { get; init; }
    public string Code { get; } = code;
    public int Status { get; } = status;
}
public sealed class PersistenceFailureException() : ClinicalExtractionException(
    "PERSISTENCE_FAILED", 503, "The extraction could not be saved. Your source note is retained.");
