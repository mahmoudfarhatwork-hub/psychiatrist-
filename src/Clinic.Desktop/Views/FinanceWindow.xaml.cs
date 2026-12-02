using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;

namespace Clinic.Desktop.Views;

public partial class FinanceWindow : Window
{
    private readonly SqliteFinanceRepository _finance;

    public FinanceWindow(SqlCipherDatabase database, IReadOnlyList<Patient> patients)
    {
        InitializeComponent();
        _finance = new SqliteFinanceRepository(database);
        PatientInput.ItemsSource = patients.Where(p => p.Status == PatientStatus.Active).ToList();
        if (PatientInput.Items.Count > 0) PatientInput.SelectedIndex = 0;
        RefreshData();
    }

    private void RecordPayment_Click(object sender, RoutedEventArgs e)
    {
        if (PatientInput.SelectedItem is not Patient patient)
        {
            ShowMessage("اختر المريض أولًا.");
            return;
        }
        if (!TryAmount(PaymentAmountInput.Text, out var amount))
        {
            ShowMessage("أدخل مبلغًا صحيحًا أكبر من صفر وبحد أقصى منزلتين عشريتين.");
            PaymentAmountInput.Focus();
            return;
        }
        try
        {
            var method = (PaymentMethodInput.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            var receipt = _finance.RecordPayment(new PaymentDraft(patient.PatientId, SqliteFinanceRepository.ToMinorUnits(amount), "EGP", method, Clean(PaymentNotesInput.Text)));
            PaymentAmountInput.Clear();
            PaymentNotesInput.Clear();
            RefreshData();
            StatusText.Text = $"تم تسجيل التحصيل. رقم الإيصال: {receipt}";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void RecordExpense_Click(object sender, RoutedEventArgs e)
    {
        if (!TryAmount(ExpenseAmountInput.Text, out var amount))
        {
            ShowMessage("أدخل مبلغًا صحيحًا أكبر من صفر وبحد أقصى منزلتين عشريتين.");
            ExpenseAmountInput.Focus();
            return;
        }
        try
        {
            _finance.RecordExpense(new ExpenseDraft(ExpenseCategoryInput.Text, SqliteFinanceRepository.ToMinorUnits(amount), "EGP", Clean(ExpenseDescriptionInput.Text)));
            ExpenseAmountInput.Clear();
            ExpenseDescriptionInput.Clear();
            RefreshData();
            StatusText.Text = "تم تسجيل المصروف.";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshData();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void RefreshData()
    {
        try
        {
            var firstDay = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var nextMonth = firstDay.AddMonths(1);
            var start = new DateTimeOffset(firstDay, TimeZoneInfo.Local.GetUtcOffset(firstDay));
            var end = new DateTimeOffset(nextMonth, TimeZoneInfo.Local.GetUtcOffset(nextMonth));
            var payments = _finance.ListPayments(start, end);
            var expenses = _finance.ListExpenses(start, end);
            var summary = _finance.GetSummary(start, end);
            PaymentsGrid.ItemsSource = payments;
            ExpensesGrid.ItemsSource = expenses;
            PaymentsTotalText.Text = FormatMoney(summary.PaymentsMinor);
            ExpensesTotalText.Text = FormatMoney(summary.ExpensesMinor);
            NetTotalText.Text = FormatMoney(summary.NetMinor);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private static bool TryAmount(string text, out decimal amount)
    {
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) &&
               amount > 0 && decimal.Round(amount, 2) == amount;
    }

    private static string FormatMoney(long minor) => (minor / 100m).ToString("N2", CultureInfo.CurrentCulture) + " ج.م";
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void ShowMessage(string message) => MessageBox.Show(message, "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
    private static void ShowError(Exception ex) => MessageBox.Show($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
}
