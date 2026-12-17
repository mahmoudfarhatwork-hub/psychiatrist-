using Clinic.Desktop.Localization;
using System.Windows;
using System.Windows.Controls;
using Clinic.Domain.Models;

namespace Clinic.Desktop.Views;

public partial class ClinicalHistoryVersionsWindow : Window
{
    public ClinicalHistoryVersionsWindow(string patientName, string fileNumber, IReadOnlyList<PatientClinicalHistory> versions)
    {
        InitializeComponent();
        PatientHeader.Text = LocalizationManager.Format($"المريض: {patientName}  •  رقم الملف: {fileNumber}  •  عدد الإصدارات: {versions.Count}");
        VersionsGrid.ItemsSource = versions;
        VersionsGrid.SelectedIndex = 0;
    }

    private void VersionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is not PatientClinicalHistory history) return;
        ComplaintText.Text = history.ChiefComplaint;
        PsychiatricText.Text = history.PsychiatricHistory;
        CourseText.Text = history.SymptomCourse;
        FamilyText.Text = history.FamilySocialHistory;
        MedicalText.Text = history.MedicalSummary;
        OtherMedicalText.Text = LocalizationManager.Format($"العمليات: {history.Surgeries}\nالأمراض المزمنة: {history.ChronicConditions}\nالحساسية: {history.Allergies}");
        MedicationText.Text = LocalizationManager.Format($"الحالية: {history.CurrentMedications}\nالسابقة: {history.PreviousMedications}");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
