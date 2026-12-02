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

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        try
        {
            DatabaseKey = _security.VerifyAndUnlock(PasswordInput.Password);
            DialogResult = true;
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
        finally { PasswordInput.Clear(); }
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
