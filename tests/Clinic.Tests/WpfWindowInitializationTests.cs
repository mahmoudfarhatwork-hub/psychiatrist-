using System.Security.Cryptography;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using Clinic.Desktop;
using Clinic.Desktop.Views;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Backup;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;
using Xunit;

namespace Clinic.Tests;

/// <summary>
/// Loads every WPF window on a Windows STA thread using a synthetic SQLCipher profile.
/// This catches XAML/resource/constructor failures; it does not simulate clicks or certify
/// visual layout, printer drivers, accessibility, or a human end-to-end desktop session.
/// </summary>
[Collection("WPF window initialization")]
public sealed class WpfWindowInitializationTests
{
    [Fact]
    public void EveryWpfWindowInitializesOnWindowsStaWithSyntheticEncryptedProfile()
    {
        Exception? failure = null;
        using var completed = new ManualResetEventSlim();

        var thread = new Thread(() =>
        {
            try
            {
                InitializeAllWindows();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                completed.Set();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Name = "Clinic WPF initialization acceptance";
        thread.Start();

        Assert.True(completed.Wait(TimeSpan.FromSeconds(60)), "WPF window initialization exceeded 60 seconds.");
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "WPF STA thread did not terminate.");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void InitializeAllWindows()
    {
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var root = Path.Combine(Path.GetTempPath(), "ClinicWpfSmoke", Guid.NewGuid().ToString("N"));
        byte[]? databaseKey = null;
        var windows = new List<Window>();

        try
        {
            SqlCipherNativeProvider.Initialize();
            var paths = new ClinicPaths(root);
            var security = new SecurityBootstrap(paths);

            using (var setup = security.PrepareFirstRun("Clinic-WPF-Smoke-Password-2026"))
            {
                databaseKey = setup.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(setup);
            }

            using var database = new SqlCipherDatabase(paths.DatabasePath, databaseKey);
            CryptographicOperations.ZeroMemory(databaseKey);
            databaseKey = null;
            database.Initialize();

            var patients = new SqlitePatientRepository(database);
            var patient = patients.Create(new PatientDraft(
                "Synthetic WPF Smoke Patient", null, null, null, null, null, null));

            var clinicalRepository = new SqliteClinicalRecordRepository(database);
            clinicalRepository.SaveHistoryVersion(patient.PatientId,
                new PatientClinicalHistoryDraft(
                    "Synthetic smoke complaint", "Synthetic history", "Synthetic course",
                    null, null, null, null, null, null, null));
            var clinicalVersions = clinicalRepository.ListHistoryVersions(patient.PatientId);

            var sessionRepository = new SqliteSessionRepository(database);
            var sessionId = sessionRepository.Create(new SessionDraft(
                patient.PatientId, DateTimeOffset.UtcNow, 45, "Synthetic follow-up",
                "Synthetic subjective note", "Synthetic assessment",
                "Synthetic progress", "Synthetic goal", "Synthetic plan", "Synthetic follow-up"));
            var sessionDraft = sessionRepository.GetCurrentDraft(sessionId)
                ?? throw new InvalidOperationException("Synthetic session did not reload.");
            var sessionVersions = sessionRepository.ListNoteVersions(sessionId);

            var backupRestore = new CleanInstallBackupRestoreService(paths, security);
            var image = new DrawingImage(new GeometryDrawing(
                Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, 1))));

            windows.Add(new AppointmentCalendarWindow(new SqliteAppointmentRepository(database)));
            windows.Add(new AppointmentEditorWindow([patient]));
            windows.Add(new AssessmentWorkspaceWindow(patient, database));
            windows.Add(new AttachmentPreviewWindow("synthetic-preview.png", image));
            windows.Add(new CleanInstallRestoreWindow(backupRestore));
            windows.Add(new ClinicalHistoryVersionsWindow(patient.FullName, patient.FileNumber, clinicalVersions));
            windows.Add(new ClinicalRecordWindow(patient, database, paths.PatientFilesPath));
            windows.Add(new CustomFieldsWindow(patient, database));
            windows.Add(new FinanceWindow(database, [patient]));
            windows.Add(new LoginWindow(security));
            windows.Add(new PatientEditorWindow(patient));
            windows.Add(new PrescriptionWindow(patient, database));
            windows.Add(new RecoveryWindow(security));
            windows.Add(new SessionEditorWindow(patient, sessionDraft));
            windows.Add(new SessionHistoryWindow(patient.FullName, sessionDraft.SessionType, sessionVersions));
            windows.Add(new SetupWindow(security, backupRestore));
            windows.Add(new MainWindow(database, paths));

            Assert.Equal(17, windows.Count);
            foreach (var window in windows)
            {
                Assert.NotNull(window.Content);
                Assert.NotNull(window.Title);
            }
        }
        finally
        {
            for (var index = windows.Count - 1; index >= 0; index--)
            {
                try { windows[index].Close(); }
                catch (InvalidOperationException) { }
            }

            if (databaseKey is not null)
                CryptographicOperations.ZeroMemory(databaseKey);
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch (IOException) { }
        }
    }
}

[CollectionDefinition("WPF window initialization", DisableParallelization = true)]
public sealed class WpfWindowInitializationCollection { }
