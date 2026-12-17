using Clinic.Desktop.Localization;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;
using Microsoft.Win32;

namespace Clinic.Desktop.Views;

public partial class FinanceWindow : Window
{
    private readonly SqliteFinanceRepository _finance;
    private readonly SqliteSessionRepository _sessions;

    private sealed record SessionPaymentOption(Guid SessionId, string DisplayText);

    public FinanceWindow(SqlCipherDatabase database, IReadOnlyList<Patient> patients)
    {
        InitializeComponent();
        _finance = new SqliteFinanceRepository(database);
        _sessions = new SqliteSessionRepository(database);

        var firstDay = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        FromDateInput.SelectedDate = firstDay;
        ToDateInput.SelectedDate = DateTime.Today;

        // Paused patients may still have outstanding balances; only archived files are excluded.
        PatientInput.ItemsSource = patients.Where(p => p.Status != PatientStatus.Archived).ToList();
        if (PatientInput.Items.Count > 0)
            PatientInput.SelectedIndex = 0;
        else
            SessionInput.ItemsSource = Array.Empty<SessionPaymentOption>();

        RefreshData();
    }

    private void PatientInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sessions is null || SessionInput is null)
            return;

        if (PatientInput.SelectedItem is not Patient patient)
        {
            SessionInput.ItemsSource = Array.Empty<SessionPaymentOption>();
            return;
        }

        try
        {
            var options = _sessions.List(patient.PatientId)
                .Where(session => !string.Equals(session.Status, nameof(SessionStatus.Cancelled), StringComparison.OrdinalIgnoreCase))
                .Select(session => new SessionPaymentOption(
                    session.SessionId,
                    $"{session.StartedAt.ToLocalTime():dd/MM/yyyy HH:mm} — {session.SessionType} — {session.Status}"))
                .ToList();
            SessionInput.ItemsSource = options;
            SessionInput.SelectedIndex = -1;
        }
        catch (Exception ex)
        {
            SessionInput.ItemsSource = Array.Empty<SessionPaymentOption>();
            ShowError(ex);
        }
    }

    private void RecordPayment_Click(object sender, RoutedEventArgs e)
    {
        if (PatientInput.SelectedItem is not Patient patient)
        {
            ShowMessage(LocalizationManager.Translate("اختر المريض أولًا."));
            return;
        }
        if (!TryAmount(PaymentAmountInput.Text, out var amount))
        {
            ShowMessage(LocalizationManager.Translate("أدخل مبلغًا صحيحًا أكبر من صفر وبحد أقصى منزلتين عشريتين."));
            PaymentAmountInput.Focus();
            return;
        }

        try
        {
            var method = (PaymentMethodInput.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            var sessionId = SessionInput.SelectedItem is SessionPaymentOption session
                ? session.SessionId
                : (Guid?)null;

            var receipt = _finance.RecordPayment(new PaymentDraft(
                patient.PatientId,
                SqliteFinanceRepository.ToMinorUnits(amount),
                "EGP",
                method,
                Clean(PaymentNotesInput.Text),
                sessionId));

            PaymentAmountInput.Clear();
            PaymentNotesInput.Clear();
            SessionInput.SelectedIndex = -1;
            RefreshData();
            StatusText.Text = LocalizationManager.Format($"تم تسجيل التحصيل. رقم الإيصال: {receipt}");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void RecordExpense_Click(object sender, RoutedEventArgs e)
    {
        if (!TryAmount(ExpenseAmountInput.Text, out var amount))
        {
            ShowMessage(LocalizationManager.Translate("أدخل مبلغًا صحيحًا أكبر من صفر وبحد أقصى منزلتين عشريتين."));
            ExpenseAmountInput.Focus();
            return;
        }
        try
        {
            _finance.RecordExpense(new ExpenseDraft(
                ExpenseCategoryInput.Text,
                SqliteFinanceRepository.ToMinorUnits(amount),
                "EGP",
                Clean(ExpenseDescriptionInput.Text)));
            ExpenseAmountInput.Clear();
            ExpenseDescriptionInput.Clear();
            RefreshData();
            StatusText.Text = LocalizationManager.Translate("تم تسجيل المصروف.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshData();
    private void ApplyDateRange_Click(object sender, RoutedEventArgs e) => RefreshData();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void RefreshData()
    {
        try
        {
            var fromDate = (FromDateInput.SelectedDate ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)).Date;
            var toDate = (ToDateInput.SelectedDate ?? DateTime.Today).Date;
            if (fromDate > toDate)
            {
                ShowMessage(LocalizationManager.Translate("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية."));
                return;
            }
            if (toDate == DateTime.MaxValue.Date)
            {
                ShowMessage(LocalizationManager.Translate("اختر تاريخ نهاية أسبق بيوم واحد."));
                return;
            }

            var start = new DateTimeOffset(fromDate, TimeZoneInfo.Local.GetUtcOffset(fromDate));
            var endExclusiveDate = toDate.AddDays(1);
            var end = new DateTimeOffset(endExclusiveDate, TimeZoneInfo.Local.GetUtcOffset(endExclusiveDate));

            var payments = _finance.ListPayments(start, end);
            var expenses = _finance.ListExpenses(start, end);
            var summary = _finance.GetSummary(start, end);
            PaymentsGrid.ItemsSource = payments;
            ExpensesGrid.ItemsSource = expenses;
            PaymentsTotalText.Text = FormatMoney(summary.PaymentsMinor);
            ExpensesTotalText.Text = FormatMoney(summary.ExpensesMinor);
            NetTotalText.Text = FormatMoney(summary.NetMinor);
            StatusText.Text = LocalizationManager.Format($"الفترة: {fromDate:dd/MM/yyyy} إلى {toDate:dd/MM/yyyy} — {summary.PaymentCount} تحصيل و{summary.ExpenseCount} مصروف");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ExportSummaryCsv_Click(object sender, RoutedEventArgs e)
    {
        var fromDate = (FromDateInput.SelectedDate ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)).Date;
        var toDate = (ToDateInput.SelectedDate ?? DateTime.Today).Date;
        if (fromDate > toDate || toDate == DateTime.MaxValue.Date)
        {
            ShowMessage(LocalizationManager.Translate("نطاق التاريخ غير صالح. راجع تاريخ البداية والنهاية."));
            return;
        }

        var start = new DateTimeOffset(fromDate, TimeZoneInfo.Local.GetUtcOffset(fromDate));
        var endExclusiveDate = toDate.AddDays(1);
        var end = new DateTimeOffset(endExclusiveDate, TimeZoneInfo.Local.GetUtcOffset(endExclusiveDate));

        try
        {
            var summary = _finance.GetSummary(start, end);
            var confirmed = MessageBox.Show(
                LocalizationManager.Translate("سيحتوي ملف التصدير على إجماليات مالية مجمعة فقط، دون أسماء المرضى أو تفاصيل سريرية. احفظ الملف في مجلد محمي. هل تريد المتابعة؟"),
                LocalizationManager.Translate("تأكيد تصدير الملخص المالي"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirmed != MessageBoxResult.Yes)
                return;

            var dialog = new SaveFileDialog
            {
                Title = LocalizationManager.Translate("حفظ الملخص المالي"),
                Filter = "CSV (*.csv)|*.csv",
                DefaultExt = ".csv",
                AddExtension = true,
                FileName = $"Clinic-Finance-Summary-{fromDate:yyyyMMdd}-{toDate:yyyyMMdd}.csv",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true)
                return;

            var csv = FinanceSummaryCsv.Create(
                fromDate, toDate,
                summary.PaymentsMinor, summary.ExpensesMinor, summary.NetMinor,
                summary.PaymentCount, summary.ExpenseCount,
                LocalizationManager.Current.LanguageCode);
            var directory = Path.GetDirectoryName(dialog.FileName)
                ?? throw new InvalidOperationException(LocalizationManager.Translate("المجلد المحدد غير صالح."));
            var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(dialog.FileName)}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(temporaryPath, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                File.Move(temporaryPath, dialog.FileName, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }

            var fromLabel = fromDate.ToString("dd/MM/yyyy", CultureInfo.CurrentCulture);
            var toLabel = toDate.ToString("dd/MM/yyyy", CultureInfo.CurrentCulture);
            StatusText.Text = LocalizationManager.Format($"تم تصدير ملخص مجمع للفترة {fromLabel} إلى {toLabel}.");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void PrintReceipt_Click(object sender, RoutedEventArgs e)
    {
        if (PaymentsGrid.SelectedItem is not ClinicPayment payment)
        {
            ShowMessage(LocalizationManager.Translate("اختر إيصالًا من سجل التحصيلات أولًا."));
            return;
        }

        try
        {
            var document = new FlowDocument
            {
                FlowDirection = LocalizationManager.Current.FlowDirection,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                PagePadding = new Thickness(42),
                ColumnWidth = double.PositiveInfinity
            };
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Translate("إيصال استلام"))) { FontSize = 24, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center });
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Translate("عيادة الطبيب النفسي"))) { FontSize = 16, TextAlignment = TextAlignment.Center });
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"رقم الإيصال: {payment.ReceiptNumber}"))) { Margin = new Thickness(0, 24, 0, 8) });
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"اسم المريض: {payment.PatientName}"))));
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"المبلغ المستلم: {FormatMoney(payment.AmountMinor)}"))) { FontSize = 18, FontWeight = FontWeights.Bold });
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"تاريخ التحصيل: {payment.PaidAt.ToLocalTime():dd/MM/yyyy HH:mm}"))));
            var paymentMethod = payment.Method is null ? LocalizationManager.Translate("غير محدد") : LocalizationManager.TranslateToken(payment.Method);
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"طريقة الدفع: {paymentMethod}"))));
            if (payment.SessionId is Guid sessionId)
                document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"مرجع الجلسة: {sessionId:D}"))) { FontSize = 10 });
            if (!string.IsNullOrWhiteSpace(payment.Notes))
                document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"ملاحظات: {payment.Notes}"))));
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Translate("توقيع المستلم: ____________________"))) { Margin = new Thickness(0, 34, 0, 0) });

            var dialog = new PrintDialog();
            if (dialog.ShowDialog() == true)
                dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, $"Receipt {payment.ReceiptNumber}");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private static bool TryAmount(string text, out decimal amount)
    {
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) &&
               amount > 0 && decimal.Round(amount, 2) == amount;
    }

    private static string FormatMoney(long minor) =>
        (minor / 100m).ToString("N2", CultureInfo.CurrentCulture) + LocalizationManager.Translate(" ج.م");

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void ShowMessage(string message) =>
        MessageBox.Show(message, LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);

    private static void ShowError(Exception ex) =>
        MessageBox.Show(LocalizationManager.Format($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}"),
            LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
}
