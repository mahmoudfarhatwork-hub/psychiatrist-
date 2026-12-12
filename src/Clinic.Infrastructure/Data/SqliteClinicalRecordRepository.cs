using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

/// <summary>Clinical history is versioned; diagnoses and medication entries are additive records.</summary>
public sealed class SqliteClinicalRecordRepository(SqlCipherDatabase database)
{
    public PatientClinicalHistory? GetCurrentHistory(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT HistoryVersionId, PatientId, VersionNo, ChiefComplaint, PsychiatricHistory,
                   SymptomCourse, FamilySocialHistory, MedicalSummary, Surgeries, ChronicConditions,
                   Allergies, CurrentMedications, PreviousMedications, CreatedAt
            FROM PatientClinicalHistory WHERE PatientId=$patient AND IsCurrent=1;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadHistory(reader) : null;
    }

    public IReadOnlyList<PatientClinicalHistory> ListHistoryVersions(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT HistoryVersionId, PatientId, VersionNo, ChiefComplaint, PsychiatricHistory,
                   SymptomCourse, FamilySocialHistory, MedicalSummary, Surgeries, ChronicConditions,
                   Allergies, CurrentMedications, PreviousMedications, CreatedAt
            FROM PatientClinicalHistory WHERE PatientId=$patient ORDER BY VersionNo DESC;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientClinicalHistory>();
        while (reader.Read()) rows.Add(ReadHistory(reader));
        return rows;
    }

