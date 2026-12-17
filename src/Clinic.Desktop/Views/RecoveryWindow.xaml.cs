using Clinic.Desktop.Localization;
using System.Windows;
using Clinic.Infrastructure.Security;

namespace Clinic.Desktop.Views;

public partial class RecoveryWindow : Window
{
    private readonly SecurityBootstrap _security;
    private string? _newCode;
    private PendingSecurityChange? _pending;
    public byte[]? DatabaseKey { get; private set; }

    public RecoveryWindow(SecurityBootstrap security)
    {
        InitializeComponent();
        _security = security;
        Closed += (_, _) => { _pending?.Dispose(); _pending = null; };
    }

    private void Recover_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        try
        {
            if (PasswordInput.Password != ConfirmInput.Password) throw new ArgumentException(LocalizationManager.Translate("كلمتا المرور غير متطابقتين."));
            _pending?.Dispose();
            _pending = _security.PrepareRecoveryAndResetPassword(RecoveryInput.Text.Trim(), PasswordInput.Password);
            _newCode = _pending.Result.RecoveryCode;
            NewRecoveryCode.Text = _newCode;
            RecoveryInput.Clear();
            PasswordInput.Clear();
            ConfirmInput.Clear();
            RecoverButton.IsEnabled = false;
            NewRecoveryPanel.Visibility = Visibility.Visible;
            RecoveryInput.IsEnabled = false;
            PasswordInput.IsEnabled = false;
            ConfirmInput.IsEnabled = false;
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (_newCode is null || NewRecoveryConfirm.Text.Trim().ToUpperInvariant() != _newCode[^8..])
        {
            MessageBox.Show(LocalizationManager.Translate("رمز التأكيد غير صحيح. احفظ مفتاح الاستعادة الجديد قبل المتابعة."), LocalizationManager.Translate("تأكيد المفتاح"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            if (_pending is null) throw new InvalidOperationException("Recovery state is missing.");
            _security.CommitRecoveryReset(_pending);
            DatabaseKey = _pending.Result.DatabaseKey.ToArray();
            _pending.Dispose();
            _pending = null;
            _newCode = null;
            NewRecoveryCode.Clear();
            NewRecoveryConfirm.Clear();
            DialogResult = true;
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }
}
