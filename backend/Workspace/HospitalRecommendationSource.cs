// ============================================================================
// HospitalRecommendationSource.cs — Wards Schema Read-Only Recommendation Source
//
// Defines the shared workspace recommendation source contracts (IRecommendationSource,
// RecommendationSnapshot, PatientVisits, OpRecord) and implements the Wards-schema
// read-only PostgreSQL adapter backed by a DBA-reviewed clinician entitlement view.
// All queries execute inside READ ONLY RepeatableRead transactions, and development
// synthetic records are attested via database schema comments + compiled manifest.
// ============================================================================
using System.Data;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Npgsql;

namespace Apollo.Backend.Workspace;

// Shared DTOs and source interface for clinical workspace encounter discovery and note loading.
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
        SourceVersion.StartsWith("ehis.content.", StringComparison.Ordinal) ? null : SourceUpdatedAt);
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
public sealed class HospitalRecommendationSource(IConfiguration configuration, IHostEnvironment? environment = null) : IRecommendationSource, IIncomingRecommendationsSource
{
    public const string SystemName = "wards.opnotes";
    private static string Identifier(string value) => Regex.IsMatch(value, "^[a-z_][a-z0-9_]*$")
        ? $"\"{value}\"" : throw Unconfigured();
    private static ClinicalExtractionException Unconfigured() => new("HOSPITAL_SOURCE_NOT_VERIFIED", 503,
        "Hospital UHID-to-OP mapping and patient access must be verified before this source can be used.");

