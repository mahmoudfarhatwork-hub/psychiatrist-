using System.Globalization;
using System.Windows;
using Clinic.Domain.Models;

namespace Clinic.Desktop.Views;

public partial class AppointmentEditorWindow : Window
{
    public AppointmentDraft? Draft { get; private set; }

    public AppointmentEditorWindow(IReadOnlyList<Patient> patients)
    {
        InitializeComponent();
        PatientPicker.ItemsSource = patients;
        if (patients.Count > 0) PatientPicker.SelectedIndex = 0;
        AppointmentDate.SelectedDate = DateTime.Today;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PatientPicker.SelectedValue is not Guid patientId || patientId == Guid.Empty)
        {
            MessageBox.Show("اختر المريض.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning); return;
        }
        if (AppointmentDate.SelectedDate is null || !TimeOnly.TryParseExact(AppointmentTime.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            MessageBox.Show("أدخل تاريخًا ووقتًا صحيحين بصيغة HH:mm.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning); return;
        }
        if (!int.TryParse(DurationInput.Text, out var duration) || duration is < 5 or > 600)
        {
            MessageBox.Show("مدة الموعد يجب أن تكون من 5 إلى 600 دقيقة.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning); return;
        }
        var local = AppointmentDate.SelectedDate.Value.Date + time.ToTimeSpan();
        Draft = new AppointmentDraft(patientId, new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)), duration,
            string.IsNullOrWhiteSpace(NotesInput.Text) ? null : NotesInput.Text.Trim());
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
