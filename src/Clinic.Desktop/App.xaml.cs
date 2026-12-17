using Clinic.Desktop.Localization;
using System.Security.Cryptography;
using System.Threading;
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
    private bool _sessionTransition;
    private Mutex? _instanceMutex;
    private bool _ownsInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        LocalizationManager.Current.Initialize();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (!OperatingSystem.IsWindows())
        {
            MessageBox.Show(LocalizationManager.Translate("هذا البرنامج مخصص لنظام Windows."), "Psychiatric Clinic", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        try
        {
            // A single clinic profile must never be opened by two processes concurrently.
            _instanceMutex = new Mutex(false, @"Local\PsychiatricClinic.SingleInstance");
            try { _ownsInstanceMutex = _instanceMutex.WaitOne(0); }
            catch (AbandonedMutexException) { _ownsInstanceMutex = true; }
            if (!_ownsInstanceMutex)
            {
                MessageBox.Show(LocalizationManager.Translate("البرنامج مفتوح بالفعل على هذا الجهاز. استخدم النافذة الحالية بدل فتح نسخة ثانية."),
                    "Psychiatric Clinic", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // Load our reproducibly built SQLCipher Community Edition library before any
            // Microsoft.Data.Sqlite connection is created. A stock SQLite DLL is rejected.
            SqlCipherNativeProvider.Initialize();
            _paths = new ClinicPaths();
            _security = new SecurityBootstrap(_paths);
            byte[] databaseKey;
            if (!_security.IsConfigured)
            {
                var restoreService = new CleanInstallBackupRestoreService(_paths, _security);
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
            MessageBox.Show(LocalizationManager.Format($"تعذر تشغيل النظام بأمان.\n\n{ex.GetType().Name}: {ex.Message}\n\nلم يتم الرجوع إلى قاعدة بيانات غير مشفرة."),
                LocalizationManager.Translate("خطأ في بدء التشغيل"), MessageBoxButton.OK, MessageBoxImage.Error);
            _database?.Dispose();
            Shutdown(-1);
        }
    }

    private void StartAuthenticatedSession(byte[] databaseKey)
    {
        if (_paths is null) throw new InvalidOperationException("Application paths are not initialized.");
        try
        {
            _database = new SqlCipherDatabase(_paths.DatabasePath, databaseKey);
        }
        finally { CryptographicOperations.ZeroMemory(databaseKey); }

        // This call intentionally fails closed if the SQLCipher Community Edition native runtime is absent.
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
            MessageBox.Show(LocalizationManager.Format($"تعذر إعادة فتح العيادة بأمان.\n{ex.GetType().Name}: {ex.Message}"),
                LocalizationManager.Translate("قفل التطبيق"), MessageBoxButton.OK, MessageBoxImage.Error);
            oldWindow.Close();
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LocalizationManager.Current.Shutdown();
        _database?.Dispose();
        if (_ownsInstanceMutex)
        {
            try { _instanceMutex?.ReleaseMutex(); }
            catch (ApplicationException) { }
        }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
