using Clinic.Desktop.Localization;
using System.Windows;

namespace Clinic.Desktop.Views;

public partial class RecoveryCodePromptWindow : Window
{
    public string? RecoveryCode { get; private set; }

    public RecoveryCodePromptWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => RecoveryInput.Focus();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var value = RecoveryInput.Text.Trim();
        if (value.Length is < 64 or > 96)
        {
            ErrorText.Text = LocalizationManager.Translate("أدخل مفتاح الاستعادة الكامل.");
            return;
        }
        RecoveryCode = value;
        RecoveryInput.Clear();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        RecoveryInput.Clear();
        DialogResult = false;
    }
}
