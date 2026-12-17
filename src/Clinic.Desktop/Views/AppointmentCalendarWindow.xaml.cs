using Clinic.Desktop.Localization;
using System.Windows;
using System.Windows.Controls;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;

namespace Clinic.Desktop.Views;

public sealed record CalendarAppointmentRow(
    string PatientName,
    string StartsAtLocal,
    string EndsAtLocal,
    string StatusLabel,
    string? AdminNotes);

public partial class AppointmentCalendarWindow : Window
{
    private readonly SqliteAppointmentRepository _appointments;

    public AppointmentCalendarWindow(SqliteAppointmentRepository appointments)
    {
        InitializeComponent();
        _appointments = appointments;
        CalendarDate.SelectedDate = DateTime.Today;
        PeriodPicker.SelectedIndex = 0;
        RefreshCalendar();
    }

    private void CalendarDate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshCalendar();
    }

    private void PeriodPicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshCalendar();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshCalendar();

    private void RefreshCalendar()
    {
        if (CalendarDate.SelectedDate is not { } selectedDate) return;
        var periodName = (PeriodPicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Day";
        if (!Enum.TryParse<AppointmentCalendarPeriod>(periodName, out var period))
            period = AppointmentCalendarPeriod.Day;

        var range = AppointmentCalendarRanges.For(DateOnly.FromDateTime(selectedDate), period);
        var from = new DateTimeOffset(range.Start.ToDateTime(TimeOnly.MinValue));
        var to = new DateTimeOffset(range.EndExclusive.ToDateTime(TimeOnly.MinValue));
        var appointments = _appointments.List(from, to);
        var rows = appointments.Select(item => new CalendarAppointmentRow(
            item.PatientName,
            item.StartsAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),
            item.EndsAt.ToLocalTime().ToString("HH:mm"),
            StatusLabel(item.Status),
            item.AdminNotes)).ToArray();

        AppointmentsGrid.ItemsSource = rows;
        RangeText.Text = $"{range.Start:dd/MM/yyyy} — {range.EndExclusive.AddDays(-1):dd/MM/yyyy}";
        EmptyStateText.Text = rows.Length == 0 ? LocalizationManager.Translate("لا توجد مواعيد في الفترة المحددة.") : LocalizationManager.Format($"عدد المواعيد: {rows.Length}");
    }

    private static string StatusLabel(AppointmentStatus status) => status switch
    {
        AppointmentStatus.Booked => LocalizationManager.Translate("محجوز"),
        AppointmentStatus.Attended => LocalizationManager.Translate("حضر"),
        AppointmentStatus.NoShow => LocalizationManager.Translate("لم يحضر"),
        AppointmentStatus.Cancelled => LocalizationManager.Translate("ملغي"),
        AppointmentStatus.Rescheduled => LocalizationManager.Translate("أعيدت جدولته"),
        _ => LocalizationManager.Translate("غير معروف")
    };
}
