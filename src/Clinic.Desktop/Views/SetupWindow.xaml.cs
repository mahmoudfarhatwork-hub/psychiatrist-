using Clinic.Desktop.Localization;
using System.Windows;
using Clinic.Infrastructure.Security;
using Clinic.Infrastructure.Backup;

namespace Clinic.Desktop.Views;

public partial class SetupWindow : Window
{
    private readonly SecurityBootstrap _security;
    private PendingSecurityChange? _pending;
    private string? _recoveryCode;
    private readonly CleanInstallBackupRestoreService? _restoreService;
    public byte[]? DatabaseKey { get; private set; }

    public SetupWindow(SecurityBootstrap security, CleanInstallBackupRestoreService? restoreService = null)
    {
        InitializeComponent();
        _security = security;
        _restoreService = restoreService;
        Closed += (_, _) => { _pending?.Dispose(); _pending = null; };
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        try
        {
            if (PasswordInput.Password != ConfirmInput.Password)
                throw new ArgumentException(LocalizationManager.Translate("كلمتا المرور غير متطابقتين."));
            _pending?.Dispose();
            _pending = _security.PrepareFirstRun(PasswordInput.Password);
            _recoveryCode = _pending.Result.RecoveryCode;
            RecoveryCodeText.Text = _recoveryCode;
            PasswordInput.Clear();
            ConfirmInput.Clear();
            CreateButton.IsEnabled = false;
            CreatePanel.Visibility = Visibility.Collapsed;
            RecoveryPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_restoreService is null)
        {
            MessageBox.Show(
                LocalizationManager.Translate("استعادة النسخة على جهاز جديد تحتاج إلى ترخيص ومكتبات SQLCipher الرسمية أولًا."),
                LocalizationManager.Translate("متطلبات الاستعادة"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var restoreWindow = new CleanInstallRestoreWindow(_restoreService) { Owner = this };
        if (restoreWindow.ShowDialog() == true && restoreWindow.DatabaseKey is not null)
        {
            DatabaseKey = restoreWindow.DatabaseKey;
            DialogResult = true;
        }
    }

    private void ConfirmRecovery_Click(object sender, RoutedEventArgs e)
    {
        if (_recoveryCode is null || RecoveryConfirmation.Text.Trim().ToUpperInvariant() != _recoveryCode[^8..])
        {
            MessageBox.Show(LocalizationManager.Translate("رمز التأكيد غير صحيح. تأكد من حفظ مفتاح الاستعادة."), LocalizationManager.Translate("تأكيد المفتاح"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            if (_pending is null) throw new InvalidOperationException("Setup state is missing.");
            _security.CommitFirstRun(_pending);
            DatabaseKey = _pending.Result.DatabaseKey.ToArray();
            _pending.Dispose();
            _pending = null;
            _recoveryCode = null;
            RecoveryCodeText.Clear();
            RecoveryConfirmation.Clear();
            DialogResult = true;
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }
}
