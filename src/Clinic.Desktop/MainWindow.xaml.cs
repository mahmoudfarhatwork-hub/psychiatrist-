using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using Clinic.Application.Contracts;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Backup;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;
using Clinic.Desktop.Views;
using Microsoft.Win32;
using System.Windows.Threading;
using System.Windows.Input;

namespace Clinic.Desktop;

public partial class MainWindow : Window
{
    private readonly SqlCipherDatabase _database;
    private readonly SqlitePatientRepository _patients;
    private readonly SqliteSessionRepository _sessions;
    private readonly SqliteAppointmentRepository _appointments;
    private readonly BackupService _backup;
    private readonly BackupScheduleStore _backupScheduleStore;
    private readonly ScheduledBackupCoordinator _scheduledBackupCoordinator;
    private readonly string _patientFilesPath;
    private readonly ObservableCollection<Patient> _patientRows = [];
    private readonly ObservableCollection<SessionListItem> _sessionRows = [];
    private readonly ObservableCollection<Appointment> _appointmentRows = [];
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _appointmentReminderTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _backupScheduleTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly HashSet<Guid> _remindedAppointmentIds = [];
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private bool _lockRequested;
    private bool _nativeDialogOpen;
    private bool _longOperationActive;
    private bool _scheduledBackupRunning;
    private Window? _activeDialog;
    private static readonly TimeSpan IdleLockAfter = TimeSpan.FromMinutes(10);

    public event EventHandler? LockRequested;