    public int SaveHistoryVersion(Guid patientId, PatientClinicalHistoryDraft draft)
    {
        EnsurePatientExists(patientId);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var versionCommand = connection.CreateCommand();
        versionCommand.Transaction = transaction;
        versionCommand.CommandText = "SELECT COALESCE(MAX(VersionNo),0)+1 FROM PatientClinicalHistory WHERE PatientId=$patient;";
        versionCommand.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        var version = Convert.ToInt32(versionCommand.ExecuteScalar());

        using (var retire = connection.CreateCommand())
        {
            retire.Transaction = transaction;
            retire.CommandText = "UPDATE PatientClinicalHistory SET IsCurrent=0 WHERE PatientId=$patient AND IsCurrent=1;";
            retire.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            retire.ExecuteNonQuery();
        }

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO PatientClinicalHistory(
                  HistoryVersionId, PatientId, VersionNo, IsCurrent, ChiefComplaint, PsychiatricHistory,
                  SymptomCourse, FamilySocialHistory, MedicalSummary, Surgeries, ChronicConditions,
                  Allergies, CurrentMedications, PreviousMedications, CreatedAt)
                VALUES($id,$patient,$version,1,$complaint,$psychiatric,$course,$family,$medical,
                  $surgeries,$chronic,$allergies,$currentMeds,$previousMeds,$created);
                """;
            insert.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            insert.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            insert.Parameters.AddWithValue("$version", version);
            Add(insert, "$complaint", draft.ChiefComplaint);
            Add(insert, "$psychiatric", draft.PsychiatricHistory);
            Add(insert, "$course", draft.SymptomCourse);
            Add(insert, "$family", draft.FamilySocialHistory);
            Add(insert, "$medical", draft.MedicalSummary);
            Add(insert, "$surgeries", draft.Surgeries);
            Add(insert, "$chronic", draft.ChronicConditions);
            Add(insert, "$allergies", draft.Allergies);
            Add(insert, "$currentMeds", draft.CurrentMedications);
            Add(insert, "$previousMeds", draft.PreviousMedications);
            insert.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
            insert.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "ClinicalHistoryVersionCreated", "Patient", patientId.ToString("D"), $"Version={version}");
        transaction.Commit();
        return version;
    }

    public IReadOnlyList<PatientDiagnosis> ListDiagnoses(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DiagnosisId,PatientId,Description,Code,Status,DiagnosedAt,Notes FROM Diagnoses WHERE PatientId=$patient ORDER BY DiagnosedAt DESC;";
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientDiagnosis>();
        while (reader.Read()) rows.Add(new PatientDiagnosis(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
            reader.GetString(2), Null(reader, 3), reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5)), Null(reader, 6)));
        return rows;
    }

    public Guid AddDiagnosis(Guid patientId, PatientDiagnosisDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Description) || draft.Description.Trim().Length > 300)
            throw new ArgumentException("وصف التشخيص مطلوب وبحد أقصى 300 حرف.");
        if (string.IsNullOrWhiteSpace(draft.Status)) throw new ArgumentException("حالة التشخيص مطلوبة.");
        EnsurePatientExists(patientId);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO Diagnoses(DiagnosisId,PatientId,Description,Code,Status,DiagnosedAt,Notes,CreatedAt) VALUES($id,$patient,$description,$code,$status,$at,$notes,$created);";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        command.Parameters.AddWithValue("$description", draft.Description.Trim());
        Add(command, "$code", draft.Code);
        command.Parameters.AddWithValue("$status", draft.Status.Trim());
        command.Parameters.AddWithValue("$at", now.ToString("O"));
        Add(command, "$notes", draft.Notes);
        command.Parameters.AddWithValue("$created", now.ToString("O"));
        command.ExecuteNonQuery();
        AuditWriter.Write(connection, transaction, "DiagnosisAdded", "Patient", patientId.ToString("D"));
        transaction.Commit();
        return id;
    }

    public IReadOnlyList<PatientMedication> ListMedications(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MedicationId,PatientId,Name,Dose,Instructions,Status,StartedAt,EndedAt,CreatedAt FROM Medications WHERE PatientId=$patient ORDER BY CreatedAt DESC;";
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientMedication>();
        while (reader.Read()) rows.Add(new PatientMedication(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
            reader.GetString(2), Null(reader, 3), Null(reader, 4), reader.GetString(5),
            reader.IsDBNull(6) ? null : DateOnly.Parse(reader.GetString(6)),
            reader.IsDBNull(7) ? null : DateOnly.Parse(reader.GetString(7)), DateTimeOffset.Parse(reader.GetString(8))));
        return rows;
    }

    public Guid AddMedication(Guid patientId, PatientMedicationDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Name) || draft.Name.Trim().Length > 200)
            throw new ArgumentException("اسم الدواء مطلوب وبحد أقصى 200 حرف.");
        EnsurePatientExists(patientId);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO Medications(MedicationId,PatientId,Name,Dose,Instructions,Status,StartedAt,EndedAt,CreatedAt) VALUES($id,$patient,$name,$dose,$instructions,'Active',$started,NULL,$created);";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        command.Parameters.AddWithValue("$name", draft.Name.Trim());
        Add(command, "$dose", draft.Dose);
        Add(command, "$instructions", draft.Instructions);
        command.Parameters.AddWithValue("$started", draft.StartedAt?.ToString("yyyy-MM-dd") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$created", now.ToString("O"));
        command.ExecuteNonQuery();
        AuditWriter.Write(connection, transaction, "MedicationRecorded", "Patient", patientId.ToString("D"));
        transaction.Commit();
        return id;
    }

    public void DiscontinueMedication(Guid medicationId)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Medications SET Status='Discontinued', EndedAt=$ended WHERE MedicationId=$id AND Status='Active';";
        command.Parameters.AddWithValue("$ended", DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$id", medicationId.ToString("D"));
        if (command.ExecuteNonQuery() == 0) throw new InvalidOperationException("لم يتم العثور على دواء نشط بهذا المعرف.");
        AuditWriter.Write(connection, transaction, "MedicationDiscontinued", "Medication", medicationId.ToString("D"));
        transaction.Commit();
    }

    private void EnsurePatientExists(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
        command.Parameters.AddWithValue("$id", patientId.ToString("D"));
        command.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
        if (command.ExecuteScalar() is null) throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
    }

    private static PatientClinicalHistory ReadHistory(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)), Guid.Parse(r.GetString(1)), r.GetInt32(2),
        Null(r, 3), Null(r, 4), Null(r, 5), Null(r, 6), Null(r, 7), Null(r, 8),
        Null(r, 9), Null(r, 10), Null(r, 11), Null(r, 12), DateTimeOffset.Parse(r.GetString(13)));

    private static string? Null(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    private static void Add(SqliteCommand command, string name, string? value) =>
        command.Parameters.AddWithValue(name, (object?)(string.IsNullOrWhiteSpace(value) ? null : value.Trim()) ?? DBNull.Value);
}
