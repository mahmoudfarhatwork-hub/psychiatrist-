using Clinic.Desktop.Localization;
using System.Windows;
using Clinic.Domain.Models;

namespace Clinic.Desktop.Views;

public partial class PatientEditorWindow : Window
{
    public PatientDraft? Draft { get; private set; }

    public PatientEditorWindow(Patient? patient = null)
    {
        InitializeComponent();
        SexInput.SelectedIndex = 0;
        if (patient is null) return;
        HeaderText.Text = LocalizationManager.Translate("تعديل بيانات المريض");
        FullNameInput.Text = patient.FullName;
        DateOfBirthInput.SelectedDate = patient.DateOfBirth?.ToDateTime(TimeOnly.MinValue);
        PhoneInput.Text = patient.Phone;
        AddressInput.Text = patient.Address;
        EmergencyInput.Text = patient.EmergencyContact;
        if (patient.PreferredContact is "هاتف" or "أخرى")
        {
            for (var i = 0; i < ContactInput.Items.Count; i++)
                if ((ContactInput.Items[i] as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() == patient.PreferredContact)
                    ContactInput.SelectedIndex = i;
        }
        else
        {
            ContactInput.Text = patient.PreferredContact;
        }
        for (var i = 0; i < SexInput.Items.Count; i++)
            if ((SexInput.Items[i] as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() == patient.Sex)
                SexInput.SelectedIndex = i;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(FullNameInput.Text))
        {
            MessageBox.Show(LocalizationManager.Translate("اسم المريض مطلوب."), LocalizationManager.Translate("بيانات ناقصة"), MessageBoxButton.OK, MessageBoxImage.Warning);
            FullNameInput.Focus(); return;
        }
        var selectedSex = SexInput.SelectedItem as System.Windows.Controls.ComboBoxItem;
        Draft = new PatientDraft(FullNameInput.Text.Trim(),
            DateOfBirthInput.SelectedDate is { } dob ? DateOnly.FromDateTime(dob) : null,
            selectedSex?.Tag?.ToString(), NullIfEmpty(PhoneInput.Text), NullIfEmpty(AddressInput.Text),
            (ContactInput.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() ?? NullIfEmpty(ContactInput.Text),
            NullIfEmpty(EmergencyInput.Text));
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
