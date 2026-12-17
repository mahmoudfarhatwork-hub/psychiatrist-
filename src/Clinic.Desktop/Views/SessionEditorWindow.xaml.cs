using Clinic.Desktop.Localization;
using System.Globalization;
using System.Windows;
using Clinic.Domain.Models;

namespace Clinic.Desktop.Views;

public partial class SessionEditorWindow : Window
{
    private readonly Patient _patient;
    public SessionDraft? Draft { get; private set; }

    public SessionEditorWindow(Patient patient, SessionDraft? existingDraft = null)
    {
        InitializeComponent();
        _patient = patient;
        PatientNameText.Text = LocalizationManager.Format($"المريض: {patient.FullName} | رقم الملف: {patient.FileNumber}");
        SessionDate.SelectedDate = DateTime.Today;
        SessionType.SelectedIndex = 0;
        if (existingDraft is null) return;
        Title = LocalizationManager.Translate("مراجعة ملاحظات الجلسة — إصدار جديد");
        SessionDate.IsEnabled = false;
        SessionTime.IsEnabled = false;
        DurationInput.IsEnabled = false;
        SessionType.IsEnabled = false;
        SessionDate.SelectedDate = existingDraft.StartedAt.ToLocalTime().Date;
        SessionTime.Text = existingDraft.StartedAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        DurationInput.Text = existingDraft.DurationMinutes.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < SessionType.Items.Count; i++)
            if ((SessionType.Items[i] as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() == existingDraft.SessionType)
                SessionType.SelectedIndex = i;
        SubjectiveInput.Text = existingDraft.SubjectiveNotes;
        AssessmentInput.Text = existingDraft.ClinicalAssessment;
        ProgressInput.Text = existingDraft.ProgressNotes;
        GoalsInput.Text = existingDraft.Goals;
        PlanInput.Text = existingDraft.Plan;
        FollowUpInput.Text = existingDraft.FollowUp;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (SessionDate.SelectedDate is null || !TimeOnly.TryParseExact(SessionTime.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            MessageBox.Show(LocalizationManager.Translate("أدخل تاريخًا ووقتًا صحيحين بصيغة HH:mm."), LocalizationManager.Translate("بيانات غير صحيحة"), MessageBoxButton.OK, MessageBoxImage.Warning); return;
        }
        if (!int.TryParse(DurationInput.Text, out var duration) || duration is < 5 or > 600)
        {
            MessageBox.Show(LocalizationManager.Translate("مدة الجلسة يجب أن تكون من 5 إلى 600 دقيقة."), LocalizationManager.Translate("بيانات غير صحيحة"), MessageBoxButton.OK, MessageBoxImage.Warning); return;
        }
        var local = SessionDate.SelectedDate.Value.Date + time.ToTimeSpan();
        var localOffset = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local));
        Draft = new SessionDraft(_patient.PatientId, localOffset, duration,
            (SessionType.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? LocalizationManager.Translate("جلسة متابعة"),
            SubjectiveInput.Text, AssessmentInput.Text, ProgressInput.Text, GoalsInput.Text, PlanInput.Text, FollowUpInput.Text);
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
