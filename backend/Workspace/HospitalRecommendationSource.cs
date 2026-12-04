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
    [property: JsonIgnore] string? SourceReaderRole = null,
    [property: JsonIgnore] string? SourceRawMessage = null)
{
    public Apollo.Backend.Models.ClinicalSourceIdentityDto Identity() => new(Uhid,OpNumber,OpNoteId,SourceHash,SourceVersion,SourceSystem,
        SourceVersion.StartsWith("ehis.content.v1:", StringComparison.Ordinal) ? null : SourceUpdatedAt);
}

public interface IRecommendationSource
{
    Task<PatientVisits?> Search(Guid subject, string uhid, CancellationToken ct);
    Task<PatientVisits?> SearchByOpNumber(Guid subject, string opNumber, CancellationToken ct);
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

    private bool DirectWardsDevRead(string schemaName) =>
        environment?.IsDevelopment() == true
        && configuration.GetValue("ClinicalWorkspace:AllowDirectWardsReadInDev", false)
        && string.Equals(schemaName, "wards", StringComparison.Ordinal);

    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Transaction, string Schema, string AccessView)> Open(CancellationToken ct)
    {
        if (!configuration.GetValue("ClinicalWorkspace:HospitalMappingVerified", false)) throw Unconfigured();
        string connectionString = configuration.GetConnectionString("HospitalReadOnly") ?? throw Unconfigured();
        string schema = Identifier(configuration["ClinicalWorkspace:SourceSchema"] ?? "wards");
        string accessView = Identifier(configuration["ClinicalWorkspace:AccessView"] ?? "apollo_clinical_access");
        bool allowDevTls = environment?.IsDevelopment() == true && configuration.GetValue("ClinicalWorkspace:AllowUnverifiedDevTls", false);
        var connection = new NpgsqlConnection(Configuration.PostgresConnectionPolicy.Normalize(connectionString, allowDevTls));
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

    public async Task<PatientVisits?> SearchByOpNumber(Guid subject, string opNumber, CancellationToken ct)
    {
        if (!OpNumberContract.IsValid(opNumber))
            throw new ClinicalExtractionException("INVALID_OP_NUMBER", 400, "Enter a nonblank OP number of at most 50 Unicode characters.");
        var db = await Open(ct); await using var c = db.Connection; await using var tx = db.Transaction;
        string schemaName = configuration["ClinicalWorkspace:SourceSchema"] ?? "wards";
        if (DirectWardsDevRead(schemaName))
        {
            await using var direct = EmrStore.Command(c, $"""
                SELECT opnumber::text, opnotesid::text, (COALESCE(updateddate, createddate, now() AT TIME ZONE 'UTC') AT TIME ZONE 'UTC')
                FROM {db.Schema}.opnotes
                WHERE opnumber::text = @op AND recommendations IS NOT NULL AND TRIM(recommendations) <> ''
                ORDER BY COALESCE(updateddate, createddate) DESC NULLS LAST, opnotesid DESC
                """, tx, ("op", opNumber));
            await using var r = await direct.ExecuteReaderAsync(ct);
            var directVisits = new List<OpRecord>();
            while (await r.ReadAsync(ct))
            {
                if (!r.IsDBNull(0) && !r.IsDBNull(1) && !r.IsDBNull(2))
                    directVisits.Add(new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)));
            }
            return directVisits.Count == 0 ? null : new($"OP-REF:{opNumber}", directVisits);
        }
        await using var command = EmrStore.Command(c, $"""
            SELECT DISTINCT uhid, opnumber, opnote_id, visit_date FROM {db.Schema}.{db.AccessView}
            WHERE subject_id=@subject AND opnumber=@op ORDER BY visit_date DESC,opnumber,opnote_id
            """, tx, ("subject", subject), ("op", opNumber));
        await using var reader = await command.ExecuteReaderAsync(ct);
        string? uhid = null; var visits = new List<OpRecord>();
        while (await reader.ReadAsync(ct))
        {
            if (reader.IsDBNull(0)) continue;
            string rowUhid = reader.GetString(0);
            if (uhid is not null && !string.Equals(uhid, rowUhid, StringComparison.Ordinal)) throw Unconfigured();
            uhid = rowUhid;
            if (!reader.IsDBNull(1) && !reader.IsDBNull(2) && !reader.IsDBNull(3))
                visits.Add(new(reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3)));
        }
        return uhid is null ? null : new(uhid, visits);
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
        if (DirectWardsDevRead(schemaName))
        {
            await using var directLoad = EmrStore.Command(c, $"""
                SELECT recommendations, (COALESCE(updateddate, createddate, now() AT TIME ZONE 'UTC') AT TIME ZONE 'UTC')
                FROM {db.Schema}.opnotes
                WHERE opnumber::text = @op AND {noteColumn}::text = @note
                """, tx, ("op", opNumber), ("note", opNoteId));
            await using var r = await directLoad.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            string directText = r.IsDBNull(0) ? "" : r.GetString(0);
            var directDate = r.GetFieldValue<DateTimeOffset>(1);
            if (await r.ReadAsync(ct)) throw Unconfigured();
            string directHash = EmrHash.Text(directText);
            return new RecommendationSnapshot(uhid, opNumber, opNoteId, directDate, directText, directHash, directHash, SourceSystem: "wards.opnotes");
        }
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