    public MainWindow(SqlCipherDatabase database, ClinicPaths paths)
    {
        InitializeComponent();
        _database = database;
        _patientFilesPath = paths.PatientFilesPath;
        _patients = new SqlitePatientRepository(database);
        _sessions = new SqliteSessionRepository(database);
        _appointments = new SqliteAppointmentRepository(database);
        _backup = new BackupService(database, paths.PatientFilesPath, paths.RecoveryEnvelopePath, paths.BackupsPath);
        _backupScheduleStore = new BackupScheduleStore(paths.BackupSchedulePath);
        _scheduledBackupCoordinator = new ScheduledBackupCoordinator(_backup, _backupScheduleStore, paths.BackupsPath);
        LoadBackupScheduleSettings();
        PatientsGrid.ItemsSource = _patientRows;
        SessionsGrid.ItemsSource = _sessionRows;
        AppointmentsGrid.ItemsSource = _appointmentRows;
        TodayText.Text = DateTime.Now.ToString("dddd، dd MMMM yyyy");
        // InputManager observes activity in the main window AND owned modal windows.
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        _idleTimer.Tick += (_, _) => CheckIdleLock();
        _appointmentReminderTimer.Tick += CheckAppointmentReminders;
        _backupScheduleTimer.Tick += CheckScheduledBackup;
        Loaded += (_, _) => { RecordActivity(); _idleTimer.Start(); _appointmentReminderTimer.Start(); _backupScheduleTimer.Start(); RefreshAll(); };
        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            _appointmentReminderTimer.Stop();
            _backupScheduleTimer.Stop();
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            ClearSensitiveDataForLock();
        };
    }

    private Patient? SelectedPatient => PatientsGrid.SelectedItem as Patient;
    private Appointment? SelectedAppointment => AppointmentsGrid.SelectedItem as Appointment;
    private SessionListItem? SelectedSession => SessionsGrid.SelectedItem as SessionListItem;

    private void RefreshAll()
    {
        try
        {
            var patients = _patients.Search(PatientSearchBox.Text);
            _patientRows.Clear();
            foreach (var patient in patients) _patientRows.Add(patient);

            var sessions = _sessions.List();
            _sessionRows.Clear();
            foreach (var session in sessions) _sessionRows.Add(session);

            var from = DateTimeOffset.Now.Date;
            var appointments = _appointments.List(new DateTimeOffset(from), new DateTimeOffset(from.AddDays(45)));
            _appointmentRows.Clear();
            foreach (var appointment in appointments) _appointmentRows.Add(appointment);

            ActivePatientsCount.Text = patients.Count(x => x.Status == PatientStatus.Active).ToString();
            SessionsCount.Text = sessions.Count.ToString();
            TodayAppointmentsCount.Text = appointments.Count(x => x.StartsAt.ToLocalTime().Date == DateTime.Today && x.Status != AppointmentStatus.Cancelled).ToString();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void PatientSearch_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        try
        {
            _patientRows.Clear();
            foreach (var patient in _patients.Search(PatientSearchBox.Text)) _patientRows.Add(patient);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddPatient_Click(object sender, RoutedEventArgs e)
    {
        var editor = new PatientEditorWindow { Owner = this };
        if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
        try { _patients.Create(editor.Draft); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void EditPatient_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient) { ShowMessage("اختر مريضًا أولًا."); return; }
        var editor = new PatientEditorWindow(patient) { Owner = this };
        if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
        try { _patients.Update(patient.PatientId, editor.Draft); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ArchivePatient_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient) { ShowMessage("اختر مريضًا أولًا."); return; }
        if (MessageBox.Show("سيتم أرشفة الملف وليس حذفه. هل تريد المتابعة؟", "تأكيد الأرشفة", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { _patients.SetStatus(patient.PatientId, PatientStatus.Archived); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void OpenClinicalRecord_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient)
        {
            ShowMessage("اختر مريضًا من الجدول أولًا.");
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage("لا يمكن تعديل السجل السريري لملف مؤرشف.");
            return;
        }
        var window = new ClinicalRecordWindow(patient, _database, _patientFilesPath) { Owner = this };
        window.NativeFileDialogActivityChanged += isOpen =>
        {
            _nativeDialogOpen = isOpen;
            if (!isOpen) RecordActivity();
        };
        window.LongOperationActivityChanged += isBusy =>
        {
            _longOperationActive = isBusy;
            if (!isBusy) RecordActivity();
        };
        ShowOwnedDialog(window);
        RefreshAll();
    }

    private void OpenCustomFields_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient)
        {
            ShowMessage("اختر مريضًا من الجدول أولًا.");
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage("لا يمكن تعديل الحقول لملف مؤرشف.");
            return;
        }
        try
        {
            var window = new CustomFieldsWindow(patient, _database) { Owner = this };
            ShowOwnedDialog(window);
            RefreshAll();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void OpenCalendar_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = new AppointmentCalendarWindow(_appointments) { Owner = this };
            ShowOwnedDialog(window);
            RefreshAll();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void OpenPrescriptions_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient)
        {
            ShowMessage("اختر مريضًا من الجدول أولًا.");
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage("لا يمكن إصدار وصفة لملف مؤرشف.");
            return;
        }
        try
        {
            var window = new PrescriptionWindow(patient, _database) { Owner = this };
            window.NativePrintDialogActivityChanged += isOpen =>
            {
                _nativeDialogOpen = isOpen;
                if (!isOpen) RecordActivity();
            };
            ShowOwnedDialog(window);
            RefreshAll();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void OpenAssessments_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient)
        {
            ShowMessage("اختر مريضًا من الجدول أولًا.");
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage("لا يمكن إضافة تقييم إلى ملف مؤرشف.");
            return;
        }
        try
        {
            var window = new AssessmentWorkspaceWindow(patient, _database) { Owner = this };
            ShowOwnedDialog(window);
            RefreshAll();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddSession_Click(object sender, RoutedEventArgs e)
    {
        var patient = SelectedPatient;
        if (patient is null || patient.Status != PatientStatus.Active)
        {
            ShowMessage("افتح تبويب المرضى وحدد ملف مريض نشط أولًا.");
            MainTabs.SelectedIndex = 1;
            return;
        }
        var editor = new SessionEditorWindow(patient) { Owner = this };
        if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
        try { _sessions.Create(editor.Draft); RefreshAll(); MainTabs.SelectedIndex = 2; }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ReviseSession_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedSession;
        if (selected is null) { ShowMessage("اختر جلسة من الجدول أولًا."); return; }
        try
        {
            var patient = _patients.Get(selected.PatientId);
            var draft = _sessions.GetCurrentDraft(selected.SessionId);
            if (patient is null || draft is null) throw new InvalidOperationException("تعذر تحميل الجلسة أو ملف المريض.");
            var editor = new SessionEditorWindow(patient, draft) { Owner = this };
            if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
            _sessions.ReviseNotes(selected.SessionId, editor.Draft);
            RefreshAll();
            ShowMessage("تم حفظ إصدار جديد. الملاحظات السابقة ما زالت محفوظة في سجل الإصدارات.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ViewSessionHistory_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedSession;
        if (selected is null) { ShowMessage("اختر جلسة من الجدول أولًا."); return; }
        try
        {
            var versions = _sessions.ListNoteVersions(selected.SessionId);
            if (versions.Count == 0) { ShowMessage("لا توجد إصدارات ملاحظات لهذه الجلسة."); return; }
            var viewer = new SessionHistoryWindow(selected.PatientName, selected.SessionType, versions) { Owner = this };
            ShowOwnedDialog(viewer);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddAppointment_Click(object sender, RoutedEventArgs e)
    {
        var active = _patients.Search().Where(p => p.Status == PatientStatus.Active).ToList();
        if (active.Count == 0) { ShowMessage("أضف مريضًا نشطًا أولًا."); MainTabs.SelectedIndex = 1; return; }
        var editor = new AppointmentEditorWindow(active) { Owner = this };
        if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
        try { _appointments.Create(editor.Draft); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void MarkAttended_Click(object sender, RoutedEventArgs e) => SetAppointmentStatus(AppointmentStatus.Attended);
    private void MarkNoShow_Click(object sender, RoutedEventArgs e) => SetAppointmentStatus(AppointmentStatus.NoShow);
    private void CancelAppointment_Click(object sender, RoutedEventArgs e) => SetAppointmentStatus(AppointmentStatus.Cancelled);

    private void SetAppointmentStatus(AppointmentStatus status)
    {
        if (SelectedAppointment is not { } appointment) { ShowMessage("اختر موعدًا أولًا."); return; }
        try { _appointments.SetStatus(appointment.AppointmentId, status); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void LoadBackupScheduleSettings()
    {
        try
        {
            var settings = _backupScheduleStore.Load();
            AutoBackupEnabledInput.IsChecked = settings.Enabled;
            AutoBackupTimeInput.Text = settings.LocalTime;
            BackupRetentionInput.Text = settings.RetentionCount.ToString(CultureInfo.InvariantCulture);
            BackupScheduleStatusText.Text = settings.Enabled
                ? $"النسخ التلقائي مفعل يوميًا بعد {settings.LocalTime}. آخر نسخة ناجحة: {settings.LastSuccessLocalDate?.ToString("dd/MM/yyyy") ?? "لا توجد بعد"}."
                : "النسخ التلقائي متوقف.";
        }
        catch (Exception ex)
        {
            AutoBackupEnabledInput.IsChecked = false;
            AutoBackupTimeInput.Text = "18:00";
            BackupRetentionInput.Text = "14";
            BackupScheduleStatusText.Text = $"تعذر قراءة إعدادات النسخ التلقائي؛ تم إيقافه احترازيًا. احفظ إعدادات جديدة. ({ex.GetType().Name})";
        }
    }

    private void SaveBackupSchedule_Click(object sender, RoutedEventArgs e)
    {
        var localTime = AutoBackupTimeInput.Text.Trim();
        if (!TimeOnly.TryParseExact(localTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            ShowMessage("أدخل وقت النسخ بصيغة 24 ساعة مثل 18:30.");
            AutoBackupTimeInput.Focus();
            return;
        }
        if (!int.TryParse(BackupRetentionInput.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var retention) ||
            retention is < 1 or > 90)
        {
            ShowMessage("عدد النسخ المحتفظ بها يجب أن يكون رقمًا من 1 إلى 90.");
            BackupRetentionInput.Focus();
            return;
        }

        DateOnly? lastSuccess = null;
        try { lastSuccess = _backupScheduleStore.Load().LastSuccessLocalDate; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException) { }

        try
        {
            _backupScheduleStore.Save(new BackupScheduleSettings(
                AutoBackupEnabledInput.IsChecked == true,
                localTime,
                retention,
                lastSuccess));
            LoadBackupScheduleSettings();
            if (AutoBackupEnabledInput.IsChecked == true)
                BackupScheduleStatusText.Text += " ستتم المحاولة عند الموعد إذا كان البرنامج مفتوحًا، أو عند فتحه بعد الموعد.";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async void CheckScheduledBackup(object? sender, EventArgs e)
    {
        if (_scheduledBackupRunning || _longOperationActive || _nativeDialogOpen || _lockRequested)
            return;

        _scheduledBackupRunning = true;
        _longOperationActive = true;
        try
        {
            var result = await _scheduledBackupCoordinator.RunIfDueAsync(DateTimeOffset.Now);
            if (result.Status is ScheduledBackupStatus.Completed or ScheduledBackupStatus.Failed)
                BackupScheduleStatusText.Text = result.Message +
                    (result.BackupPath is null ? string.Empty : Environment.NewLine + result.BackupPath);
        }
        catch (Exception ex)
        {
            BackupScheduleStatusText.Text = $"تعذر تشغيل النسخ التلقائي: {ex.GetType().Name}.";
        }
        finally
        {
            _longOperationActive = false;
            _scheduledBackupRunning = false;
        }
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup", DefaultExt = ".pcbackup", FileName = $"ClinicBackup-{DateTime.Now:yyyyMMdd-HHmm}.pcbackup" };
        if (ShowNativeFileDialog(dialog) != true) return;
        if (_longOperationActive) return;
        _longOperationActive = true;
        try
        {
            BackupStatusText.Text = "جارٍ إنشاء نسخة متسقة والتحقق من ملفاتها...";
            var path = await _backup.CreateBackupAsync(dialog.FileName);
            var manifest = await _backup.VerifyBackupAsync(path);
            BackupStatusText.Text = $"تم إنشاء النسخة والتحقق من {manifest.Files.Count} ملف.\n{path}";
        }
        catch (Exception ex) { BackupStatusText.Text = "فشل إنشاء النسخة: " + ex.Message; }
        finally { _longOperationActive = false; RecordActivity(); }
    }

    private async void VerifyBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup" };
        if (ShowNativeFileDialog(dialog) != true) return;
        if (_longOperationActive) return;
        _longOperationActive = true;
        try
        {
            var manifest = await _backup.VerifyBackupAsync(dialog.FileName);
            BackupStatusText.Text = $"النسخة سليمة من ناحية البصمات. التاريخ: {manifest.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}. الملفات: {manifest.Files.Count}. لم تُجرَ استعادة فعلية.";
        }
        catch (Exception ex) { BackupStatusText.Text = "فشل التحقق: " + ex.Message; }
        finally { _longOperationActive = false; RecordActivity(); }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup" };
        if (ShowNativeFileDialog(dialog) != true) return;
        var confirm = MessageBox.Show(
            "سيتم استبدال بيانات العيادة الحالية بمحتويات النسخة المختارة. سيُنشئ البرنامج نسخة أمان من الوضع الحالي أولًا. هل تريد المتابعة؟",
            "تأكيد الاستعادة", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        if (_longOperationActive) return;
        _longOperationActive = true;
        try
        {
            BackupStatusText.Text = "جارٍ التحقق وإنشاء نسخة أمان ثم الاستعادة...";
            var safetyBackup = await _backup.RestoreBackupAsync(dialog.FileName);
            RefreshAll();
            BackupStatusText.Text = $"تمت الاستعادة والتحقق. نسخة ما قبل الاستعادة محفوظة هنا:\n{safetyBackup}";
        }
        catch (Exception ex) { BackupStatusText.Text = "فشلت الاستعادة ولم يُعلن اكتمالها: " + ex.Message; }
        finally { _longOperationActive = false; RecordActivity(); }
    }

    private void OpenFinance_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var patients = _patients.Search().Where(p => p.Status == PatientStatus.Active).ToList();
            var window = new FinanceWindow(_database, patients) { Owner = this };
            ShowOwnedDialog(window);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void LockNow_Click(object sender, RoutedEventArgs e) => RequestLock();

    private bool? ShowNativeFileDialog(CommonDialog dialog)
    {
        _nativeDialogOpen = true;
        try { return dialog.ShowDialog(this); }
        finally
        {
            _nativeDialogOpen = false;
            RecordActivity();
        }
    }

    private bool ShowOwnedDialog(Window dialog)
    {
        if (_lockRequested) return false;
        _activeDialog = dialog;
        try { return dialog.ShowDialog() == true; }
        finally { if (ReferenceEquals(_activeDialog, dialog)) _activeDialog = null; }
    }

    public void ClearSensitiveDataForLock()
    {
        // Close any patient/session editor before disposing the encrypted database.
        try { _activeDialog?.Close(); } catch (InvalidOperationException) { }
        _activeDialog = null;
        _patientRows.Clear();
        _sessionRows.Clear();
        _appointmentRows.Clear();
        PatientSearchBox.Clear();
        PatientsGrid.SelectedItem = null;
        SessionsGrid.SelectedItem = null;
        AppointmentsGrid.SelectedItem = null;
        BackupStatusText.Text = string.Empty;
        ActivePatientsCount.Text = "0";
        SessionsCount.Text = "0";
        TodayAppointmentsCount.Text = "0";
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseButtonEventArgs or MouseWheelEventArgs or KeyEventArgs or TouchEventArgs)
            RecordActivity();
    }

    private void RecordActivity() => _lastActivityUtc = DateTime.UtcNow;

    private void CheckAppointmentReminders(object? sender, EventArgs e)
    {
        // Keep reminder content generic so patient names never appear in desktop notifications.
        if (!IsLoaded || _lockRequested || _nativeDialogOpen || _longOperationActive || _activeDialog is not null)
            return;

        try
        {
            var now = DateTimeOffset.Now;
            var upcoming = _appointments.List(now, now.AddMinutes(10))
                .Where(x => x.Status == AppointmentStatus.Booked)
                .OrderBy(x => x.StartsAt)
                .ToArray();
            foreach (var appointment in upcoming)
            {
                if (!_remindedAppointmentIds.Add(appointment.AppointmentId)) continue;
                MessageBox.Show(
                    $"لديك موعد محجوز يبدأ الساعة {appointment.StartsAt.ToLocalTime():HH:mm}.",
                    "تذكير موعد محلي", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch
        {
            // A reminder lookup must not interrupt normal clinical work.
        }
    }

    private void CheckIdleLock()
    {
        // Common Windows file dialogs are native modal windows; defer the lock until they close.
        // Do not dispose the database key while a backup/restore task is using live connections.
        if (_nativeDialogOpen || _longOperationActive || _lockRequested) return;
        if (DateTime.UtcNow - _lastActivityUtc >= IdleLockAfter) RequestLock();
    }

    private void RequestLock()
    {
        if (_lockRequested) return;
        _lockRequested = true;
        _idleTimer.Stop();
        LockRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private static void ShowError(Exception ex) => MessageBox.Show(
        $"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
    private static void ShowMessage(string message) => MessageBox.Show(message, "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
}
