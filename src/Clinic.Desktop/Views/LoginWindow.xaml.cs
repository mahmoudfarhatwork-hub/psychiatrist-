using Clinic.Desktop.Localization;
using System.Windows;
using System.Windows.Input;
using Clinic.Infrastructure.Security;

namespace Clinic.Desktop.Views;

public partial class LoginWindow : Window
{
    private readonly SecurityBootstrap _security;
    public byte[]? DatabaseKey { get; private set; }
    public LoginWindow(SecurityBootstrap security)
    {
        InitializeComponent();
        _security = security;
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void PasswordInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Login_Click(sender, e);
    }

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        var lockout = _security.GetLoginLockoutRemaining();
        if (lockout > TimeSpan.Zero)
        {
            ErrorText.Text = LocalizationManager.Format($"انتظر {Math.Ceiling(lockout.TotalSeconds)} ثانية قبل المحاولة التالية.");
            return;
        }

        LoginButton.IsEnabled = false;
        try
        {
            DatabaseKey = _security.VerifyAndUnlock(PasswordInput.Password);
            DialogResult = true;
        }
        catch (UnauthorizedAccessException ex)
        {
            var remaining = _security.GetLoginLockoutRemaining();
            ErrorText.Text = remaining > TimeSpan.Zero
                ? LocalizationManager.Format($"كلمة المرور غير صحيحة أو المحاولات مؤجلة. انتظر {Math.Ceiling(remaining.TotalSeconds)} ثانية.")
                : ex.Message;
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining);
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
        finally
        {
            PasswordInput.Clear();
            if (IsVisible) LoginButton.IsEnabled = true;
        }
    }

    private void Recovery_Click(object sender, RoutedEventArgs e)
    {
        var recovery = new RecoveryWindow(_security);
        if (recovery.ShowDialog() == true && recovery.DatabaseKey is not null)
        {
            DatabaseKey = recovery.DatabaseKey;
            DialogResult = true;
        }
    }
}
