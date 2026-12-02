using System.Windows;
using Clinic.Infrastructure.Security;

namespace Clinic.Desktop.Views;

public partial class SetupWindow : Window
{
    private readonly SecurityBootstrap _security;
    private PendingSecurityChange? _pending;
    private string? _recoveryCode;
    public byte[]? DatabaseKey { get; private set; }

    public SetupWindow(SecurityBootstrap security)
    {
        InitializeComponent();
        _security = security;
        Closed += (_, _) => { _pending?.Dispose(); _pending = null; };
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        try
        {
            if (PasswordInput.Password != ConfirmInput.Password)
                throw new ArgumentException("كلمتا المرور غير متطابقتين.");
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

    private void ConfirmRecovery_Click(object sender, RoutedEventArgs e)
    {
        if (_recoveryCode is null || RecoveryConfirmation.Text.Trim().ToUpperInvariant() != _recoveryCode[^8..])
        {
            MessageBox.Show("رمز التأكيد غير صحيح. تأكد من حفظ مفتاح الاستعادة.", "تأكيد المفتاح", MessageBoxButton.OK, MessageBoxImage.Warning);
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