    // Opens a READ ONLY RepeatableRead connection to the verified hospital Wards schema.
    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Transaction, string Schema, string AccessView)> Open(CancellationToken ct)
    {
        if (!configuration.GetValue("ClinicalWorkspace:HospitalMappingVerified", false)) throw Unconfigured();
        string connectionString = configuration.GetConnectionString("HospitalReadOnly") ?? throw Unconfigured();
        string schema = Identifier(configuration["ClinicalWorkspace:SourceSchema"] ?? "wards");
        string accessView = Identifier(configuration["ClinicalWorkspace:AccessView"] ?? "apollo_clinical_access");
        bool disableCertVerification = Configuration.PostgresConnectionPolicy.DisableCertificateVerificationInDevelopment(configuration, environment);
        var connection = new NpgsqlConnection(Configuration.PostgresConnectionPolicy.Normalize(connectionString, disableCertVerification));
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

    // Lists entitled OP encounters for a given UHID; returns null if the clinician is unauthorized.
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

    // Lists entitled OP encounters for an OP number and fails closed if multiple UHIDs collide.
    public async Task<PatientVisits?> SearchByOpNumber(Guid subject, string opNumber, CancellationToken ct)
    {
        if (!OpNumberContract.IsValid(opNumber))
            throw new ClinicalExtractionException("INVALID_OP_NUMBER", 400, "Enter a nonblank OP number of at most 50 Unicode characters.");
        var db = await Open(ct); await using var c = db.Connection; await using var tx = db.Transaction;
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

    // Inspects opnotes for its ID column name, loads the exact authorized note joined with the
    // entitlement view, computes its content hash, and verifies synthetic fixture provenance if applicable.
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

    // Read-only paginated incoming recommendations queue over the verified Wards access view and opnotes table.
    // Prefers opnotes.createddate when present in the schema; otherwise uses apollo_clinical_access.visit_date.
    public async Task<IncomingRecommendationsPage> ListIncoming(Guid subject, IncomingRecommendationQuery query, CancellationToken ct)
    {
        if (!configuration.GetValue("ClinicalWorkspace:HospitalMappingVerified", false)
            || string.IsNullOrWhiteSpace(configuration.GetConnectionString("HospitalReadOnly")))
            throw IncomingRecommendationFormatting.QueueNotConfigured();

        if (subject == Guid.Empty)
        {
            return new([], query.Page, query.PageSize, 0, 0, query.FromUtc, query.ToUtc, DateTimeOffset.UtcNow, SystemName, "Connected", query.PageSize, query.Offset, query.WindowHours);
        }

        try
        {
            var db = await Open(ct); await using var c = db.Connection; await using var tx = db.Transaction;
            await using (var tz = new NpgsqlCommand("SET LOCAL TIME ZONE 'UTC'; SET LOCAL statement_timeout='10s'", c, tx))
                await tz.ExecuteNonQueryAsync(ct);

            string schemaName = configuration["ClinicalWorkspace:SourceSchema"] ?? "wards";
            var idColumns = new List<string>();
            bool hasCreatedDate = false;
            await using (var inspect = EmrStore.Command(c, """
                SELECT column_name FROM information_schema.columns
                WHERE table_schema=@schema AND table_name='opnotes' AND column_name IN ('opnotesid','opnotestid','createddate')
                """, tx, ("schema", schemaName)))
            await using (var reader = await inspect.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    string col = reader.GetString(0);
                    if (col == "createddate") hasCreatedDate = true;
                    else idColumns.Add(col);
                }
            }
            if (idColumns.Count != 1) throw IncomingRecommendationFormatting.QueueNotConfigured();
            string noteColumn = Identifier(idColumns[0]);
            string tsExpr = hasCreatedDate ? "o.createddate::timestamptz" : "e.visit_date::timestamptz";

            DateTimeOffset dbNowUtc;
            await using (var nowCmd = new NpgsqlCommand("SELECT CURRENT_TIMESTAMP", c, tx))
                dbNowUtc = EhisRecommendationSource.AsUtcOffset((await nowCmd.ExecuteScalarAsync(ct)) ?? DateTimeOffset.UtcNow);
            DateTimeOffset fromUtc = query.WindowHours is { } hours ? dbNowUtc.AddHours(-hours) : query.FromUtc.ToUniversalTime();
            DateTimeOffset toUtc = query.WindowHours.HasValue ? dbNowUtc : query.ToUtc.ToUniversalTime();

            string? searchLike = string.IsNullOrWhiteSpace(query.Search)
                ? null
                : IncomingRecommendationFormatting.EscapeLikePattern(query.Search.Trim());
            int offset = query.Offset > 0 ? query.Offset : checked((query.Page - 1) * query.PageSize);

            string entitledCte = $"""
                WITH entitled AS (
                    SELECT a.opnumber::text AS opnumber, a.opnote_id::text AS opnote_id,
                           min(a.uhid::text) AS uhid, max(a.visit_date) AS visit_date
                    FROM {db.Schema}.{db.AccessView} a
                    WHERE a.subject_id = @subject AND a.opnumber IS NOT NULL AND a.opnote_id IS NOT NULL
                    GROUP BY a.opnumber::text, a.opnote_id::text
                )
                """;

            string baseWhere = $"""
                FROM {db.Schema}.opnotes o
                INNER JOIN entitled e
                    ON e.opnote_id = o.{noteColumn}::text AND e.opnumber = o.opnumber::text
                WHERE {tsExpr} >= @from
                  AND {tsExpr} < @to
                  AND (@search IS NULL
                       OR e.uhid ILIKE @search ESCAPE '\'
                       OR e.opnumber ILIKE @search ESCAPE '\'
                       OR e.opnote_id ILIKE @search ESCAPE '\'
                       OR COALESCE(o.recommendations, '') ILIKE @search ESCAPE '\')
                """;

            await using var cmd = new NpgsqlCommand($"""
                {entitledCte}
                SELECT e.opnote_id, e.opnumber, e.uhid, left(COALESCE(o.recommendations, ''), 320), {tsExpr}, count(*) OVER()::bigint
                {baseWhere}
                ORDER BY {tsExpr} DESC, e.opnote_id DESC
                LIMIT @limit OFFSET @offset
                """, c, tx);
            cmd.Parameters.Add(new("subject", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = subject });
            cmd.Parameters.Add(new("from", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = fromUtc });
            cmd.Parameters.Add(new("to", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = toUtc });
            cmd.Parameters.Add(new("search", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)searchLike ?? DBNull.Value });
            cmd.Parameters.Add(new("limit", NpgsqlTypes.NpgsqlDbType.Integer) { Value = query.PageSize });
            cmd.Parameters.Add(new("offset", NpgsqlTypes.NpgsqlDbType.Integer) { Value = offset });

            var items = new List<IncomingRecommendationItem>();
            int totalCount = 0;
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    string opNoteId = reader.GetString(0);
                    string opNumber = reader.GetString(1);
                    string? uhid = reader.IsDBNull(2) ? null : reader.GetString(2);
                    string rawPreview = reader.IsDBNull(3) ? "" : reader.GetString(3);
                    DateTimeOffset receivedUtc = reader.GetFieldValue<DateTimeOffset>(4).ToUniversalTime();
                    long rowTotal = reader.IsDBNull(5) ? 0 : reader.GetInt64(5);
                    totalCount = rowTotal > int.MaxValue ? int.MaxValue : (int)Math.Max(0, rowTotal);
                    items.Add(new IncomingRecommendationItem(
                        new IncomingRecommendationIdentity(SystemName, opNumber, opNoteId),
                        IncomingRecommendationFormatting.MaskUhid(uhid),
                        opNumber,
                        opNoteId,
                        IncomingRecommendationFormatting.BuildPreview(rawPreview, isJsonb: false),
                        receivedUtc));
                }
            }

            if (items.Count == 0 && offset > 0)
            {
                await using var countCmd = new NpgsqlCommand($"{entitledCte} SELECT count(*)::bigint {baseWhere}", c, tx);
                countCmd.Parameters.Add(new("subject", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = subject });
                countCmd.Parameters.Add(new("from", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = fromUtc });
                countCmd.Parameters.Add(new("to", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = toUtc });
                countCmd.Parameters.Add(new("search", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)searchLike ?? DBNull.Value });
                long exactCount = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct));
                totalCount = exactCount > int.MaxValue ? int.MaxValue : (int)Math.Max(0, exactCount);
            }

            await tx.CommitAsync(ct);
            int totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)query.PageSize);
            return new(items, query.Page, query.PageSize, totalCount, totalPages, fromUtc, toUtc, dbNowUtc, SystemName, "Connected", query.PageSize, offset, query.WindowHours);
        }
        catch (ClinicalExtractionException) { throw; }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or System.Net.Sockets.SocketException)
        {
            throw IncomingRecommendationFormatting.DatabaseUnavailable();
        }
    }

    public async Task<WorkspaceSourceHealth> CheckSourceHealth(CancellationToken ct)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool configured = configuration.GetValue("ClinicalWorkspace:HospitalMappingVerified", false)
            && !string.IsNullOrWhiteSpace(configuration.GetConnectionString("HospitalReadOnly"));
        if (!configured)
            return new("ConfigurationRequired", "Wards", false, now, "The approved incoming-recommendations query is not configured.");
        try
        {
            var db = await Open(ct); await using var c = db.Connection; await using var tx = db.Transaction;
            string schemaName = configuration["ClinicalWorkspace:SourceSchema"] ?? "wards";
            await using var inspect = EmrStore.Command(c, """
                SELECT count(*)=1 FROM information_schema.columns
                WHERE table_schema=@schema AND table_name='opnotes' AND column_name IN ('opnotesid','opnotestid')
                """, tx, ("schema", schemaName));
            bool hasTable = await inspect.ExecuteScalarAsync(ct) is true;
            await tx.CommitAsync(ct);
            return hasTable
                ? new("Connected", "Wards", true, now, "Connected to the configured clinical database.")
                : new("ConfigurationRequired", "Wards", false, now, "The approved incoming-recommendations query is not configured.");
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new("Unavailable", "Wards", configured, now, "Unable to connect to the clinical database.");
        }
    }
}
