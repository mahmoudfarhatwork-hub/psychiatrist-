using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

public sealed class SqliteTreatmentPlanRepository(SqlCipherDatabase database)
{
    private static readonly HashSet<string> PlanStatuses = ["Active", "Paused", "Completed", "Discontinued"];
    private static readonly HashSet<string> GoalStatuses = ["NotStarted", "InProgress", "Achieved", "Paused"];

    public IReadOnlyList<TreatmentPlan> ListPlans(Guid patientId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT PlanId,PatientId,Description,Status,StartedAt,ReviewAt,CreatedAt FROM TreatmentPlans WHERE PatientId=$patient ORDER BY StartedAt DESC,CreatedAt DESC;";
        command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<TreatmentPlan>();
        while (reader.Read()) rows.Add(new TreatmentPlan(
            Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
            DateOnly.Parse(reader.GetString(4)), reader.IsDBNull(5) ? null : DateOnly.Parse(reader.GetString(5)),
            DateTimeOffset.Parse(reader.GetString(6))));
        return rows;
    }

    public Guid CreatePlan(Guid patientId, TreatmentPlanDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Description) || draft.Description.Trim().Length > 10_000)
            throw new ArgumentException("وصف الخطة مطلوب وبحد أقصى 10000 حرف.");
        if (!PlanStatuses.Contains(draft.Status)) throw new ArgumentException("حالة الخطة غير صالحة.");
        if (draft.ReviewAt is { } review && review < draft.StartedAt)
            throw new ArgumentException("تاريخ المراجعة لا يمكن أن يسبق تاريخ بداية الخطة.");
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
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
            command.CommandText = "INSERT INTO TreatmentPlans(PlanId,PatientId,Description,Status,StartedAt,ReviewAt,CreatedAt) VALUES($id,$patient,$description,$status,$started,$review,$created);";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$patient", patientId.ToString("D"));
            command.Parameters.AddWithValue("$description", draft.Description.Trim());
            command.Parameters.AddWithValue("$status", draft.Status);
            command.Parameters.AddWithValue("$started", draft.StartedAt.ToString("yyyy-MM-dd"));
            command.Parameters.AddWithValue("$review", draft.ReviewAt?.ToString("yyyy-MM-dd") ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$created", now.ToString("O"));
            command.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "TreatmentPlanCreated", "Patient", patientId.ToString("D"));
        transaction.Commit();
        return id;
    }

    public IReadOnlyList<TreatmentGoal> ListGoals(Guid planId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT GoalId,PlanId,GoalText,ProgressStatus,ReviewNotes,CreatedAt,UpdatedAt FROM TreatmentGoals WHERE PlanId=$plan ORDER BY CreatedAt;";
        command.Parameters.AddWithValue("$plan", planId.ToString("D"));
        using var reader = command.ExecuteReader();
        var rows = new List<TreatmentGoal>();
        while (reader.Read()) rows.Add(new TreatmentGoal(
            Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5)), DateTimeOffset.Parse(reader.GetString(6))));
        return rows;
    }

    public Guid AddGoal(Guid planId, string goalText)
    {
        if (string.IsNullOrWhiteSpace(goalText) || goalText.Trim().Length > 2000)
            throw new ArgumentException("نص الهدف مطلوب وبحد أقصى 2000 حرف.");
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.ToString("O");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var exists = connection.CreateCommand())
        {
            exists.Transaction = transaction;
            exists.CommandText = "SELECT 1 FROM TreatmentPlans WHERE PlanId=$id;";
            exists.Parameters.AddWithValue("$id", planId.ToString("D"));
            if (exists.ExecuteScalar() is null) throw new KeyNotFoundException("الخطة العلاجية غير موجودة.");
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO TreatmentGoals(GoalId,PlanId,GoalText,ProgressStatus,ReviewNotes,CreatedAt,UpdatedAt) VALUES($id,$plan,$text,'NotStarted',NULL,$created,$updated);";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$plan", planId.ToString("D"));
            command.Parameters.AddWithValue("$text", goalText.Trim());
            command.Parameters.AddWithValue("$created", now);
            command.Parameters.AddWithValue("$updated", now);
            command.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "TreatmentGoalCreated", "TreatmentPlan", planId.ToString("D"));
        transaction.Commit();
        return id;
    }

    public void UpdateGoal(Guid goalId, string progressStatus, string? reviewNotes)
    {
        if (!GoalStatuses.Contains(progressStatus)) throw new ArgumentException("حالة الهدف غير صالحة.");
        if (reviewNotes?.Length > 5000) throw new ArgumentException("ملاحظات المتابعة طويلة جدًا.");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE TreatmentGoals SET ProgressStatus=$status,ReviewNotes=$notes,UpdatedAt=$updated WHERE GoalId=$id;";
        command.Parameters.AddWithValue("$status", progressStatus);
        command.Parameters.AddWithValue("$notes", (object?)reviewNotes ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", goalId.ToString("D"));
        if (command.ExecuteNonQuery() == 0) throw new KeyNotFoundException("الهدف غير موجود.");
        AuditWriter.Write(connection, transaction, "TreatmentGoalUpdated", "TreatmentGoal", goalId.ToString("D"), progressStatus);
        transaction.Commit();
    }
}
