using Clinic.Application.Prescriptions;
using Clinic.Domain.Models;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Appends prescription versions. Historical versions and their items are never edited or deleted.
/// The application records the doctor's entries and does not propose medication or dosing.
/// </summary>
public sealed class SqlitePrescriptionRepository(SqlCipherDatabase database)
{
    public IReadOnlyList<PrescriptionVersion> ListLatestForPatient(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.PrescriptionId,p.PatientId,v.VersionId,v.VersionNo,v.IssuedAt,v.Notes,v.Status,v.CreatedAt
            FROM Prescriptions p
            INNER JOIN PrescriptionVersions v ON v.PrescriptionId=p.PrescriptionId
            WHERE p.PatientId=$patient
              AND v.VersionNo=(SELECT MAX(v2.VersionNo) FROM PrescriptionVersions v2 WHERE v2.PrescriptionId=p.PrescriptionId)
            ORDER BY v.IssuedAt DESC;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PrescriptionVersion>();
        while (reader.Read()) rows.Add(ReadVersion(reader));
        return rows;
    }

    public IReadOnlyList<PrescriptionVersion> ListVersions(Guid prescriptionId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.PrescriptionId,p.PatientId,v.VersionId,v.VersionNo,v.IssuedAt,v.Notes,v.Status,v.CreatedAt
            FROM Prescriptions p
            INNER JOIN PrescriptionVersions v ON v.PrescriptionId=p.PrescriptionId
            WHERE p.PrescriptionId=$prescription
            ORDER BY v.VersionNo DESC;
            """;
        command.Parameters.AddWithValue("$prescription", prescriptionId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PrescriptionVersion>();
        while (reader.Read()) rows.Add(ReadVersion(reader));
        return rows;
    }

    public IReadOnlyList<PrescriptionItem> ListItems(Guid versionId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ItemId,VersionId,MedicationName,Dose,Route,Frequency,Duration,Instructions,SortOrder
            FROM PrescriptionItems WHERE VersionId=$version ORDER BY SortOrder,ItemId;
            """;
        command.Parameters.AddWithValue("$version", versionId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PrescriptionItem>();
        while (reader.Read())
        {
            rows.Add(new PrescriptionItem(
                Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
                reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetInt32(8)));
        }
        return rows;
    }

    public Guid CreateFirst(Guid patientId, string? notes, IEnumerable<PrescriptionItemDraft> items)
    {
        var validated = PrescriptionRules.ValidateItems(items);
        ValidateNotes(notes);
        var prescriptionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        EnsurePatientCanReceivePrescription(connection, transaction, patientId);

        using (var header = connection.CreateCommand())
        {
            header.Transaction = transaction;
            header.CommandText = """
                INSERT INTO Prescriptions(PrescriptionId,PatientId,IssuedAt,VersionNo,Notes,Status,CreatedAt)
                VALUES($id,$patient,$issued,1,$notes,'Recorded',$created);
                """;
            header.Parameters.AddWithValue("$id", prescriptionId.ToString("D"));
            header.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            header.Parameters.AddWithValue("$issued", now.ToString("O"));
            header.Parameters.AddWithValue("$notes", (object?)Clean(notes) ?? DBNull.Value);
            header.Parameters.AddWithValue("$created", now.ToString("O"));
            header.ExecuteNonQuery();
        }

        InsertVersionAndItems(connection, transaction, prescriptionId, versionId, 1, now, notes, validated);
        AuditWriter.Write(connection, transaction, "PrescriptionCreated", "Prescription", prescriptionId.ToString("D"),
            $"Version=1;Items={validated.Count}");
        transaction.Commit();
        return prescriptionId;
    }

    public int CreateNextVersion(Guid prescriptionId, string? notes, IEnumerable<PrescriptionItemDraft> items)
    {
        var validated = PrescriptionRules.ValidateItems(items);
        ValidateNotes(notes);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        Guid patientId;
        using (var owner = connection.CreateCommand())
        {
            owner.Transaction = transaction;
            owner.CommandText = "SELECT PatientId FROM Prescriptions WHERE PrescriptionId=$id;";
            owner.Parameters.AddWithValue("$id", prescriptionId.ToString("D"));
            var value = owner.ExecuteScalar();
            if (value is null) throw new KeyNotFoundException("الوصفة الأصلية غير موجودة.");
            patientId = Guid.Parse(Convert.ToString(value)!);
        }
        EnsurePatientCanReceivePrescription(connection, transaction, patientId);

        int version;
        using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.Transaction = transaction;
            versionCommand.CommandText = "SELECT COALESCE(MAX(VersionNo),0)+1 FROM PrescriptionVersions WHERE PrescriptionId=$id;";
            versionCommand.Parameters.AddWithValue("$id", prescriptionId.ToString("D"));
            version = Convert.ToInt32(versionCommand.ExecuteScalar());
        }

        var versionId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        InsertVersionAndItems(connection, transaction, prescriptionId, versionId, version, now, notes, validated);
        AuditWriter.Write(connection, transaction, "PrescriptionVersionCreated", "Prescription",
            prescriptionId.ToString("D"), $"Version={version};Items={validated.Count}");
        transaction.Commit();
        return version;
    }

