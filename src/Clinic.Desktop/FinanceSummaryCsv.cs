using System.Globalization;

namespace Clinic.Desktop;

/// <summary>
/// Creates a privacy-minimized finance export containing aggregate values only.
/// Patient identifiers, names, receipt numbers, and clinical data are intentionally excluded.
/// </summary>
public static class FinanceSummaryCsv
{
    public static string Create(
        DateTime fromDate,
        DateTime toDate,
        long paymentsMinor,
        long expensesMinor,
        long netMinor,
        int paymentCount,
        int expenseCount,
        string languageCode)
    {
        if (languageCode is not ("ar-EG" or "en-US"))
            throw new ArgumentOutOfRangeException(nameof(languageCode), "The report language is not supported.");

        fromDate = fromDate.Date;
        toDate = toDate.Date;
        if (fromDate > toDate || toDate == DateTime.MaxValue.Date)
            throw new ArgumentOutOfRangeException(nameof(toDate), "The finance report date range is invalid.");
        if (paymentsMinor < 0 || expensesMinor < 0 || paymentCount < 0 || expenseCount < 0)
            throw new ArgumentOutOfRangeException(nameof(paymentsMinor), "Finance summary totals and counts cannot be negative.");

        var headers = languageCode == "ar-EG"
            ? new[] { "التقرير", "تاريخ البداية", "تاريخ النهاية", "العملة", "إجمالي التحصيل", "إجمالي المصروفات", "الصافي", "عدد التحصيلات", "عدد المصروفات" }
            : new[] { "Report", "PeriodStart", "PeriodEnd", "Currency", "CollectedTotal", "ExpenseTotal", "NetTotal", "PaymentCount", "ExpenseCount" };

        var rows = new[]
        {
            string.Join(",", headers.Select(Csv)),
            string.Join(",",
                Csv(languageCode == "ar-EG" ? "ملخص مالي" : "Finance summary"),
                Csv(fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                Csv(toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                "EGP",
                (paymentsMinor / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (expensesMinor / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (netMinor / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                paymentCount.ToString(CultureInfo.InvariantCulture),
                expenseCount.ToString(CultureInfo.InvariantCulture))
        };

        return string.Join("\r\n", rows) + "\r\n";
    }

    private static string Csv(string value) =>
        "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
