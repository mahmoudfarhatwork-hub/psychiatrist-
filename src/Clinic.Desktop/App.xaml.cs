using System.Security.Cryptography;
using System.Windows;
using Clinic.Desktop.Views;
using Clinic.Infrastructure.Backup;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;

namespace Clinic.Desktop;

public partial class App : System.Windows.Application
{
    private SqlCipherDatabase? _database;
    private ClinicPaths? _paths;
    private SecurityBootstrap? _security;
    private string? _sqlCipherLicense;
    private bool _sessionTransition;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (!OperatingSystem.IsWindows())
        {
            MessageBox.Show("هذا البرنامج مخصص لنظام Windows.", "Psychiatric Clinic", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        try
        {
            // Microsoft.Data.Sqlite.Core requires the selected SQLitePCLRaw provider to be initialized.
            SQLitePCL.Batteries_V2.Init();
            _paths = new ClinicPaths();
            _sqlCipherLicense = SqlCipherLicenseStore.LoadOrImport(_paths);
            _security = new SecurityBootstrap(_paths);
            byte[] databaseKey;
            if (!_security.IsConfigured)
            {
                var restoreService = string.IsNullOrWhiteSpace(_sqlCipherLicense)
                    ? null
                    : new CleanInstallBackupRestoreService(_paths, _security, _sqlCipherLicense);
                var setup = new SetupWindow(_security, restoreService);
                if (setup.ShowDialog() != true || setup.DatabaseKey is null) { Shutdown(); return; }
                databaseKey = setup.DatabaseKey;
            }
            else
            {
                var login = new LoginWindow(_security);
                if (login.ShowDialog() != true || login.DatabaseKey is null) { Shutdown(); return; }
                databaseKey = login.DatabaseKey;
            }
            StartAuthenticatedSession(databaseKey);
        }
        catch (Exception ex)
        {
            // Never show or log connection strings, keys, patient data, or clinical notes.
            MessageBox.Show($"تعذر تشغيل النظام بأمان.\n\n{ex.GetType().Name}: {ex.Message}\n\nلم يتم الرجوع إلى قاعدة بيانات غير مشفرة.",
                "خطأ في بدء التشغيل", MessageBoxButton.OK, MessageBoxImage.Error);
            _database?.Dispose();
            Shutdown(-1);
        }
    }

    private void StartAuthenticatedSession(byte[] databaseKey)
    {
        if (_paths is null) throw new InvalidOperationException("Application paths are not initialized.");
        try
        {
            if (string.IsNullOrWhiteSpace(_sqlCipherLicense)) throw new InvalidOperationException("SQLCipher license is not configured.");
            _database = new SqlCipherDatabase(_paths.DatabasePath, databaseKey, _sqlCipherLicense);
        }
        finally { CryptographicOperations.ZeroMemory(databaseKey); }

        // This call intentionally fails closed if the official SQLCipher native runtime is absent.
        _database.Initialize();
        var main = new MainWindow(_database, _paths);
        MainWindow = main;
        main.LockRequested += (_, _) => LockCurrentSession(main);
        main.Closed += (_, _) => { if (!_sessionTransition) Shutdown(); };
        _sessionTransition = false;
        main.Show();
    }

    private void LockCurrentSession(MainWindow oldWindow)
    {
        if (_sessionTransition) return;
        _sessionTransition = true;
        oldWindow.ClearSensitiveDataForLock();
        oldWindow.Hide();
        _database?.Dispose();
        _database = null;

        try
        {
            if (_security is null) throw new InvalidOperationException("Security service is unavailable.");
            var login = new LoginWindow(_security);
            if (login.ShowDialog() != true || login.DatabaseKey is null)
            {
                oldWindow.Close();
                Shutdown();
                return;
            }
            oldWindow.Close();
            StartAuthenticatedSession(login.DatabaseKey);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"تعذر إعادة فتح العيادة بأمان.\n{ex.GetType().Name}: {ex.Message}",
                "قفل التطبيق", MessageBoxButton.OK, MessageBoxImage.Error);
            oldWindow.Close();
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _database?.Dispose();
        base.OnExit(e);
    }
}
