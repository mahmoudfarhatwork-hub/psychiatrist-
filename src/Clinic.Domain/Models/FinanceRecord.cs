namespace Clinic.Domain.Models;

public sealed record ClinicPayment(
    Guid PaymentId,
    Guid PatientId,
    Guid? SessionId,
    string PatientName,
    long AmountMinor,
    string Currency,
    DateTimeOffset PaidAt,
    string? Method,
    string ReceiptNumber,
    string? Notes)
{
    public decimal Amount => AmountMinor / 100m;
}

public sealed record ClinicExpense(
    Guid ExpenseId,
    string Category,
    long AmountMinor,
    string Currency,
    DateTimeOffset SpentAt,
    string? Description)
{
    public decimal Amount => AmountMinor / 100m;
}

public sealed record FinanceSummary(
    long PaymentsMinor,
    long ExpensesMinor,
    int PaymentCount,
    int ExpenseCount)
{
    public long NetMinor => PaymentsMinor - ExpensesMinor;
}

public sealed record PaymentDraft(
    Guid PatientId,
    long AmountMinor,
    string Currency,
    string? Method,
    string? Notes,
    Guid? SessionId = null);
public sealed record ExpenseDraft(string Category, long AmountMinor, string Currency, string? Description);
