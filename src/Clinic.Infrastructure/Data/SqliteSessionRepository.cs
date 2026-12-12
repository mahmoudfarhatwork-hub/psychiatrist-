using Clinic.Application.Contracts;
using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

public sealed class SqliteSessionRepository(SqlCipherDatabase database) : ISessionRepository
{
    public IReadOnlyList<SessionListItem> List(Guid? patientId = null)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.SessionId, s.PatientId, p.FullName, s.StartedAt, s.DurationMinutes,
                   s.SessionType, s.Status, COALESCE(n.VersionNo,0)
            FROM Sessions s
            INNER JOIN Patients p ON p.PatientId=s.PatientId
            LEFT JOIN SessionNotes n ON n.SessionId=s.SessionId AND n.IsCurrent=1
            WHERE ($patientId IS NULL OR s.PatientId=$patientId)
            ORDER BY s.StartedAt DESC;
            """;
        command.Parameters.AddWithValue("$patientId", patientId?.ToString("D") ?? (object)DBNull.Value);
        using var reader = command.ExecuteReader();
        var rows = new List<SessionListItem>();
        while (reader.Read())
            rows.Add(new SessionListItem(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
                reader.GetString(2), DateTimeOffset.Parse(reader.GetString(3)), reader.GetInt32(4),
                reader.GetString(5), ((SessionStatus)reader.GetInt32(6)).ToString(), reader.GetInt32(7)));
        return rows;
    }

    public IReadOnlyList<SessionNoteVersion> ListNoteVersions(Guid sessionId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT NoteId,SessionId,VersionNo,IsCurrent,SubjectiveNotes,ClinicalAssessment,
                   ProgressNotes,Goals,Plan,FollowUp,CreatedAt
            FROM SessionNotes WHERE SessionId=$id ORDER BY VersionNo DESC;
            """;
        command.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<SessionNoteVersion>();
        while (reader.Read())
            rows.Add(new SessionNoteVersion(
                Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt32(2),
                reader.GetInt32(3) == 1, reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                reader.IsDBNull(5) ? string.Empty : reader.GetString(5), reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                reader.IsDBNull(7) ? string.Empty : reader.GetString(7), reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                reader.IsDBNull(9) ? string.Empty : reader.GetString(9), DateTimeOffset.Parse(reader.GetString(10))));
        return rows;
    }

    public SessionDraft? GetCurrentDraft(Guid sessionId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.PatientId, s.StartedAt, s.DurationMinutes, s.SessionType,
                   COALESCE(n.SubjectiveNotes,''), COALESCE(n.ClinicalAssessment,''),
                   COALESCE(n.ProgressNotes,''), COALESCE(n.Goals,''), COALESCE(n.Plan,''), COALESCE(n.FollowUp,'')
            FROM Sessions s
            LEFT JOIN SessionNotes n ON n.SessionId=s.SessionId AND n.IsCurrent=1
            WHERE s.SessionId=$id;
            """;
        command.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new SessionDraft(Guid.Parse(reader.GetString(0)), DateTimeOffset.Parse(reader.GetString(1)),
            reader.GetInt32(2), reader.GetString(3), reader.GetString(4), reader.GetString(5),
            reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetString(9));
    }

    public Guid Create(SessionDraft draft)
    {
        Validate(draft);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        EnsurePatientExists(connection, transaction, draft.PatientId);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.ToString("O");
        using (var session = connection.CreateCommand())
        {
            session.Transaction = transaction;
            session.CommandText = """
                INSERT INTO Sessions(SessionId,PatientId,StartedAt,DurationMinutes,SessionType,Status,CreatedAt)
                VALUES($id,$patient,$started,$duration,$type,$status,$created);
                """;
            session.Parameters.AddWithValue("$id", id.ToString("D"));
            session.Parameters.AddWithValue("$patient", draft.PatientId.ToString("D"));
            session.Parameters.AddWithValue("$started", draft.StartedAt.ToUniversalTime().ToString("O"));
            session.Parameters.AddWithValue("$duration", draft.DurationMinutes);
            session.Parameters.AddWithValue("$type", draft.SessionType.Trim());
            session.Parameters.AddWithValue("$status", (int)SessionStatus.Draft);
            session.Parameters.AddWithValue("$created", now);
            session.ExecuteNonQuery();
        }
        InsertNote(connection, transaction, id, 1, draft, now);
        AuditWriter.Write(connection, transaction, "SessionCreated", "Session", id.ToString("D"));
        transaction.Commit();
        return id;
    }

    public void ReviseNotes(Guid sessionId, SessionDraft draft)
    {
        Validate(draft);
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var find = connection.CreateCommand();
        find.Transaction = transaction;
        find.CommandText = """
            SELECT s.PatientId, p.Status
            FROM Sessions s INNER JOIN Patients p ON p.PatientId=s.PatientId
            WHERE s.SessionId=$id;
            """;
        find.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        using var patientReader = find.ExecuteReader();
        if (!patientReader.Read()) throw new KeyNotFoundException("Session was not found.");
        var patientText = patientReader.GetString(0);
        var patientStatus = patientReader.GetInt32(1);
        if (!Guid.TryParse(patientText, out var patientId) || patientId != draft.PatientId)
            throw new InvalidOperationException("A session cannot be reassigned to another patient.");
        if (patientStatus == (int)PatientStatus.Archived)
            throw new InvalidOperationException("لا يمكن تعديل جلسة مرتبطة بملف مريض مؤرشف.");
        patientReader.Close();

        using var statusCommand = connection.CreateCommand();
        statusCommand.Transaction = transaction;
        statusCommand.CommandText = "SELECT Status FROM Sessions WHERE SessionId=$id;";
        statusCommand.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        if (Convert.ToInt32(statusCommand.ExecuteScalar()) != (int)SessionStatus.Draft)
            throw new InvalidOperationException("لا يمكن تعديل ملاحظات جلسة مكتملة أو ملغاة.");

        using var versionCommand = connection.CreateCommand();
        versionCommand.Transaction = transaction;
        versionCommand.CommandText = "SELECT COALESCE(MAX(VersionNo),0) FROM SessionNotes WHERE SessionId=$id;";
        versionCommand.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        var nextVersion = Convert.ToInt32(versionCommand.ExecuteScalar()) + 1;

        using (var deactivate = connection.CreateCommand())
        {
            deactivate.Transaction = transaction;
            deactivate.CommandText = "UPDATE SessionNotes SET IsCurrent=0 WHERE SessionId=$id AND IsCurrent=1;";
            deactivate.Parameters.AddWithValue("$id", sessionId.ToString("D"));
            deactivate.ExecuteNonQuery();
        }
        // Session identity/booking metadata remains fixed; only the clinical note receives a new version.
        InsertNote(connection, transaction, sessionId, nextVersion, draft, DateTimeOffset.UtcNow.ToString("O"));
        AuditWriter.Write(connection, transaction, "SessionNotesRevised", "Session", sessionId.ToString("D"), $"Version={nextVersion}");
        transaction.Commit();
    }

    public void SetStatus(Guid sessionId, SessionStatus status)
    {
        if (sessionId == Guid.Empty) throw new ArgumentException("Session ID is required.", nameof(sessionId));
        if (status is not (SessionStatus.Completed or SessionStatus.Cancelled))
            throw new ArgumentOutOfRangeException(nameof(status), "Only Draft sessions can transition to Completed or Cancelled.");

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE Sessions
            SET Status=$status
            WHERE SessionId=$id
              AND Status=$draft
              AND EXISTS (
                SELECT 1 FROM Patients p
                WHERE p.PatientId=Sessions.PatientId AND p.Status<>$archived
              );
            """;
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$id", sessionId.ToString("D"));
        command.Parameters.AddWithValue("$draft", (int)SessionStatus.Draft);
        command.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
        if (command.ExecuteNonQuery() == 0)
        {
            using var find = connection.CreateCommand();
            find.Transaction = transaction;
            find.CommandText = """
                SELECT s.Status,p.Status
                FROM Sessions s INNER JOIN Patients p ON p.PatientId=s.PatientId
                WHERE s.SessionId=$id;
                """;
            find.Parameters.AddWithValue("$id", sessionId.ToString("D"));
            using var reader = find.ExecuteReader();
            if (!reader.Read()) throw new KeyNotFoundException("Session was not found.");
            if (reader.GetInt32(1) == (int)PatientStatus.Archived)
                throw new InvalidOperationException("لا يمكن تغيير حالة جلسة مرتبطة بملف مريض مؤرشف.");
            throw new InvalidOperationException("الجلسة مكتملة أو ملغاة بالفعل.");
        }
        AuditWriter.Write(connection, transaction, "SessionStatusChanged", "Session", sessionId.ToString("D"), status.ToString());
        transaction.Commit();
    }

    private static void InsertNote(SqliteConnection connection, SqliteTransaction transaction,
        Guid sessionId, int version, SessionDraft draft, string now)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO SessionNotes(NoteId,SessionId,VersionNo,IsCurrent,SubjectiveNotes,ClinicalAssessment,ProgressNotes,Goals,Plan,FollowUp,CreatedAt)
            VALUES($id,$session,$version,1,$subjective,$assessment,$progress,$goals,$plan,$followup,$created);
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        command.Parameters.AddWithValue("$session", sessionId.ToString("D"));
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$subjective", draft.SubjectiveNotes ?? string.Empty);
        command.Parameters.AddWithValue("$assessment", draft.ClinicalAssessment ?? string.Empty);
        command.Parameters.AddWithValue("$progress", draft.ProgressNotes ?? string.Empty);
        command.Parameters.AddWithValue("$goals", draft.Goals ?? string.Empty);
        command.Parameters.AddWithValue("$plan", draft.Plan ?? string.Empty);
        command.Parameters.AddWithValue("$followup", draft.FollowUp ?? string.Empty);
        command.Parameters.AddWithValue("$created", now);
        command.ExecuteNonQuery();
    }

    private static void EnsurePatientExists(SqliteConnection connection, SqliteTransaction transaction, Guid patientId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status=$active;";
        command.Parameters.AddWithValue("$id", patientId.ToString("D"));
        command.Parameters.AddWithValue("$active", (int)PatientStatus.Active);
        if (command.ExecuteScalar() is null) throw new KeyNotFoundException("Active patient was not found.");
    }

    private static void Validate(SessionDraft draft)
    {
        if (draft.PatientId == Guid.Empty) throw new ArgumentException("Select a patient.");
        if (draft.DurationMinutes is < 5 or > 600) throw new ArgumentOutOfRangeException(nameof(draft.DurationMinutes));
        if (string.IsNullOrWhiteSpace(draft.SessionType)) throw new ArgumentException("Session type is required.");
        if (draft.SubjectiveNotes.Length > 100_000 || draft.ClinicalAssessment.Length > 100_000 || draft.Plan.Length > 100_000)
            throw new ArgumentException("A session field exceeds the allowed size.");
    }
}
