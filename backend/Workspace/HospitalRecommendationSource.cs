using System.Data;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Npgsql;

namespace Apollo.Backend.Workspace;

public sealed record OpRecord(string OpNumber, string OpNoteId, DateTimeOffset VisitDate);
public sealed record PatientVisits(string Uhid, IReadOnlyList<OpRecord> Visits);
public sealed record RecommendationSnapshot(string Uhid, string OpNumber, string OpNoteId,
    DateTimeOffset VisitDate, string Recommendations, string SourceHash, string SourceVersion,
    [property: JsonIgnore] string? VerifiedSyntheticDatasetId = null,
    string? SourceSystem = null, string? SourceUpdatedAt = null,
    [property: JsonIgnore] string? SourceStoreIdentity = null,
    [property: JsonIgnore] string? SourceReaderRole = null)
{
    public Apollo.Backend.Models.ClinicalSourceIdentityDto Identity() => new(Uhid,OpNumber,OpNoteId,SourceHash,SourceVersion,SourceSystem,SourceUpdatedAt);
}

public interface IRecommendationSource
{
    Task<PatientVisits?> Search(Guid subject, string uhid, CancellationToken ct);
    Task<RecommendationSnapshot?> Load(Guid subject, string uhid, string opNumber, string opNoteId, CancellationToken ct);
}

/// <summary>
/// No inferred UHID join. The hospital must supply a reviewed access view with columns
/// subject_id (uuid), uhid, opnumber, opnote_id (text), visit_date (timestamptz).
/// One patient entitlement row with NULL OP fields can represent a patient with no visits.
/// The view resolves the hospital's actual UHID/encounter relationship and current entitlement.
/// The source account needs SELECT only. Every transaction is READ ONLY, including schema inspection.
/// </summary>
public sealed class HospitalRecommendationSource(IConfiguration configuration, IHostEnvironment? environment = null) : IRecommendationSource
{
    private static string Identifier(string value) => Regex.IsMatch(value, "^[a-z_][a-z0-9_]*$")
        ? $"\"{value}\"" : throw Unconfigured();
    private static ClinicalExtractionException Unconfigured() => new("HOSPITAL_SOURCE_NOT_VERIFIED", 503,
        "Hospital UHID-to-OP mapping and patient access must be verified before this source can be used.");

    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Transaction, string Schema, string AccessView)> Open(CancellationToken ct)
    {
        if (!configuration.GetValue("ClinicalWorkspace:HospitalMappingVerified", false)) throw Unconfigured();
        string connectionString = configuration.GetConnectionString("HospitalReadOnly") ?? throw Unconfigured();
        string schema = Identifier(configuration["ClinicalWorkspace:SourceSchema"] ?? "wards");
        string accessView = Identifier(configuration["ClinicalWorkspace:AccessView"] ?? "apollo_clinical_access");
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);
            var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            await using var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, tx);
            await readOnly.ExecuteNonQueryAsync(ct);
            return (connection, tx, schema, accessView);
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    public async Task<PatientVisits?> Search(Guid subject, string uhid, CancellationToken ct)
    {
        var db = await Open(ct); await using var c = db.Connection; await using var tx = db.Transaction;
        await using var command = EmrStore.Command(c, $"""
            SELECT DISTINCT opnumber, opnote_id, visit_date FROM {db.Schema}.{db.AccessView}
            WHERE subject_id=@subject AND uhid=@uhid ORDER BY visit_date DESC,opnumber,opnote_id
            """, tx, ("subject", subject), ("uhid", uhid));
        await using var reader = await command.ExecuteReaderAsync(ct);
        bool authorized = false; var visits = new List<OpRecord>();
        while (await reader.ReadAsync(ct))
        {
            authorized = true;
            if (!reader.IsDBNull(0) && !reader.IsDBNull(1) && !reader.IsDBNull(2))
                visits.Add(new(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }
        return authorized ? new(uhid, visits) : null;
    }

    public async Task<RecommendationSnapshot?> Load(Guid subject, string uhid, string opNumber, string opNoteId, CancellationToken ct)
    {
        var db = await Open(ct); await using var c = db.Connection; await using var tx = db.Transaction;
        string schemaName = configuration["ClinicalWorkspace:SourceSchema"] ?? "wards";
        var columns = new List<string>();
        await using (var inspect = EmrStore.Command(c, """
            SELECT column_name FROM information_schema.columns
            WHERE table_schema=@schema AND table_name='opnotes' AND column_name IN ('opnotesid','opnotestid')
            """, tx, ("schema", schemaName)))
        await using (var reader = await inspect.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) columns.Add(reader.GetString(0));
        if (columns.Count != 1) throw Unconfigured();
        string noteColumn = Identifier(columns[0]);
        // Synthetic provenance comes from trusted storage and a compiled manifest, never a browser flag or text prefix.
        string syntheticProof = environment?.IsDevelopment() == true && schemaName == "apollo_synthetic" ? """
            EXISTS(SELECT 1 FROM apollo_synthetic.patients p
              JOIN apollo_synthetic.encounters e ON e.uhid=p.uhid
              WHERE p.uhid=@uhid AND e.opnumber=@op AND p.synthetic)
            AND obj_description(to_regnamespace('apollo_synthetic'),'pg_namespace')='apollo-synthetic-workspace-15-v1'
            """ : "false";
        await using var command = EmrStore.Command(c, $"""
            SELECT o.recommendations, a.visit_date, ({syntheticProof}) FROM {db.Schema}.opnotes o
            JOIN {db.Schema}.{db.AccessView} a ON a.opnote_id=o.{noteColumn}::text AND a.opnumber=o.opnumber::text
            WHERE a.subject_id=@subject AND a.uhid=@uhid AND a.opnumber=@op AND a.opnote_id=@note
            """, tx, ("subject", subject), ("uhid", uhid), ("op", opNumber), ("note", opNoteId));
        await using var result = await command.ExecuteReaderAsync(ct);
        if (!await result.ReadAsync(ct)) return null;
        string text = result.IsDBNull(0) ? "" : result.GetString(0);
        var date = result.GetFieldValue<DateTimeOffset>(1);
        bool synthetic = !result.IsDBNull(2) && result.GetBoolean(2);
        if (await result.ReadAsync(ct)) throw Unconfigured(); // Ambiguous mapping fails closed.
        string hash = EmrHash.Text(text);
        // Content-addressed version: source schemas need no writes or guessed version column.
        var snapshot = new RecommendationSnapshot(uhid, opNumber, opNoteId, date, text, hash, hash);
        return synthetic && SyntheticWorkspaceManifest.Matches(snapshot)
            ? snapshot with { VerifiedSyntheticDatasetId = SyntheticWorkspaceManifest.DatasetId }
            : snapshot;
    }
}
