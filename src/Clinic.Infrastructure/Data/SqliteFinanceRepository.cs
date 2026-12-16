using Clinic.Domain.Models;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

/// <summary>Local clinic finance records. Amounts are stored as minor currency units to avoid floating-point errors.</summary>
public sealed class SqliteFinanceRepository(SqlCipherDatabase database)
{
    public IReadOnlyList<ClinicPayment> ListPayments(DateTimeOffset from, DateTimeOffset to)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.PaymentId,p.PatientId,p.SessionId,pt.FullName,p.AmountMinor,p.Currency,p.PaidAt,p.Method,p.ReceiptNumber,p.Notes
            FROM Payments p INNER JOIN Patients pt ON pt.PatientId=p.PatientId
            WHERE p.PaidAt >= $from AND p.PaidAt < $to
            ORDER BY p.PaidAt DESC;
            """;
        command.Parameters.AddWithValue("$from", from.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$to", to.ToUniversalTime().ToString("O"));
        using var reader = command.ExecuteReader();
        var rows = new List<ClinicPayment>();
        while (reader.Read()) rows.Add(new ClinicPayment(
            Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
            reader.IsDBNull(2) ? null : Guid.Parse(reader.GetString(2)), reader.GetString(3),
            reader.GetInt64(4), reader.GetString(5), DateTimeOffset.Parse(reader.GetString(6)),
            reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9)));
        return rows;
    }

    public IReadOnlyList<ClinicExpense> ListExpenses(DateTimeOffset from, DateTimeOffset to)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ExpenseId,Category,AmountMinor,Currency,SpentAt,Description FROM Expenses WHERE SpentAt >= $from AND SpentAt < $to ORDER BY SpentAt DESC;";
        command.Parameters.AddWithValue("$from", from.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$to", to.ToUniversalTime().ToString("O"));
        using var reader = command.ExecuteReader();
        var rows = new List<ClinicExpense>();
        while (reader.Read()) rows.Add(new ClinicExpense(Guid.Parse(reader.GetString(0)), reader.GetString(1),
            reader.GetInt64(2), reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4)),
            reader.IsDBNull(5) ? null : reader.GetString(5)));
        return rows;
    }

    public FinanceSummary GetSummary(DateTimeOffset from, DateTimeOffset to)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
              (SELECT COALESCE(SUM(AmountMinor),0) FROM Payments WHERE PaidAt >= $from AND PaidAt < $to AND Currency='EGP'),
              (SELECT COALESCE(SUM(AmountMinor),0) FROM Expenses WHERE SpentAt >= $from AND SpentAt < $to AND Currency='EGP'),
              (SELECT COUNT(*) FROM Payments WHERE PaidAt >= $from AND PaidAt < $to),
              (SELECT COUNT(*) FROM Expenses WHERE SpentAt >= $from AND SpentAt < $to);
            """;
        command.Parameters.AddWithValue("$from", from.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$to", to.ToUniversalTime().ToString("O"));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return new FinanceSummary(0, 0, 0, 0);
        return new FinanceSummary(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt32(3));
    }

