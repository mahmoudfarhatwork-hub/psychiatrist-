using Clinic.Desktop.Localization;
using System.Collections.ObjectModel;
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
    private readonly AutomaticBackupService _automaticBackup;
    private readonly string _patientFilesPath;
    private readonly ObservableCollection<Patient> _patientRows = [];
    private readonly ObservableCollection<SessionListItem> _sessionRows = [];
    private readonly ObservableCollection<Appointment> _appointmentRows = [];
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _appointmentReminderTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _automaticBackupTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    private readonly HashSet<Guid> _remindedAppointmentIds = [];
    private DateOnly? _automaticBackupCompletedDate;
    private DateTime _nextAutomaticBackupAttemptUtc = DateTime.MinValue;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private bool _lockRequested;
    private bool _nativeDialogOpen;
    private bool _longOperationActive;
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
        _automaticBackup = new AutomaticBackupService(_backup, paths.BackupsPath, retentionDays: 30);
        PatientsGrid.ItemsSource = _patientRows;
        SessionsGrid.ItemsSource = _sessionRows;
        AppointmentsGrid.ItemsSource = _appointmentRows;
        UpdateTodayText();
        LocalizationManager.Current.PropertyChanged += Localization_PropertyChanged;
        // InputManager observes activity in the main window AND owned modal windows.
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        _idleTimer.Tick += (_, _) => CheckIdleLock();
        _appointmentReminderTimer.Tick += CheckAppointmentReminders;
        _automaticBackupTimer.Tick += CheckAutomaticBackup;
        Loaded += (_, _) =>
        {
            RecordActivity();
            _idleTimer.Start();
            _appointmentReminderTimer.Start();
            _automaticBackupTimer.Start();
            RefreshAll();
            _ = RunAutomaticBackupIfDueAsync();
        };
        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            _appointmentReminderTimer.Stop();
            _automaticBackupTimer.Stop();
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            LocalizationManager.Current.PropertyChanged -= Localization_PropertyChanged;
            ClearSensitiveDataForLock();
        };
    }


    private void Localization_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalizationManager.LanguageCode))
        {
            UpdateTodayText();
            PatientsGrid.Items.Refresh();
            SessionsGrid.Items.Refresh();
            AppointmentsGrid.Items.Refresh();
        }
    }

    private void UpdateTodayText() =>
        TodayText.Text = DateTime.Now.ToString("dddd, dd MMMM yyyy", LocalizationManager.Current.Culture);

    private Patient? SelectedPatient => PatientsGrid.SelectedItem as Patient ?? PatientsGrid.CurrentItem as Patient;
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
        if (SelectedPatient is not { } patient) { ShowMessage(LocalizationManager.Translate("اختر مريضًا أولًا.")); return; }
        var editor = new PatientEditorWindow(patient) { Owner = this };
        if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
        try { _patients.Update(patient.PatientId, editor.Draft); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ArchivePatient_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient) { ShowMessage(LocalizationManager.Translate("اختر مريضًا أولًا.")); return; }
        if (MessageBox.Show(LocalizationManager.Translate("سيتم أرشفة الملف وليس حذفه. هل تريد المتابعة؟"), LocalizationManager.Translate("تأكيد الأرشفة"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { _patients.SetStatus(patient.PatientId, PatientStatus.Archived); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void OpenClinicalRecord_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPatient is not { } patient)
        {
            ShowMessage(LocalizationManager.Translate("اختر مريضًا من الجدول أولًا."));
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage(LocalizationManager.Translate("لا يمكن تعديل السجل السريري لملف مؤرشف."));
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
            ShowMessage(LocalizationManager.Translate("اختر مريضًا من الجدول أولًا."));
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage(LocalizationManager.Translate("لا يمكن تعديل الحقول لملف مؤرشف."));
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
            ShowMessage(LocalizationManager.Translate("اختر مريضًا من الجدول أولًا."));
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage(LocalizationManager.Translate("لا يمكن إصدار وصفة لملف مؤرشف."));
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
            ShowMessage(LocalizationManager.Translate("اختر مريضًا من الجدول أولًا."));
            MainTabs.SelectedIndex = 1;
            return;
        }
        if (patient.Status == PatientStatus.Archived)
        {
            ShowMessage(LocalizationManager.Translate("لا يمكن إضافة تقييم إلى ملف مؤرشف."));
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
            ShowMessage(LocalizationManager.Translate("افتح تبويب المرضى وحدد ملف مريض نشط أولًا."));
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
        if (selected is null) { ShowMessage(LocalizationManager.Translate("اختر جلسة من الجدول أولًا.")); return; }
        try
        {
            var patient = _patients.Get(selected.PatientId);
            var draft = _sessions.GetCurrentDraft(selected.SessionId);
            if (patient is null || draft is null) throw new InvalidOperationException(LocalizationManager.Translate("تعذر تحميل الجلسة أو ملف المريض."));
            if (patient.Status == PatientStatus.Archived)
                throw new InvalidOperationException(LocalizationManager.Translate("لا يمكن تعديل جلسة مرتبطة بملف مريض مؤرشف."));
            if (!string.Equals(selected.Status, SessionStatus.Draft.ToString(), StringComparison.Ordinal))
                throw new InvalidOperationException(LocalizationManager.Translate("لا يمكن تعديل جلسة مكتملة أو ملغاة."));
            var editor = new SessionEditorWindow(patient, draft) { Owner = this };
            if (!ShowOwnedDialog(editor) || editor.Draft is null) return;
            _sessions.ReviseNotes(selected.SessionId, editor.Draft);
            RefreshAll();
            ShowMessage(LocalizationManager.Translate("تم حفظ إصدار جديد. الملاحظات السابقة ما زالت محفوظة في سجل الإصدارات."));
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void CompleteSession_Click(object sender, RoutedEventArgs e) => SetSessionStatus(SessionStatus.Completed);
    private void CancelSession_Click(object sender, RoutedEventArgs e) => SetSessionStatus(SessionStatus.Cancelled);

    private void SetSessionStatus(SessionStatus status)
    {
        if (SelectedSession is not { } session) { ShowMessage(LocalizationManager.Translate("اختر جلسة أولًا.")); return; }
        if (!string.Equals(session.Status, SessionStatus.Draft.ToString(), StringComparison.Ordinal))
        { ShowMessage(LocalizationManager.Translate("الجلسة مكتملة أو ملغاة بالفعل.")); return; }
        var action = status == SessionStatus.Completed ? LocalizationManager.Translate("إكمال") : LocalizationManager.Translate("إلغاء");
        if (MessageBox.Show(LocalizationManager.Format($"هل تريد {action} الجلسة المحددة؟ لن يمكن تعديل ملاحظاتها بعد ذلك."), LocalizationManager.Translate("تأكيد حالة الجلسة"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { _sessions.SetStatus(session.SessionId, status); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ViewSessionHistory_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedSession;
        if (selected is null) { ShowMessage(LocalizationManager.Translate("اختر جلسة من الجدول أولًا.")); return; }
        try
        {
            var versions = _sessions.ListNoteVersions(selected.SessionId);
            if (versions.Count == 0) { ShowMessage(LocalizationManager.Translate("لا توجد إصدارات ملاحظات لهذه الجلسة.")); return; }
            var viewer = new SessionHistoryWindow(selected.PatientName, selected.SessionType, versions) { Owner = this };
            ShowOwnedDialog(viewer);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddAppointment_Click(object sender, RoutedEventArgs e)
    {
        var active = _patients.Search().Where(p => p.Status == PatientStatus.Active).ToList();
        if (active.Count == 0) { ShowMessage(LocalizationManager.Translate("أضف مريضًا نشطًا أولًا.")); MainTabs.SelectedIndex = 1; return; }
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
        if (SelectedAppointment is not { } appointment) { ShowMessage(LocalizationManager.Translate("اختر موعدًا أولًا.")); return; }
        try { _appointments.SetStatus(appointment.AppointmentId, status); RefreshAll(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private async void CheckAutomaticBackup(object? sender, EventArgs e) =>
        await RunAutomaticBackupIfDueAsync();

    private async Task RunAutomaticBackupIfDueAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_automaticBackupCompletedDate == today ||
            DateTime.UtcNow < _nextAutomaticBackupAttemptUtc ||
            _lockRequested || _nativeDialogOpen || _longOperationActive || _activeDialog is not null)
            return;

        _longOperationActive = true;
        IsEnabled = false;
        try
        {
            var result = await _automaticBackup.RunDailyBackupAsync(DateTimeOffset.Now);
            _automaticBackupCompletedDate = today;
            var message = result.Created
                ? LocalizationManager.Translate("تم إنشاء النسخة التلقائية والتحقق من بصماتها وتشفيرها بمفتاح التثبيت الحالي؛ لم يُختبر مفتاح الاستعادة.")
                : LocalizationManager.Translate("نسخة اليوم موجودة واجتازت فحص البصمات والتشفير بمفتاح التثبيت الحالي؛ لم يُختبر مفتاح الاستعادة.");
            if (result.PrunedCount > 0)
                message += LocalizationManager.Format($" تم حذف {result.PrunedCount} نسخة تلقائية تجاوزت فترة الاحتفاظ.");
            BackupStatusText.Text = $"{message}\n{result.BackupPath}";
        }
        catch (Exception ex)
        {
            _nextAutomaticBackupAttemptUtc = DateTime.UtcNow.AddHours(2);
            BackupStatusText.Text = LocalizationManager.Translate("تعذر إكمال النسخ التلقائي. سيُعاد المحاولة لاحقًا؛ استخدم النسخ اليدوي عند الحاجة. ") + ex.Message;
        }
        finally
        {
            _longOperationActive = false;
            IsEnabled = true;
        }
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup", DefaultExt = ".pcbackup", FileName = $"ClinicBackup-{DateTime.Now:yyyyMMdd-HHmm}.pcbackup" };
        if (ShowNativeFileDialog(dialog) != true) return;
        if (_longOperationActive) return;
        _longOperationActive = true;
        IsEnabled = false;
        try
        {
            BackupStatusText.Text = LocalizationManager.Translate("جارٍ إنشاء نسخة متسقة والتحقق من ملفاتها...");
            var path = await _backup.CreateBackupAsync(dialog.FileName);
            var manifest = await _backup.VerifyBackupAsync(path);
            BackupStatusText.Text = LocalizationManager.Format($"تم إنشاء النسخة وفحص {manifest.Files.Count} ملف بالبصمات ومفتاح التثبيت الحالي. لم يُختبر مفتاح الاستعادة.\n{path}");
        }
        catch (Exception ex) { BackupStatusText.Text = LocalizationManager.Translate("فشل إنشاء النسخة: ") + ex.Message; }
        finally { _longOperationActive = false; IsEnabled = true; RecordActivity(); }
    }

    private async void VerifyBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup" };
        if (ShowNativeFileDialog(dialog) != true) return;
        var recoveryPrompt = new RecoveryCodePromptWindow { Owner = this };
        if (ShowOwnedDialog(recoveryPrompt) != true || string.IsNullOrWhiteSpace(recoveryPrompt.RecoveryCode)) return;
        if (_longOperationActive) return;
        _longOperationActive = true;
        IsEnabled = false;
        try
        {
            var manifest = await _backup.VerifyBackupAsync(dialog.FileName, recoveryPrompt.RecoveryCode);
            BackupStatusText.Text = LocalizationManager.Format($"تم التحقق من البصمات والتشفير ومفتاح الاستعادة. التاريخ: {manifest.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}. الملفات: {manifest.Files.Count}. لم تُجرَ استعادة فعلية.");
        }
        catch (Exception ex) { BackupStatusText.Text = LocalizationManager.Translate("فشل التحقق: ") + ex.Message; }
        finally { _longOperationActive = false; IsEnabled = true; RecordActivity(); }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Psychiatric Clinic Backup (*.pcbackup)|*.pcbackup" };
        if (ShowNativeFileDialog(dialog) != true) return;
        var confirm = MessageBox.Show(
            LocalizationManager.Translate("سيتم استبدال بيانات العيادة الحالية بمحتويات النسخة المختارة. سيُنشئ البرنامج نسخة أمان من الوضع الحالي أولًا. هل تريد المتابعة؟"),
            LocalizationManager.Translate("تأكيد الاستعادة"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        if (_longOperationActive) return;
        _longOperationActive = true;
        IsEnabled = false;
        try
        {
            BackupStatusText.Text = LocalizationManager.Translate("جارٍ التحقق وإنشاء نسخة أمان ثم الاستعادة...");
            var safetyBackup = await _backup.RestoreBackupAsync(dialog.FileName);
            RefreshAll();
            BackupStatusText.Text = LocalizationManager.Format($"تمت الاستعادة والتحقق. نسخة ما قبل الاستعادة محفوظة هنا:\n{safetyBackup}");
        }
        catch (Exception ex) { BackupStatusText.Text = LocalizationManager.Translate("فشلت الاستعادة ولم يُعلن اكتمالها: ") + ex.Message; }
        finally { _longOperationActive = false; IsEnabled = true; RecordActivity(); }
    }

    private void OpenFinance_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Paused patients cannot receive new sessions/bookings, but existing balances
            // still need to be settled. Only archived patients are excluded from finance.
            var patients = _patients.Search().Where(p => p.Status != PatientStatus.Archived).ToList();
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
                    LocalizationManager.Format($"لديك موعد محجوز يبدأ الساعة {appointment.StartsAt.ToLocalTime():HH:mm}."),
                    LocalizationManager.Translate("تذكير موعد محلي"), MessageBoxButton.OK, MessageBoxImage.Information);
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

    private void OpenThirdPartyLicenses_Click(object sender, RoutedEventArgs e)
    {
        var window = new ThirdPartyLicensesWindow { Owner = this };
        window.ShowDialog();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private static void ShowError(Exception ex) => MessageBox.Show(
        LocalizationManager.Format($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}"), LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
    private static void ShowMessage(string message) => MessageBox.Show(message, LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
}
