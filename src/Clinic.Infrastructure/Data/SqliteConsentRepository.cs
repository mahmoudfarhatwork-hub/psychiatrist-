using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

/// <summary>Consent evidence is retained as a dated record; withdrawal changes its state without deleting evidence.</summary>
public sealed class SqliteConsentRepository(SqlCipherDatabase database)
{
    public IReadOnlyList<PatientConsent> List(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.ConsentId,c.PatientId,c.ConsentType,c.FormVersion,c.RecordedAt,c.Method,
                   c.IsWithdrawn,c.Notes,ce.AttachmentId,a.DisplayName
            FROM Consents c
            LEFT JOIN ConsentEvidence ce ON ce.ConsentId=c.ConsentId
            LEFT JOIN Attachments a ON a.AttachmentId=ce.AttachmentId
            WHERE c.PatientId=$patient
            ORDER BY c.RecordedAt DESC;
            """;
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<PatientConsent>();
        while (reader.Read()) rows.Add(new PatientConsent(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
            reader.GetString(2), reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4)),
            reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetInt32(6) == 1,
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : Guid.Parse(reader.GetString(8)),
            reader.IsDBNull(9) ? null : reader.GetString(9)));
        return rows;
    }

    public Guid Add(Guid patientId, PatientConsentDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.ConsentType) || draft.ConsentType.Trim().Length > 160)
            throw new ArgumentException("نوع الموافقة مطلوب وبحد أقصى 160 حرفًا.");
        if (string.IsNullOrWhiteSpace(draft.FormVersion) || draft.FormVersion.Trim().Length > 80)
            throw new ArgumentException("إصدار نموذج الموافقة مطلوب وبحد أقصى 80 حرفًا.");
        if (draft.Method?.Length > 120 || draft.Notes?.Length > 4000)
            throw new ArgumentException("طريقة التسجيل أو الملاحظات تجاوزت الحد المسموح.");

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.ToString("O");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var patient = connection.CreateCommand())
        {
            patient.Transaction = transaction;
            patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
            patient.Parameters.AddWithValue("$id", patientId.ToString("D"));
            patient.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
            if (patient.ExecuteScalar() is null) throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO Consents(ConsentId,PatientId,ConsentType,FormVersion,RecordedAt,Method,IsWithdrawn,Notes) VALUES($id,$patient,$type,$version,$at,$method,0,$notes);";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            command.Parameters.AddWithValue("$type", draft.ConsentType.Trim());
            command.Parameters.AddWithValue("$version", draft.FormVersion.Trim());
            command.Parameters.AddWithValue("$at", now);
            command.Parameters.AddWithValue("$method", (object?)Clean(draft.Method) ?? DBNull.Value);
            command.Parameters.AddWithValue("$notes", (object?)Clean(draft.Notes) ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
        if (draft.EvidenceAttachmentId is Guid evidenceId)
        {
            using var evidence = connection.CreateCommand();
            evidence.Transaction = transaction;
            evidence.CommandText = """
                SELECT 1 FROM Attachments
                WHERE AttachmentId=$attachment AND PatientId=$patient
                  AND MediaType IN ('application/pdf','image/png','image/jpeg');
                """;
            evidence.Parameters.AddWithValue("$attachment", evidenceId.ToString("D"));
            evidence.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            if (evidence.ExecuteScalar() is null)
                throw new InvalidOperationException("مستند الموافقة يجب أن يكون مرفقًا PDF أو صورة ضمن ملف المريض نفسه.");

            using var link = connection.CreateCommand();
            link.Transaction = transaction;
            link.CommandText = """
                INSERT INTO ConsentEvidence(ConsentId,AttachmentId,LinkedAt)
                VALUES($consent,$attachment,$linked);
                """;
            link.Parameters.AddWithValue("$consent", id.ToString("D"));
            link.Parameters.AddWithValue("$attachment", evidenceId.ToString("D"));
            link.Parameters.AddWithValue("$linked", now);
            link.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "ConsentRecorded", "Consent", id.ToString("D"),
            draft.EvidenceAttachmentId is Guid linkedId
                ? $"Type={draft.ConsentType.Trim()};EvidenceAttachmentId={linkedId:D}"
                : draft.ConsentType.Trim());
        transaction.Commit();
        return id;
    }

    public void Withdraw(Guid consentId, string? reason)
    {
        if (reason?.Length > 2000) throw new ArgumentException("سبب سحب الموافقة طويل جدًا.");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Consents SET IsWithdrawn=1,Notes=COALESCE(Notes || char(10),'') || 'Withdrawal recorded at ' || $at || CASE WHEN $reason IS NULL OR trim($reason)='' THEN '' ELSE ' — ' || $reason END WHERE ConsentId=$id AND IsWithdrawn=0;";
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$reason", (object?)Clean(reason) ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", consentId.ToString("D"));
        if (command.ExecuteNonQuery() == 0) throw new InvalidOperationException("الموافقة غير موجودة أو تم سحبها من قبل.");
        AuditWriter.Write(connection, transaction, "ConsentWithdrawn", "Consent", consentId.ToString("D"));
        transaction.Commit();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
