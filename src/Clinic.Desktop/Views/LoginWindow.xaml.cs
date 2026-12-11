using System.Windows;
using System.Windows.Input;
using Clinic.Infrastructure.Security;

namespace Clinic.Desktop.Views;

public partial class LoginWindow : Window
{
    private readonly SecurityBootstrap _security;
    public byte[]? DatabaseKey { get; private set; }
    private int _failedAttempts;
    private DateTime _nextLoginAllowedUtc = DateTime.MinValue;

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
        if (DateTime.UtcNow < _nextLoginAllowedUtc)
        {
            var remaining = Math.Max(1, (int)Math.Ceiling((_nextLoginAllowedUtc - DateTime.UtcNow).TotalSeconds));
            ErrorText.Text = $"انتظر {remaining} ثانية قبل المحاولة التالية.";
            return;
        }

        LoginButton.IsEnabled = false;
        try
        {
            DatabaseKey = _security.VerifyAndUnlock(PasswordInput.Password);
            _failedAttempts = 0;
            DialogResult = true;
        }
        catch (UnauthorizedAccessException)
        {
            _failedAttempts = Math.Min(_failedAttempts + 1, 5);
            var delaySeconds = Math.Min(30, 2 * (1 << (_failedAttempts - 1)));
            _nextLoginAllowedUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
            ErrorText.Text = $"كلمة المرور غير صحيحة. المحاولة التالية بعد {delaySeconds} ثانية.";
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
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
