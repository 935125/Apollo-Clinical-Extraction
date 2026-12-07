// ============================================================================
// ClinicalExportFormats.cs — Multi-Format Clinical Export Renderer & Validators
//
// Renders a canonical ClinicalExportDocument into compact JSON, full audit JSON,
// HL7 FHIR R4 Bundle JSON, or Excel-safe CSV. Every output path first validates
// cross-field consistency and JSON Schema compliance, then performs format-specific
// self-verification (compact schema + span checks, Firely FHIR R4 model & reference
// validation, and TextFieldParser CSV round-trip checks) before returning bytes.
// ============================================================================
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Hl7.Fhir.Validation;
using Json.Schema;

namespace Apollo.Backend.Exports;

public sealed record ExportFile(byte[] Bytes, string ContentType, string Extension);
public sealed class ExportSizeLimitException : Exception;

public static class ClinicalExportFormats
{
    // Lazily loads the embedded versioned JSON Schemas for canonical audit JSON and compact JSON.
    private static readonly Lazy<JsonSchema> Schema = new(() => {
        using var stream = typeof(ClinicalExportFormats).Assembly.GetManifestResourceStream("Apollo.Backend.contracts.exports.clinical-extraction.export.v1.schema.json")
            ?? throw new InvalidOperationException("Missing export schema.");
        using var reader = new StreamReader(stream); return JsonSchema.FromText(reader.ReadToEnd());
    });
    private static readonly Lazy<JsonSchema> CompactSchema = new(() => {
        using var stream = typeof(ClinicalExportFormats).Assembly.GetManifestResourceStream("Apollo.Backend.contracts.exports.clinical-extraction.compact.v1.schema.json")
            ?? throw new InvalidOperationException("Missing compact export schema.");
        using var reader = new StreamReader(stream); return JsonSchema.FromText(reader.ReadToEnd());
    });
    // Evaluates a JSON node against the canonical apollo.clinical-extraction.export.v1 schema.
    public static void ValidateJson(JsonNode document)
    {
        if (!Schema.Value.Evaluate(document, new EvaluationOptions { OutputFormat = OutputFormat.Flag, RequireFormatValidation = true }).IsValid)
            throw new InvalidOperationException("Export JSON did not pass its versioned schema.");
    }
    // Evaluates a JSON node against the compact apollo.clinical.compact.v1 schema.
    public static void ValidateCompactJson(JsonNode document)
    {
        if (!CompactSchema.Value.Evaluate(document, new EvaluationOptions { OutputFormat = OutputFormat.Flag, RequireFormatValidation = true }).IsValid)
            throw new InvalidOperationException("Compact export JSON did not pass its versioned schema.");
    }
    // Builds and schema-validates a compact export projection linked by SHA-256 to its canonical audit bytes.
    public static CompactClinicalExportDocument BuildCompact(ClinicalExportDocument document, out byte[] auditBytes)
    {
        ValidateConsistency(document);
        var canonical = JsonSerializer.SerializeToNode(document, ClinicalExportProjection.Json)!;
        ValidateJson(canonical);
        auditBytes = JsonSerializer.SerializeToUtf8Bytes(document, ClinicalExportProjection.Json);
        string auditSha = Convert.ToHexString(SHA256.HashData(auditBytes)).ToLowerInvariant();
        var compact = CompactClinicalExportProjection.Build(document, auditSha);
        CompactClinicalExportProjection.ValidateConsistency(compact, document);
        var compactNode = JsonSerializer.SerializeToNode(compact, ClinicalExportProjection.Json)!;
        ValidateCompactJson(compactNode);
        return compact;
    }
    // Entry point for rendering any supported export format ("json"/"compact-json", "audit-json", "fhir", "csv")
    // while enforcing canonical validation and maximum payload byte limits.
    public static ExportFile Render(ClinicalExportDocument document, string format, int maxBytes = 32*1024*1024)
    {
        ValidateConsistency(document);
        var canonical = JsonSerializer.SerializeToNode(document, ClinicalExportProjection.Json)!;
        ValidateJson(canonical); // All representations share the same validated, authorized fact projection.
        if (Encoding.UTF8.GetByteCount(canonical.ToJsonString()) > maxBytes) throw new ExportSizeLimitException();
        ExportFile file;
        if (format is "json" or "compact-json")
        {
            byte[] auditBytes = JsonSerializer.SerializeToUtf8Bytes(document, ClinicalExportProjection.Json);
            string auditSha = Convert.ToHexString(SHA256.HashData(auditBytes)).ToLowerInvariant();
            var compact = CompactClinicalExportProjection.Build(document, auditSha);
            CompactClinicalExportProjection.ValidateConsistency(compact, document);
            var compactNode = JsonSerializer.SerializeToNode(compact, ClinicalExportProjection.Json)!;
            ValidateCompactJson(compactNode);
            file = new(JsonSerializer.SerializeToUtf8Bytes(compact, ClinicalExportProjection.Json), "application/json; charset=utf-8", "json");
        }
        else if (format == "audit-json")
        {
            file = new(JsonSerializer.SerializeToUtf8Bytes(document, ClinicalExportProjection.Json), "application/json; charset=utf-8", "audit.json");
        }
        else
        {
            file = format switch {
                "fhir" => new(Fhir(document),"application/fhir+json; charset=utf-8","fhir.json"),
                "csv" => new ExportFile(Csv(document,maxBytes),"text/csv; charset=utf-8","csv"),
                _ => throw new ArgumentException("Unsupported export format.")
            };
        }
        if (file.Bytes.Length > maxBytes) throw new ExportSizeLimitException();
        return file;
    }
    // Verifies internal invariants across source binding, category counts, unique entity IDs,
    // assertion statuses, and persisted evidence offsets before serialization.
    public static void ValidateConsistency(ClinicalExportDocument document)
    {
        if (document.Source != document.Extraction.PersistedProvenance.SourceIdentity) throw new InvalidOperationException("Export source association mismatch.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var category in new[] { ("medications",document.Medications),("investigations",document.Investigations),("followUps",document.FollowUps),("careAdvice",document.CareAdvice),("otherRecommendations",document.OtherRecommendations) })
        {
            if (!document.Completeness.CategoryCounts.TryGetValue(category.Item1,out var count) || count != category.Item2?.Count)
                throw new InvalidOperationException("Export category count mismatch.");
            foreach(var entity in category.Item2 ?? [])
            {
                if (entity.Category != category.Item1 || !ids.Add(entity.Id)) throw new InvalidOperationException("Export entity identity mismatch.");
                var attributes=entity.PersistedAttributes;
                if (attributes.GetProperty("assertionStatus").GetString()!=entity.AssertionStatus) throw new InvalidOperationException("Export assertion mismatch.");
                var evidence=attributes.GetProperty("evidence");
                if (evidence.ValueKind == JsonValueKind.Object && (evidence.GetProperty("quote").GetString()!=entity.Evidence.Quote
                    || evidence.GetProperty("start").Deserialize<int?>()!=entity.Evidence.StartChar || evidence.GetProperty("end").Deserialize<int?>()!=entity.Evidence.EndChar))
                    throw new InvalidOperationException("Export evidence mismatch.");
            }
        }
    }
    public const string ExtensionBase = "https://apollo.example/fhir/StructureDefinition/";
    private static JsonObject Ref(string id) => new() { ["reference"] = "urn:uuid:"+id };
    private static JsonObject Extension(string name, string value) => new() { ["url"] = ExtensionBase+name,["valueString"] = value };
    // Builds a FHIR R4 collection Bundle anchored by Patient, DocumentReference (embedding full canonical JSON),
    // safely mapped clinical resources (MedicationStatement/DiagnosticReport/CarePlan/Basic), and Provenance.
    public static byte[] Fhir(ClinicalExportDocument document)
    {
        string root = document.Extraction.ExtractionId;
        string Id(string label) => ClinicalExportProjection.StableId(root+"|fhir-r4|"+label);
        var entries = new JsonArray();
        void Add(JsonObject resource) => entries.Add(new JsonObject { ["fullUrl"] = "urn:uuid:"+resource["id"]!.GetValue<string>(),["resource"] = resource });
        Add(new() { ["resourceType"]="Patient",["id"]=Id("patient"),["identifier"]=new JsonArray(new JsonObject { ["system"]="https://apollo.example/identifier/uhid",["value"]=document.Source.Uhid }) });
        // No invented encounter dates or statuses. OP and note association live on the source DocumentReference.
        Add(new() { ["resourceType"]="DocumentReference",["id"]=Id("saved-extraction"),["status"]="current",["subject"]=Ref(Id("patient")),
            ["identifier"]=new JsonArray(new JsonObject { ["system"]="https://apollo.example/identifier/extraction",["value"]=root }),
            ["description"]="Machine extraction export; not clinician attestation or an executable order.",
            ["extension"]=new JsonArray(Extension("source-identity",JsonSerializer.Serialize(document.Source,ClinicalExportProjection.Json)),Extension("mapping-limitations","FHIR R4 structural validation and local reference checks only. Not a certified implementation guide. Complete canonical data are attached; unsupported semantic mappings are explicitly retained as extraction assertions.")),
            ["content"]=new JsonArray(new JsonObject { ["attachment"]=new JsonObject { ["contentType"]="application/json",["data"]=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(document,ClinicalExportProjection.Json)),["title"]="Authoritative saved clinical extraction projection" } }) });
        foreach(var entity in document.Entities)
        {
            var resource = new JsonObject { ["id"]=entity.Id,["subject"]=Ref(Id("patient")),
                ["extension"]=new JsonArray(Extension("extraction-entity",JsonSerializer.Serialize(entity,ClinicalExportProjection.Json)),
                    new JsonObject { ["url"]=ExtensionBase+"source-document",["valueReference"]=Ref(Id("saved-extraction")) }) };
            var concept = new JsonObject { ["text"] = entity.Name ?? entity.Instruction ?? entity.Category };
            bool grounded = entity.VerificationStatus == "source_grounded";
            bool medicationSourceVerified = grounded || entity.Evidence.SourceGrounded && entity.ExportFindings.Count == 0 && entity.PersistedVerificationStatus == "Verified";
            if (entity.Category == "medications" && medicationSourceVerified && entity.AssertionStatus is "continued" or "current_medication" or "historical" or "discontinued" or "held")
            {
                resource["resourceType"]="MedicationStatement";
                resource["status"]=entity.AssertionStatus switch { "discontinued"=>"stopped","held"=>"on-hold","historical"=>"unknown",_=>"active" };
                resource["medicationCodeableConcept"]=concept;
                resource["derivedFrom"]=new JsonArray(Ref(Id("saved-extraction")));
                // Text retains duration precision and complex regimens; strength is never populated as administered dose.
                resource["dosage"]=new JsonArray(new JsonObject { ["text"]=entity.Evidence.Quote });
            }
            else if (entity.Category == "investigations" && entity.Evidence.SourceGrounded && entity.OrderIntent == "report_reviewed")
            {
                resource["resourceType"]="DiagnosticReport"; resource["status"]="unknown"; resource["code"]=concept;
                // A reviewed report establishes neither a finding nor its issue date or final status.
            }
            else if (grounded && entity.Category is "followUps" or "careAdvice" or "otherRecommendations"
                && entity.AssertionStatus is "recommended" or "conditional" or "planned" or "new_order")
            {
                resource["resourceType"]="CarePlan"; resource["status"]="draft"; resource["intent"]="proposal";
                resource["description"]=entity.Instruction; resource["category"]=new JsonArray(new JsonObject { ["text"]=entity.Category });
                resource["supportingInfo"]=new JsonArray(Ref(Id("saved-extraction")));
            }
            else
            {
                // This resource describes an extraction assertion requiring interpretation, not a substitute clinical order.
                resource["resourceType"]="Basic"; resource["code"]=new JsonObject { ["text"]="Machine extraction assertion requiring interpretation: "+entity.Category };
                ((JsonArray)resource["extension"]!).Add(Extension("semantic-mapping-limitation","No safe native clinical action/status mapping was established. This resource represents the extraction assertion only; consult canonical data and evidence."));
            }
            Add(resource);
        }
        Add(new() { ["resourceType"]="Provenance",["id"]=Id("export-provenance"),
            ["target"]=new JsonArray(Ref(Id("saved-extraction"))),["recorded"]=document.ExportMetadata.ExportedAt.ToString("O"),
            ["activity"]=new JsonObject { ["text"]="Serialization of persisted extraction; no new inference or clinical approval" },
            ["agent"]=new JsonArray(new JsonObject { ["who"]=new JsonObject { ["display"]="Apollo Clinical Extraction Platform export service" } }),
            ["extension"]=new JsonArray(Extension("executed-provenance",JsonSerializer.Serialize(document.Extraction.PersistedProvenance,ClinicalExportProjection.Json))) });
        var bundle = new JsonObject { ["resourceType"]="Bundle",["id"]=Id("bundle"),["type"]="collection",["timestamp"]=document.ExportMetadata.ExportedAt.ToString("O"),["entry"]=entries };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(bundle,ClinicalExportProjection.Json);
        ValidateFhir(bytes,document);
        return bytes;
    }
    // Deserializes and structurally validates the emitted FHIR R4 Bundle with Firely SDK, checks that
    // all internal urn:uuid references resolve, and verifies 1:1 canonical entity extension parity.
    public static void ValidateFhir(byte[] bytes, ClinicalExportDocument document)
    {
        var options = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);
        var model = JsonSerializer.Deserialize<Bundle>(bytes,options) ?? throw new InvalidOperationException("Invalid R4 bundle.");
        if (model.Validate(ModelInfo.ModelInspector).Count > 0) throw new InvalidOperationException("FHIR R4 structural validation failed.");
        using var json = JsonDocument.Parse(bytes);
        var entries = json.RootElement.GetProperty("entry").EnumerateArray().ToArray();
        var urls = entries.Select(e=>e.GetProperty("fullUrl").GetString()!).ToHashSet(StringComparer.Ordinal);
        if (urls.Count != entries.Length) throw new InvalidOperationException("Duplicate FHIR identity.");
        void Check(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Object) foreach(var property in node.EnumerateObject())
            {
                if (property.Name == "reference" && !urls.Contains(property.Value.GetString()!)) throw new InvalidOperationException("Unresolved FHIR reference.");
                Check(property.Value);
            }
            else if (node.ValueKind == JsonValueKind.Array) foreach(var item in node.EnumerateArray()) Check(item);
        }
        Check(json.RootElement);
        var facts = entries.Select(e=>e.GetProperty("resource")).Where(r=>r.TryGetProperty("extension",out var ex) && ex.EnumerateArray().Any(v=>v.GetProperty("url").GetString()==ExtensionBase+"extraction-entity"))
            .Select(r=>r.GetProperty("extension").EnumerateArray().Single(v=>v.GetProperty("url").GetString()==ExtensionBase+"extraction-entity").GetProperty("valueString").GetString()!).ToArray();
        var expected = document.Entities.Select(e=>JsonSerializer.Serialize(e,ClinicalExportProjection.Json)).Order(StringComparer.Ordinal).ToArray();
        if (!facts.Order(StringComparer.Ordinal).SequenceEqual(expected)) throw new InvalidOperationException("FHIR canonical entity consistency failed.");
    }
    // Neutralizes CSV/Excel formula injection (=, +, -, @, leading control whitespace) by prefixing an apostrophe.
    private static string SpreadsheetValue(string? value)
    {
        value ??= "";
        // Quoting alone does not prevent Excel formulas. Keep original content in escaped canonical JSON too.
        var first = value.AsSpan().TrimStart();
        if (first.Length > 0 && "=+-@".Contains(first[0]) || value.Length > 0 && value[0] is '\t' or '\r' or '\n') value = "'"+value;
        return value;
    }
    public static string CsvCell(string? value) => "\""+SpreadsheetValue(value).Replace("\"","\"\"")+"\"";
    // Serializes entities to UTF-8 BOM CSV with lossless canonical JSON columns and verifies round-trip parsing.
    public static byte[] Csv(ClinicalExportDocument document, int maxBytes = 32*1024*1024)
    {
        string[] columns = ["Extraction ID","UHID","OP Number","Note ID","Category","Entity ID","Entity Name","Instruction","Strength","Dose","Route","Frequency","Duration","Timing","Condition","Assertion Status","Verification Status","Evidence Quote","Source Start","Source End","Source Hash","Source Version","Record Type","Canonical Entity JSON","Export Manifest JSON"];
        var output = new StringBuilder();
        long byteCount = 3; // Excel-compatible UTF-8 BOM.
        void Row(IEnumerable<string?> values)
        {
            var cells=values.Select(CsvCell).ToArray();
            byteCount += cells.Sum(c=>(long)Encoding.UTF8.GetByteCount(c)) + cells.Length - 1 + 2;
            if (byteCount>maxBytes) throw new ExportSizeLimitException();
            output.AppendJoin(',',cells).Append("\r\n");
        }
        Row(columns);
        var manifest = JsonSerializer.SerializeToNode(document,ClinicalExportProjection.Json)!.AsObject();
        // Categories are represented by rows; retain all other metadata, original storage and audit facts losslessly.
        foreach(var name in new[] {"medications","investigations","followUps","careAdvice","otherRecommendations"}) manifest.Remove(name);
        string metadata = manifest.ToJsonString();
        var entities = document.Entities.ToArray();
        for(int index=0;index<entities.Length;index++)
        {
            var e=entities[index];
            Row([document.Extraction.ExtractionId,document.Source.Uhid,document.Source.OpNumber,document.Source.OpNoteId,e.Category,e.Id,e.Name,e.Instruction,e.Strength?.SourceText,e.Dose?.SourceText,e.Route,e.Frequency?.Text,e.Duration?.Text,e.Timing?.Text,e.Condition,e.AssertionStatus,e.VerificationStatus,e.Evidence.Quote,e.Evidence.StartChar?.ToString(System.Globalization.CultureInfo.InvariantCulture),e.Evidence.EndChar?.ToString(System.Globalization.CultureInfo.InvariantCulture),document.Source.SourceHash,document.Source.SourceVersion,"clinical_entity",JsonSerializer.Serialize(e,ClinicalExportProjection.Json),index==0 ? metadata : null]);
        }
        if (entities.Length == 0)
        {
            var empty = new string?[columns.Length]; empty[0]=document.Extraction.ExtractionId; empty[22]="export_metadata"; empty[24]=metadata; Row(empty);
        }
        byte[] bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(output.ToString())).ToArray();
        // Independent framework CSV parser verifies the serialized row identities, evidence and complete canonical records.
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(new StringReader(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')))
            { HasFieldsEnclosedInQuotes=true, TrimWhiteSpace=false };
        parser.SetDelimiters(",");
        if (!(parser.ReadFields() ?? []).SequenceEqual(columns)) throw new InvalidOperationException("CSV header consistency failed.");
        int manifestIndex=0;
        foreach(var entity in entities)
        {
            var row=parser.ReadFields() ?? throw new InvalidOperationException("Missing CSV entity.");
            if (row.Length != columns.Length || row[5]!=entity.Id || row[4]!=entity.Category || row[15]!=SpreadsheetValue(entity.AssertionStatus)
                || row[16]!=entity.VerificationStatus || row[17]!=SpreadsheetValue(entity.Evidence.Quote)
                || row[23]!=JsonSerializer.Serialize(entity,ClinicalExportProjection.Json) || row[24]!=(manifestIndex++==0 ? metadata : ""))
                throw new InvalidOperationException("CSV canonical entity consistency failed.");
        }
        if (entities.Length == 0) { var row=parser.ReadFields(); if (row is null || row[22]!="export_metadata" || row[24]!=metadata) throw new InvalidOperationException("CSV empty manifest missing."); }
        if (!parser.EndOfData) throw new InvalidOperationException("Unexpected CSV rows.");
        return bytes;
    }
}
