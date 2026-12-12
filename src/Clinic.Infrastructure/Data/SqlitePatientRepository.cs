using Clinic.Application.Contracts;
using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

public sealed class SqlitePatientRepository(SqlCipherDatabase database) : IPatientRepository
{
    public IReadOnlyList<Patient> Search(string? query = null, bool includeArchived = false)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT PatientId, FileNumber, FullName, DateOfBirth, Sex, Phone, Address,
                   PreferredContact, EmergencyContact, Status, CreatedAt, UpdatedAt
            FROM Patients
            WHERE ($includeArchived=1 OR Status<>$archived)
              AND ($q='' OR FullName LIKE $like OR FileNumber LIKE $like OR Phone LIKE $like)
            ORDER BY UpdatedAt DESC;
            """;
        var q = (query ?? string.Empty).Trim();
        command.Parameters.AddWithValue("$includeArchived", includeArchived ? 1 : 0);
        command.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
        command.Parameters.AddWithValue("$q", q);
        command.Parameters.AddWithValue("$like", $"%{q}%");
        using var reader = command.ExecuteReader();
        var result = new List<Patient>();
        while (reader.Read()) result.Add(ReadPatient(reader));
        return result;
    }

    public Patient? Get(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT PatientId, FileNumber, FullName, DateOfBirth, Sex, Phone, Address, PreferredContact, EmergencyContact, Status, CreatedAt, UpdatedAt FROM Patients WHERE PatientId=$id;";
        command.Parameters.AddWithValue("$id", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadPatient(reader) : null;
    }

    public Patient Create(PatientDraft draft)
    {
        Validate(draft);
        var now = DateTimeOffset.UtcNow;
        var patient = new Patient(Guid.NewGuid(), $"PAT-{Guid.NewGuid():N}".ToUpperInvariant(),
            draft.FullName.Trim(), draft.DateOfBirth, Clean(draft.Sex), Clean(draft.Phone),
            Clean(draft.Address), Clean(draft.PreferredContact), Clean(draft.EmergencyContact),
            PatientStatus.Active, now, now);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO Patients(PatientId,FileNumber,FullName,DateOfBirth,Sex,Phone,Address,PreferredContact,EmergencyContact,Status,CreatedAt,UpdatedAt)
                VALUES($id,$file,$name,$dob,$sex,$phone,$address,$contact,$emergency,0,$created,$updated);
                """;
            AddDraftParameters(command, patient.PatientId, patient.FileNumber, draft, now);
            command.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "PatientCreated", "Patient", patient.PatientId.ToString("D"));
        transaction.Commit();
        return patient;
    }

    public void Update(Guid patientId, PatientDraft draft)
    {
        Validate(draft);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE Patients SET FullName=$name, DateOfBirth=$dob, Sex=$sex, Phone=$phone,
              Address=$address, PreferredContact=$contact, EmergencyContact=$emergency, UpdatedAt=$updated
            WHERE PatientId=$id AND Status<>$archived;
            """;
        command.Parameters.AddWithValue("$id", patientId.ToString("D"));
        command.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
        command.Parameters.AddWithValue("$name", draft.FullName.Trim());
        command.Parameters.AddWithValue("$dob", draft.DateOfBirth?.ToString("yyyy-MM-dd") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$sex", (object?)Clean(draft.Sex) ?? DBNull.Value);
        command.Parameters.AddWithValue("$phone", (object?)Clean(draft.Phone) ?? DBNull.Value);
        command.Parameters.AddWithValue("$address", (object?)Clean(draft.Address) ?? DBNull.Value);
        command.Parameters.AddWithValue("$contact", (object?)Clean(draft.PreferredContact) ?? DBNull.Value);
        command.Parameters.AddWithValue("$emergency", (object?)Clean(draft.EmergencyContact) ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        var changed = command.ExecuteNonQuery();
        if (changed == 0)
        {
            using var status = connection.CreateCommand();
            status.Transaction = transaction;
            status.CommandText = "SELECT Status FROM Patients WHERE PatientId=$id;";
            status.Parameters.AddWithValue("$id", patientId.ToString("D"));
            var currentStatus = status.ExecuteScalar();
            if (currentStatus is null)
                throw new KeyNotFoundException("Patient was not found.");
            if (Convert.ToInt32(currentStatus) == (int)PatientStatus.Archived)
                throw new InvalidOperationException("لا يمكن تعديل بيانات ملف مريض مؤرشف. أعد تنشيط الملف أولًا.");
            throw new InvalidOperationException("لم يتم تحديث ملف المريض.");
        }
        AuditWriter.Write(connection, transaction, "PatientUpdated", "Patient", patientId.ToString("D"));
        transaction.Commit();
    }

    public void SetStatus(Guid patientId, PatientStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status), "Patient status is invalid.");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Patients SET Status=$status, UpdatedAt=$updated WHERE PatientId=$id;";
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", patientId.ToString("D"));
        var changed = command.ExecuteNonQuery();
        if (changed == 0) throw new KeyNotFoundException("Patient was not found.");
        AuditWriter.Write(connection, transaction, status == PatientStatus.Archived ? "PatientArchived" : "PatientStatusChanged", "Patient", patientId.ToString("D"));
        transaction.Commit();
    }

    private static Patient ReadPatient(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2),
        r.IsDBNull(3) ? null : DateOnly.Parse(r.GetString(3)),
        r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7),
        r.IsDBNull(8) ? null : r.GetString(8), (PatientStatus)r.GetInt32(9),
        DateTimeOffset.Parse(r.GetString(10)), DateTimeOffset.Parse(r.GetString(11)));

    private static void AddDraftParameters(SqliteCommand command, Guid id, string file, PatientDraft draft, DateTimeOffset now)
    {
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$file", file);
        command.Parameters.AddWithValue("$name", draft.FullName.Trim());
        command.Parameters.AddWithValue("$dob", draft.DateOfBirth?.ToString("yyyy-MM-dd") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$sex", (object?)Clean(draft.Sex) ?? DBNull.Value);
        command.Parameters.AddWithValue("$phone", (object?)Clean(draft.Phone) ?? DBNull.Value);
        command.Parameters.AddWithValue("$address", (object?)Clean(draft.Address) ?? DBNull.Value);
        command.Parameters.AddWithValue("$contact", (object?)Clean(draft.PreferredContact) ?? DBNull.Value);
        command.Parameters.AddWithValue("$emergency", (object?)Clean(draft.EmergencyContact) ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", now.ToString("O"));
        command.Parameters.AddWithValue("$updated", now.ToString("O"));
    }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void Validate(PatientDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.FullName)) throw new ArgumentException("Patient name is required.");
        if (draft.FullName.Trim().Length > 200) throw new ArgumentException("Patient name is too long.");
        if (draft.DateOfBirth > DateOnly.FromDateTime(DateTime.Today)) throw new ArgumentException("Date of birth cannot be in the future.");
    }
}