    public PrescriptionVersion? GetLatestVersion(Guid prescriptionId) => ListVersions(prescriptionId).FirstOrDefault();

    private static void InsertVersionAndItems(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction,
        Guid prescriptionId,
        Guid versionId,
        int version,
        DateTimeOffset issuedAt,
        string? notes,
        IReadOnlyList<PrescriptionItemDraft> items)
    {
        using (var header = connection.CreateCommand())
        {
            header.Transaction = transaction;
            header.CommandText = """
                INSERT INTO PrescriptionVersions(VersionId,PrescriptionId,VersionNo,IssuedAt,Notes,Status,CreatedAt)
                VALUES($id,$prescription,$version,$issued,$notes,'Recorded',$created);
                """;
            header.Parameters.AddWithValue("$id", versionId.ToString("D"));
            header.Parameters.AddWithValue("$prescription", prescriptionId.ToString("D"));
            header.Parameters.AddWithValue("$version", version);
            header.Parameters.AddWithValue("$issued", issuedAt.ToString("O"));
            header.Parameters.AddWithValue("$notes", (object?)Clean(notes) ?? DBNull.Value);
            header.Parameters.AddWithValue("$created", issuedAt.ToString("O"));
            header.ExecuteNonQuery();
        }

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO PrescriptionItems(ItemId,VersionId,MedicationName,Dose,Route,Frequency,Duration,Instructions,SortOrder)
                VALUES($id,$version,$name,$dose,$route,$frequency,$duration,$instructions,$order);
                """;
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            command.Parameters.AddWithValue("$version", versionId.ToString("D"));
            command.Parameters.AddWithValue("$name", item.MedicationName);
            command.Parameters.AddWithValue("$dose", item.Dose);
            command.Parameters.AddWithValue("$route", (object?)item.Route ?? DBNull.Value);
            command.Parameters.AddWithValue("$frequency", (object?)item.Frequency ?? DBNull.Value);
            command.Parameters.AddWithValue("$duration", (object?)item.Duration ?? DBNull.Value);
            command.Parameters.AddWithValue("$instructions", (object?)item.Instructions ?? DBNull.Value);
            command.Parameters.AddWithValue("$order", index);
            command.ExecuteNonQuery();
        }
    }

    private static void EnsurePatientCanReceivePrescription(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction,
        Guid patientId)
    {
        if (patientId == Guid.Empty) throw new ArgumentException("Patient ID is required.", nameof(patientId));
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
        command.Parameters.AddWithValue("$id", patientId.ToString("D"));
        command.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
        if (command.ExecuteScalar() is null) throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
    }

    private static void ValidateNotes(string? notes)
    {
        if (notes?.Length > 4000) throw new ArgumentException("ملاحظات الوصفة تتجاوز 4000 حرفًا.", nameof(notes));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static PrescriptionVersion ReadVersion(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)), Guid.Parse(r.GetString(1)), Guid.Parse(r.GetString(2)),
        r.GetInt32(3), DateTimeOffset.Parse(r.GetString(4)),
        r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6), DateTimeOffset.Parse(r.GetString(7)));
}