    public string RecordPayment(PaymentDraft draft)
    {
        if (draft.AmountMinor <= 0 || draft.AmountMinor > 100_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(draft.AmountMinor), "قيمة التحصيل يجب أن تكون أكبر من صفر وضمن الحد المسموح.");
        if (!string.Equals(draft.Currency, "EGP", StringComparison.Ordinal))
            throw new ArgumentException("الإصدار الحالي يدعم التسجيل بالجنيه المصري فقط.", nameof(draft.Currency));
        if (draft.Method?.Length > 80 || draft.Notes?.Length > 2000)
            throw new ArgumentException("طريقة الدفع أو الملاحظات أطول من الحد المسموح.");

        var id = Guid.NewGuid();
        var receipt = $"RCPT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}".ToUpperInvariant();
        var now = DateTimeOffset.UtcNow.ToString("O");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var patient = connection.CreateCommand())
        {
            patient.Transaction = transaction;
            patient.CommandText = "SELECT 1 FROM Patients WHERE PatientId=$id AND Status<>$archived;";
            patient.Parameters.AddWithValue("$id", draft.PatientId.ToString("D"));
            patient.Parameters.AddWithValue("$archived", (int)PatientStatus.Archived);
            if (patient.ExecuteScalar() is null) throw new KeyNotFoundException("ملف المريض غير موجود أو مؤرشف.");
        }
        if (draft.SessionId is Guid sessionId)
        {
            using var session = connection.CreateCommand();
            session.Transaction = transaction;
            session.CommandText = """
                SELECT 1 FROM Sessions
                WHERE SessionId=$session AND PatientId=$patient AND Status<>$cancelled;
                """;
            session.Parameters.AddWithValue("$session", sessionId.ToString("D"));
            session.Parameters.AddWithValue("$patient", draft.PatientId.ToString("D"));
            session.Parameters.AddWithValue("$cancelled", (int)SessionStatus.Cancelled);
            if (session.ExecuteScalar() is null)
                throw new InvalidOperationException("الجلسة المحددة لا تخص المريض المختار أو أنها ملغاة/غير موجودة.");
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO Payments(PaymentId,PatientId,SessionId,AmountMinor,Currency,PaidAt,Method,ReceiptNumber,Notes,CreatedAt) VALUES($id,$patient,$session,$amount,$currency,$paid,$method,$receipt,$notes,$created);";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$patient", draft.PatientId.ToString("D"));
            command.Parameters.AddWithValue("$session", (object?)draft.SessionId?.ToString("D") ?? DBNull.Value);
            command.Parameters.AddWithValue("$amount", draft.AmountMinor);
            command.Parameters.AddWithValue("$currency", draft.Currency);
            command.Parameters.AddWithValue("$paid", now);
            command.Parameters.AddWithValue("$method", (object?)Clean(draft.Method) ?? DBNull.Value);
            command.Parameters.AddWithValue("$receipt", receipt);
            command.Parameters.AddWithValue("$notes", (object?)Clean(draft.Notes) ?? DBNull.Value);
            command.Parameters.AddWithValue("$created", now);
            command.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "PaymentRecorded", "Payment", id.ToString("D"), "Currency=EGP");
        transaction.Commit();
        return receipt;
    }

    public Guid RecordExpense(ExpenseDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Category) || draft.Category.Trim().Length > 120)
            throw new ArgumentException("تصنيف المصروف مطلوب وبحد أقصى 120 حرفًا.");
        if (draft.AmountMinor <= 0 || draft.AmountMinor > 100_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(draft.AmountMinor), "قيمة المصروف يجب أن تكون أكبر من صفر وضمن الحد المسموح.");
        if (!string.Equals(draft.Currency, "EGP", StringComparison.Ordinal))
            throw new ArgumentException("الإصدار الحالي يدعم التسجيل بالجنيه المصري فقط.", nameof(draft.Currency));
        if (draft.Description?.Length > 2000) throw new ArgumentException("وصف المصروف طويل جدًا.");

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.ToString("O");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO Expenses(ExpenseId,Category,AmountMinor,Currency,SpentAt,Description,CreatedAt) VALUES($id,$category,$amount,'EGP',$at,$description,$created);";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$category", draft.Category.Trim());
            command.Parameters.AddWithValue("$amount", draft.AmountMinor);
            command.Parameters.AddWithValue("$at", now);
            command.Parameters.AddWithValue("$description", (object?)Clean(draft.Description) ?? DBNull.Value);
            command.Parameters.AddWithValue("$created", now);
            command.ExecuteNonQuery();
        }
        AuditWriter.Write(connection, transaction, "ExpenseRecorded", "Expense", id.ToString("D"), "Currency=EGP");
        transaction.Commit();
        return id;
    }

    public static long ToMinorUnits(decimal amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (decimal.Round(amount, 2, MidpointRounding.AwayFromZero) != amount)
            throw new ArgumentException("المبلغ يجب ألا يتجاوز منزلتين عشريتين.", nameof(amount));
        var minor = decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        if (minor > long.MaxValue) throw new ArgumentOutOfRangeException(nameof(amount));
        return decimal.ToInt64(minor);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
