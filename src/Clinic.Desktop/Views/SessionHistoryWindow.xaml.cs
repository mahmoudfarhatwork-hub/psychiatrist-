using Clinic.Desktop.Localization;
using System.Windows;
using System.Windows.Controls;
using Clinic.Domain.Models;

namespace Clinic.Desktop.Views;

public partial class SessionHistoryWindow : Window
{
    public SessionHistoryWindow(string patientName, string sessionType, IReadOnlyList<SessionNoteVersion> versions)
    {
        InitializeComponent();
        SessionHeader.Text = LocalizationManager.Format($"المريض: {patientName}  •  نوع الجلسة: {sessionType}  •  عدد الإصدارات: {versions.Count}");
        VersionsGrid.ItemsSource = versions;
        VersionsGrid.SelectedIndex = 0;
    }

    private void VersionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is not SessionNoteVersion version) return;
        SubjectiveText.Text = version.SubjectiveNotes;
        AssessmentText.Text = version.ClinicalAssessment;
        ProgressText.Text = version.ProgressNotes;
        GoalsText.Text = version.Goals;
        PlanText.Text = version.Plan;
        FollowUpText.Text = version.FollowUp;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
