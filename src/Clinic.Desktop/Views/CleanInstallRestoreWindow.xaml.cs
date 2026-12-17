using Clinic.Desktop.Localization;
using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;
using Clinic.Infrastructure.Backup;

namespace Clinic.Desktop.Views;

public partial class CleanInstallRestoreWindow : Window
{
    private readonly CleanInstallBackupRestoreService _restoreService;
    private PendingCleanInstallRestore? _pending;
    private bool _busy;

    public byte[]? DatabaseKey { get; private set; }

    public CleanInstallRestoreWindow(CleanInstallBackupRestoreService restoreService)
    {
        InitializeComponent();
        _restoreService = restoreService ?? throw new ArgumentNullException(nameof(restoreService));
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            return;
        }

        _pending?.Dispose();
        _pending = null;
    }

    private void BrowseBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
            BackupPathInput.Text = dialog.FileName;
    }

    private async void Prepare_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = string.Empty;
        if (string.IsNullOrWhiteSpace(BackupPathInput.Text))
        {
            StatusText.Text = LocalizationManager.Translate("اختر ملف النسخة الاحتياطية أولًا.");
            return;
        }
        if (!string.Equals(NewPasswordInput.Password, ConfirmPasswordInput.Password, StringComparison.Ordinal))
        {
            StatusText.Text = LocalizationManager.Translate("كلمتا المرور الجديدتان غير متطابقتين.");
            return;
        }

        _pending?.Dispose();
        _pending = null;
        _busy = true;
        PrepareButton.IsEnabled = false;
        try
        {
            StatusText.Text = LocalizationManager.Translate("جارٍ فحص الأرشيف والبصمات وتشفير قاعدة البيانات والمرفقات...");
            _pending = await _restoreService.PrepareAsync(
                BackupPathInput.Text,
                RecoveryCodeInput.Text,
                NewPasswordInput.Password);

            NewRecoveryCodeText.Text = _pending.NewRecoveryCode;
            RecoveryCodeInput.Clear();
            NewPasswordInput.Clear();
            ConfirmPasswordInput.Clear();
            PreparePanel.Visibility = Visibility.Collapsed;
            ConfirmationPanel.Visibility = Visibility.Visible;
            StatusText.Text = LocalizationManager.Translate("الفحص اكتمل. احفظ المفتاح الجديد خارج هذا الجهاز ثم أكد آخر 8 رموز.");
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationManager.Format($"تعذر تجهيز الاستعادة: {ex.GetType().Name} — {ex.Message}");
        }
        finally
        {
            _busy = false;
            PrepareButton.IsEnabled = true;
        }
    }

    private async void ConfirmRestore_Click(object sender, RoutedEventArgs e)
    {
        if (_pending is null)
        {
            StatusText.Text = LocalizationManager.Translate("مرحلة تجهيز النسخة غير موجودة. أعد فحص النسخة.");
            return;
        }

        _busy = true;
        ConfirmButton.IsEnabled = false;
        try
        {
            StatusText.Text = LocalizationManager.Translate("جارٍ تثبيت قاعدة البيانات والمرفقات والتحقق النهائي...");
            DatabaseKey = await _restoreService.CommitAsync(
                _pending,
                RecoveryConfirmationInput.Text);
            _pending.Dispose();
            _pending = null;
            RecoveryConfirmationInput.Clear();
            NewRecoveryCodeText.Clear();
            DialogResult = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationManager.Format($"لم تكتمل الاستعادة: {ex.GetType().Name} — {ex.Message}");
        }
        finally
        {
            _busy = false;
            ConfirmButton.IsEnabled = true;
        }
    }
}
