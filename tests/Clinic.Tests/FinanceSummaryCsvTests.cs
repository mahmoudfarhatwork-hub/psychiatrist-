using System.Globalization;
using Clinic.Desktop;
using Xunit;

namespace Clinic.Tests;

public sealed class FinanceSummaryCsvTests
{
    [Fact]
    public void CreateUsesInvariantAmountsAndCrLfRegardlessOfCurrentCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-EG");
            var csv = FinanceSummaryCsv.Create(
                new DateTime(2026, 12, 1),
                new DateTime(2026, 12, 31),
                12550, 2500, 10050, 4, 2, "en-US");

            Assert.Contains("\"2026-12-01\"", csv);
            Assert.Contains("\"2026-12-31\"", csv);
            Assert.Contains("125.50,25.00,100.50,4,2", csv);
            Assert.EndsWith("\r\n", csv);
            Assert.Equal(2, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void CreateUsesArabicHeadingsWhenArabicIsSelected()
    {
        var csv = FinanceSummaryCsv.Create(
            new DateTime(2026, 12, 1),
            new DateTime(2026, 12, 31),
            12550, 2500, 10050, 4, 2, "ar-EG");

        Assert.Contains("\"التقرير\"", csv);
        Assert.Contains("\"إجمالي التحصيل\"", csv);
        Assert.Contains("\"ملخص مالي\"", csv);
        Assert.Contains("125.50,25.00,100.50,4,2", csv);
        Assert.DoesNotContain("اسم المريض", csv);
        Assert.DoesNotContain("رقم الملف", csv);
    }


    [Fact]
    public void CreateRejectsInvalidDateRangesAndNegativeTotals()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FinanceSummaryCsv.Create(
            new DateTime(2026, 12, 2), new DateTime(2026, 12, 1), 0, 0, 0, 0, 0, "en-US"));
        Assert.Throws<ArgumentOutOfRangeException>(() => FinanceSummaryCsv.Create(
            DateTime.Today, DateTime.MaxValue.Date, 0, 0, 0, 0, 0, "en-US"));
        Assert.Throws<ArgumentOutOfRangeException>(() => FinanceSummaryCsv.Create(
            DateTime.Today, DateTime.Today, -1, 0, -1, 0, 0, "en-US"));
    }
}
