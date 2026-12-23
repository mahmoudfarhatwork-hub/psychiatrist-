using Clinic.Desktop.Localization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Win32;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;

namespace Clinic.Desktop.Views;

public partial class ClinicalRecordWindow : Window
{
    private readonly Patient _patient;
    private readonly SqliteClinicalRecordRepository _repository;
    private readonly SqliteTreatmentPlanRepository _plans;
    private readonly SqliteConsentRepository _consents;
    private readonly SqliteAttachmentRepository _attachments;
    private readonly SqlCipherDatabase _repositoryDatabase;

    public event Action<bool>? NativeFileDialogActivityChanged;
    public event Action<bool>? LongOperationActivityChanged;

    public ClinicalRecordWindow(Patient patient, SqlCipherDatabase database, string patientFilesDirectory)
    {
        InitializeComponent();
        _patient = patient;
        _repositoryDatabase = database;
        _repository = new SqliteClinicalRecordRepository(database);
        _plans = new SqliteTreatmentPlanRepository(database);
        _consents = new SqliteConsentRepository(database);
        _attachments = new SqliteAttachmentRepository(database, patientFilesDirectory);
        PatientHeader.Text = $"{patient.FullName}  •  {patient.FileNumber}";
        DiagnosisStatusInput.SelectedIndex = 0;
        LoadAll();
    }

    private void LoadAll()
    {
        var history = _repository.GetCurrentHistory(_patient.PatientId);
        if (history is null)
        {
            HistoryVersionText.Text = LocalizationManager.Translate("لا يوجد تاريخ سريري مسجل بعد. أول حفظ سيُنشئ الإصدار 1.");
        }
        else
        {
            ChiefComplaintInput.Text = history.ChiefComplaint;
            PsychiatricHistoryInput.Text = history.PsychiatricHistory;
            SymptomCourseInput.Text = history.SymptomCourse;
            FamilySocialInput.Text = history.FamilySocialHistory;
            MedicalSummaryInput.Text = history.MedicalSummary;
            SurgeriesInput.Text = history.Surgeries;
            ChronicConditionsInput.Text = history.ChronicConditions;
            AllergiesInput.Text = history.Allergies;
            CurrentMedicationsInput.Text = history.CurrentMedications;
            PreviousMedicationsInput.Text = history.PreviousMedications;
            HistoryVersionText.Text = LocalizationManager.Format($"الإصدار الحالي: {history.VersionNo} — {history.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}. أي حفظ سينشئ إصدارًا جديدًا.");
        }
        DiagnosesGrid.ItemsSource = _repository.ListDiagnoses(_patient.PatientId);
        MedicationsGrid.ItemsSource = _repository.ListMedications(_patient.PatientId);
        PlansGrid.ItemsSource = _plans.ListPlans(_patient.PatientId);
        ConsentsGrid.ItemsSource = _consents.List(_patient.PatientId);
        RefreshAttachmentLists();
    }

    private void ViewHistoryVersions_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var versions = _repository.ListHistoryVersions(_patient.PatientId);
            if (versions.Count == 0)
            {
                MessageBox.Show(LocalizationManager.Translate("لا توجد إصدارات سابقة للتاريخ الطبي والنفسي."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var viewer = new ClinicalHistoryVersionsWindow(_patient.FullName, _patient.FileNumber, versions) { Owner = this };
            viewer.ShowDialog();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void SaveHistory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var version = _repository.SaveHistoryVersion(_patient.PatientId, new PatientClinicalHistoryDraft(
                Clean(ChiefComplaintInput.Text), Clean(PsychiatricHistoryInput.Text), Clean(SymptomCourseInput.Text),
                Clean(FamilySocialInput.Text), Clean(MedicalSummaryInput.Text), Clean(SurgeriesInput.Text),
                Clean(ChronicConditionsInput.Text), Clean(AllergiesInput.Text), Clean(CurrentMedicationsInput.Text),
                Clean(PreviousMedicationsInput.Text)));
            HistoryVersionText.Text = LocalizationManager.Format($"تم حفظ الإصدار {version}. السجل السابق ما زال محفوظًا.");
            MessageBox.Show(LocalizationManager.Translate("تم حفظ إصدار جديد من التاريخ الطبي والنفسي."), LocalizationManager.Translate("تم الحفظ"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void PlansGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PlansGrid.SelectedItem is not TreatmentPlan selected)
        {
            GoalsGrid.ItemsSource = null;
            return;
        }
        GoalsGrid.ItemsSource = _plans.ListGoals(selected.PlanId);
    }

    private void CreatePlan_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PlanDescriptionInput.Text))
        {
            MessageBox.Show(LocalizationManager.Translate("أدخل وصف الخطة العلاجية."), LocalizationManager.Translate("بيانات ناقصة"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var status = (PlanStatusInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Active";
            var started = DateOnly.FromDateTime(PlanStartedInput.SelectedDate ?? DateTime.Today);
            DateOnly? review = PlanReviewInput.SelectedDate is { } reviewDate ? DateOnly.FromDateTime(reviewDate) : null;
            _plans.CreatePlan(_patient.PatientId, new TreatmentPlanDraft(PlanDescriptionInput.Text, status, started, review));
            PlanDescriptionInput.Clear();
            PlanStartedInput.SelectedDate = DateTime.Today;
            PlanReviewInput.SelectedDate = null;
            PlansGrid.ItemsSource = _plans.ListPlans(_patient.PatientId);
            PlanStatusText.Text = LocalizationManager.Translate("تم إنشاء الخطة العلاجية.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddGoal_Click(object sender, RoutedEventArgs e)
    {
        if (PlansGrid.SelectedItem is not TreatmentPlan plan)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر خطة علاجية أولًا."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            _plans.AddGoal(plan.PlanId, GoalTextInput.Text);
            GoalTextInput.Clear();
            GoalsGrid.ItemsSource = _plans.ListGoals(plan.PlanId);
            PlanStatusText.Text = LocalizationManager.Translate("تمت إضافة الهدف للخطة.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void UpdateGoal_Click(object sender, RoutedEventArgs e)
    {
        if (GoalsGrid.SelectedItem is not TreatmentGoal goal)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر هدفًا من الجدول أولًا."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var status = (GoalStatusInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "InProgress";
            _plans.UpdateGoal(goal.GoalId, status, Clean(GoalReviewNotesInput.Text));
            if (PlansGrid.SelectedItem is TreatmentPlan plan) GoalsGrid.ItemsSource = _plans.ListGoals(plan.PlanId);
            PlanStatusText.Text = LocalizationManager.Translate("تم تحديث متابعة الهدف.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddConsent_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var method = (ConsentMethodInput.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            var evidenceId = ConsentEvidenceAttachmentInput.SelectedValue is Guid selectedEvidence
                ? selectedEvidence
                : (Guid?)null;
            _consents.Add(_patient.PatientId, new PatientConsentDraft(
                ConsentTypeInput.Text, ConsentVersionInput.Text, method, Clean(ConsentNotesInput.Text), evidenceId));
            ConsentTypeInput.Clear();
            ConsentNotesInput.Clear();
            ConsentEvidenceAttachmentInput.SelectedIndex = -1;
            ConsentsGrid.ItemsSource = _consents.List(_patient.PatientId);
            ConsentStatusText.Text = LocalizationManager.Translate("تم تسجيل الموافقة مع الاحتفاظ بنوع النموذج وإصداره وتاريخ التسجيل.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void WithdrawConsent_Click(object sender, RoutedEventArgs e)
    {
        if (ConsentsGrid.SelectedItem is not PatientConsent selected)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر موافقة من السجل أولًا."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (selected.IsWithdrawn)
        {
            MessageBox.Show(LocalizationManager.Translate("تم سحب هذه الموافقة بالفعل."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(LocalizationManager.Translate("سيتم تسجيل سحب الموافقة مع الاحتفاظ بسجلها. هل تريد المتابعة؟"), LocalizationManager.Translate("تأكيد"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _consents.Withdraw(selected.ConsentId, Clean(ConsentNotesInput.Text));
            ConsentsGrid.ItemsSource = _consents.List(_patient.PatientId);
            ConsentStatusText.Text = LocalizationManager.Translate("تم تسجيل سحب الموافقة. لم يتم حذف السجل الأصلي.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddDiagnosis_Click(object sender, RoutedEventArgs e)
    {
        var status = (DiagnosisStatusInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Active";
        try
        {
            _repository.AddDiagnosis(_patient.PatientId, new PatientDiagnosisDraft(
                DiagnosisDescriptionInput.Text, Clean(DiagnosisCodeInput.Text), status, Clean(DiagnosisNotesInput.Text)));
            DiagnosisDescriptionInput.Clear(); DiagnosisCodeInput.Clear(); DiagnosisNotesInput.Clear();
            DiagnosesGrid.ItemsSource = _repository.ListDiagnoses(_patient.PatientId);
            DiagnosisStatusText.Text = LocalizationManager.Translate("تم تسجيل التشخيص.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddMedication_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _repository.AddMedication(_patient.PatientId, new PatientMedicationDraft(
                MedicationNameInput.Text, Clean(MedicationDoseInput.Text), Clean(MedicationInstructionsInput.Text),
                MedicationStartInput.SelectedDate is { } date ? DateOnly.FromDateTime(date) : null));
            MedicationNameInput.Clear(); MedicationDoseInput.Clear(); MedicationInstructionsInput.Clear(); MedicationStartInput.SelectedDate = null;
            MedicationsGrid.ItemsSource = _repository.ListMedications(_patient.PatientId);
            MedicationStatusText.Text = LocalizationManager.Translate("تمت إضافة سجل الدواء. أدخل البيانات كما قررها الطبيب.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void DiscontinueMedication_Click(object sender, RoutedEventArgs e)
    {
        if (MedicationsGrid.SelectedItem is not PatientMedication selected)
        {
            MessageBox.Show(LocalizationManager.Translate("حدد سجل دواء أولًا."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(LocalizationManager.Translate("سيتم تسجيل الدواء كموقوف مع الاحتفاظ بسجله. هل تريد المتابعة؟"), LocalizationManager.Translate("تأكيد"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _repository.DiscontinueMedication(selected.MedicationId);
            MedicationsGrid.ItemsSource = _repository.ListMedications(_patient.PatientId);
            MedicationStatusText.Text = LocalizationManager.Translate("تم تسجيل إيقاف الدواء.");
        }
        catch (Exception ex) { ShowError(ex); }
    }


    private void PrintClinicalSummary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PrintDialog();
        NativeFileDialogActivityChanged?.Invoke(true);
        try
        {
            if (dialog.ShowDialog() != true) return;
            var document = BuildClinicalSummary();
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator,
                $"Clinical-Summary-{_patient.FileNumber}");
            MessageBox.Show(LocalizationManager.Translate("تم إرسال الملخص إلى الطابعة المختارة. يمكن اختيار Microsoft Print to PDF لحفظ نسخة PDF محلية."),
                LocalizationManager.Translate("تم الإرسال"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex); }
        finally { NativeFileDialogActivityChanged?.Invoke(false); }
    }

    private FlowDocument BuildClinicalSummary()
    {
        var document = new FlowDocument
        {
            FlowDirection = LocalizationManager.Current.FlowDirection,
            FontFamily = new System.Windows.Media.FontFamily("Arial"),
            FontSize = 12,
            PagePadding = new Thickness(42)
        };
        AddReportHeading(document, LocalizationManager.Translate("الملخص الطبي والنفسي"));
        AddReportLine(document, LocalizationManager.Translate("اسم المريض"), _patient.FullName);
        AddReportLine(document, LocalizationManager.Translate("رقم الملف"), _patient.FileNumber);
        AddReportLine(document, LocalizationManager.Translate("تاريخ استخراج التقرير"), DateTime.Now.ToString("dd/MM/yyyy HH:mm", LocalizationManager.Current.Culture));

        AddReportHeading(document, LocalizationManager.Translate("التاريخ الطبي والنفسي"));
        var history = _repository.GetCurrentHistory(_patient.PatientId);
        if (history is null)
            AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا يوجد تاريخ طبي أو نفسي مسجل."));
        else
        {
            AddReportLine(document, LocalizationManager.Translate("الشكوى الأساسية"), history.ChiefComplaint);
            AddReportLine(document, LocalizationManager.Translate("التاريخ النفسي السابق"), history.PsychiatricHistory);
            AddReportLine(document, LocalizationManager.Translate("مسار الأعراض"), history.SymptomCourse);
            AddReportLine(document, LocalizationManager.Translate("التاريخ العائلي والاجتماعي"), history.FamilySocialHistory);
            AddReportLine(document, LocalizationManager.Translate("ملخص التاريخ الطبي"), history.MedicalSummary);
            AddReportLine(document, LocalizationManager.Translate("العمليات السابقة"), history.Surgeries);
            AddReportLine(document, LocalizationManager.Translate("الأمراض المزمنة"), history.ChronicConditions);
            AddReportLine(document, LocalizationManager.Translate("الحساسية"), history.Allergies);
            AddReportLine(document, LocalizationManager.Translate("الأدوية الحالية"), history.CurrentMedications);
            AddReportLine(document, LocalizationManager.Translate("الأدوية السابقة"), history.PreviousMedications);
            AddReportLine(document, LocalizationManager.Translate("رقم إصدار التاريخ"), history.VersionNo.ToString());
        }

        AddReportHeading(document, LocalizationManager.Translate("التشخيصات المسجلة"));
        var diagnoses = _repository.ListDiagnoses(_patient.PatientId);
        if (diagnoses.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد تشخيصات مسجلة."));
        foreach (var diagnosis in diagnoses)
        {
            AddReportLine(document, LocalizationManager.Translate("التشخيص"), diagnosis.Description);
            AddReportLine(document, LocalizationManager.Translate("الكود"), diagnosis.Code);
            AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.TranslateToken(diagnosis.Status));
            AddReportLine(document, LocalizationManager.Translate("التاريخ"), diagnosis.DiagnosedAt.ToLocalTime().ToString("dd/MM/yyyy"));
            AddReportLine(document, LocalizationManager.Translate("ملاحظات"), diagnosis.Notes);
        }

        AddReportHeading(document, LocalizationManager.Translate("سجل الأدوية"));
        var medications = _repository.ListMedications(_patient.PatientId);
        if (medications.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد سجلات أدوية."));
        foreach (var medication in medications)
        {
            AddReportLine(document, LocalizationManager.Translate("الدواء"), medication.Name);
            AddReportLine(document, LocalizationManager.Translate("الجرعة المسجلة"), medication.Dose);
            AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.TranslateToken(medication.Status));
            AddReportLine(document, LocalizationManager.Translate("التعليمات"), medication.Instructions);
            AddReportLine(document, LocalizationManager.Translate("تاريخ البداية"), medication.StartedAt?.ToString("dd/MM/yyyy"));
            AddReportLine(document, LocalizationManager.Translate("تاريخ النهاية"), medication.EndedAt?.ToString("dd/MM/yyyy"));
        }

        AddReportHeading(document, LocalizationManager.Translate("الخطط العلاجية والأهداف"));
        var plans = _plans.ListPlans(_patient.PatientId);
        if (plans.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد خطط علاجية مسجلة."));
        foreach (var plan in plans)
        {
            AddReportLine(document, LocalizationManager.Translate("الخطة"), plan.Description);
            AddReportLine(document, LocalizationManager.Translate("حالة الخطة"), LocalizationManager.TranslateToken(plan.Status));
            AddReportLine(document, LocalizationManager.Translate("تاريخ البدء"), plan.StartedAt.ToString("dd/MM/yyyy"));
            AddReportLine(document, LocalizationManager.Translate("موعد المراجعة"), plan.ReviewAt?.ToString("dd/MM/yyyy"));
            foreach (var goal in _plans.ListGoals(plan.PlanId))
            {
                AddReportLine(document, LocalizationManager.Translate("الهدف"), goal.GoalText);
                AddReportLine(document, LocalizationManager.Translate("حالة التقدم"), LocalizationManager.TranslateToken(goal.ProgressStatus));
                AddReportLine(document, LocalizationManager.Translate("ملاحظات المراجعة"), goal.ReviewNotes);
            }
        }

        AddReportHeading(document, LocalizationManager.Translate("التقييمات المسجلة"));
        var assessmentRepository = new SqliteAssessmentRepository(_repositoryDatabase);
        var assessments = assessmentRepository.ListForPatient(_patient.PatientId);
        if (assessments.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد تقييمات مسجلة."));
        foreach (var assessment in assessments)
        {
            AddReportLine(document, LocalizationManager.Translate("اسم التقييم"), LocalizationManager.Format($"{assessment.TemplateName} — الإصدار {assessment.TemplateVersion}"));
            AddReportLine(document, LocalizationManager.Translate("التاريخ"), assessment.TakenAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"));
            AddReportLine(document, LocalizationManager.Translate("الدرجة التي أدخلها الطبيب"), assessment.TotalScore?.ToString() ?? LocalizationManager.Translate("غير مسجلة"));
            AddReportLine(document, LocalizationManager.Translate("ملاحظات"), assessment.Notes);
        }

        AddReportHeading(document, LocalizationManager.Translate("الوصفات الطبية"));
        var prescriptionRepository = new SqlitePrescriptionRepository(_repositoryDatabase);
        var prescriptions = prescriptionRepository.ListLatestForPatient(_patient.PatientId);
        if (prescriptions.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد وصفات مسجلة."));
        foreach (var prescription in prescriptions)
        {
            AddReportLine(document, LocalizationManager.Translate("الوصفة"), LocalizationManager.Format($"الإصدار {prescription.VersionNo} — {prescription.IssuedAt.ToLocalTime():dd/MM/yyyy}"));
            AddReportLine(document, LocalizationManager.Translate("ملاحظات الطبيب"), prescription.Notes);
            foreach (var item in prescriptionRepository.ListItems(prescription.VersionId))
            {
                AddReportLine(document, LocalizationManager.Translate("الدواء"), item.MedicationName);
                AddReportLine(document, LocalizationManager.Translate("الجرعة المدخلة"), item.Dose);
                AddReportLine(document, LocalizationManager.Translate("الطريق"), item.Route);
                AddReportLine(document, LocalizationManager.Translate("التكرار"), item.Frequency);
                AddReportLine(document, LocalizationManager.Translate("المدة"), item.Duration);
                AddReportLine(document, LocalizationManager.Translate("التعليمات"), item.Instructions);
            }
        }

        AddReportHeading(document, LocalizationManager.Translate("الموافقات والإقرارات"));
        var consents = _consents.List(_patient.PatientId);
        if (consents.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد موافقات مسجلة."));
        foreach (var consent in consents)
        {
            AddReportLine(document, LocalizationManager.Translate("نوع الموافقة"), consent.ConsentType);
            AddReportLine(document, LocalizationManager.Translate("إصدار النموذج"), consent.FormVersion);
            AddReportLine(document, LocalizationManager.Translate("تاريخ التسجيل"), consent.RecordedAt.ToLocalTime().ToString("dd/MM/yyyy"));
            AddReportLine(document, LocalizationManager.Translate("الحالة"), consent.IsWithdrawn ? LocalizationManager.Translate("تم سحب الموافقة") : LocalizationManager.Translate("سارية حسب السجل"));
            AddReportLine(document, LocalizationManager.Translate("ملاحظات"), consent.Notes);
        }

        AddReportHeading(document, LocalizationManager.Translate("المرفقات"));
        var attachments = _attachments.ListForPatient(_patient.PatientId);
        if (attachments.Count == 0) AddReportLine(document, LocalizationManager.Translate("الحالة"), LocalizationManager.Translate("لا توجد مرفقات."));
        foreach (var attachment in attachments)
            AddReportLine(document, LocalizationManager.Translate("ملف"), $"{attachment.DisplayName} — {attachment.MediaType} — {attachment.CreatedAt.ToLocalTime():dd/MM/yyyy}");

        document.Blocks.Add(new Paragraph(new Run(
            LocalizationManager.Translate("هذا الملخص يعرض البيانات المسجلة في النظام وقت الطباعة، ولا يضيف تشخيصًا أو توصية طبية تلقائية.")))
        {
            Margin = new Thickness(0, 22, 0, 0),
            FontSize = 10
        });
        return document;
    }

    private static void AddReportHeading(FlowDocument document, string heading)
    {
        document.Blocks.Add(new Paragraph(new Run(heading))
        {
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 18, 0, 6)
        });
    }

    private static void AddReportLine(FlowDocument document, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        document.Blocks.Add(new Paragraph(new Run($"{label}: {value}"))
        {
            Margin = new Thickness(0, 1, 0, 1)
        });
    }

    private async void AddAttachment_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Multiselect = false,
            Filter = LocalizationManager.Translate("ملفات PDF وصور|*.pdf;*.png;*.jpg;*.jpeg;*.webp|كل الملفات|*.*")
        };
        bool? selected;
        NativeFileDialogActivityChanged?.Invoke(true);
        try { selected = dialog.ShowDialog(this); }
        finally
        {
            NativeFileDialogActivityChanged?.Invoke(false);
            LongOperationActivityChanged?.Invoke(false);
        }
        if (selected != true) return;

        try
        {
            var file = new FileInfo(dialog.FileName);
            if (!file.Exists) throw new FileNotFoundException(LocalizationManager.Translate("الملف المحدد غير موجود."));
            if (file.Length <= 0 || file.Length > 50L * 1024 * 1024)
                throw new InvalidDataException(LocalizationManager.Translate("حجم المرفق يجب أن يكون أكبر من صفر ولا يتجاوز 50 ميجابايت."));

            AttachmentStatusText.Text = LocalizationManager.Translate("جارٍ تشفير المرفق وحفظه...");
            LongOperationActivityChanged?.Invoke(true);
            await using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var saved = await _attachments.AddForPatientAsync(_patient.PatientId, file.Name, source);
            RefreshAttachmentLists();
            AttachmentStatusText.Text = LocalizationManager.Format($"تم حفظ المرفق مشفّرًا: {saved.DisplayName} ({saved.PlainSize:N0} بايت).");
        }
        catch (Exception ex)
        {
            AttachmentStatusText.Text = LocalizationManager.Translate("تعذر حفظ المرفق.");
            ShowError(ex);
        }
        finally
        {
            LongOperationActivityChanged?.Invoke(false);
            NativeFileDialogActivityChanged?.Invoke(false);
        }
    }

    private void RefreshAttachments_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RefreshAttachmentLists();
            AttachmentStatusText.Text = LocalizationManager.Translate("تم تحديث قائمة المرفقات.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void RefreshAttachmentLists()
    {
        var attachments = _attachments.ListForPatient(_patient.PatientId);
        AttachmentsGrid.ItemsSource = attachments;
        ConsentEvidenceAttachmentInput.ItemsSource = attachments
            .Where(item => item.MediaType is "application/pdf" or "image/png" or "image/jpeg")
            .ToList();
        ConsentEvidenceAttachmentInput.SelectedIndex = -1;
    }

    private async void PreviewAttachment_Click(object sender, RoutedEventArgs e)
    {
        if (AttachmentsGrid.SelectedItem is not PatientAttachment selected)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر مرفقًا من القائمة أولًا."),
                LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (selected.MediaType is not ("image/png" or "image/jpeg" or "application/pdf"))
        {
            MessageBox.Show(
                LocalizationManager.Translate("المعاينة الداخلية متاحة لصور PNG وJPG وملفات PDF فقط. ملف WEBP يظل مشفرًا داخل النظام ولا يُفتح في برنامج خارجي."),
                LocalizationManager.Translate("نوع الملف غير مدعوم للمعاينة"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        byte[]? plaintext = null;
        LongOperationActivityChanged?.Invoke(true);
        try
        {
            AttachmentStatusText.Text = LocalizationManager.Translate("جارٍ فك تشفير المرفق والتحقق منه في الذاكرة...");
            var result = await _attachments.ReadForPatientAsync(_patient.PatientId, selected.AttachmentId);
            plaintext = result.Content;

            if (result.Attachment.MediaType == "application/pdf")
            {
                var pdfPreview = await PdfAttachmentPreviewWindow.CreateAsync(
                    result.Attachment.DisplayName, plaintext);
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(plaintext);
                plaintext = null;
                pdfPreview.Owner = this;
                pdfPreview.ShowDialog();
            }
            else
            {
                var image = DecodeAttachmentPreview(plaintext, result.Attachment.MediaType);
                var preview = new AttachmentPreviewWindow(result.Attachment.DisplayName, image) { Owner = this };
                preview.ShowDialog();
            }

            AttachmentStatusText.Text = LocalizationManager.Translate("انتهت المعاينة. لم يُنشأ ملف مؤقت غير مشفر.");
        }
        catch (Exception ex)
        {
            AttachmentStatusText.Text = LocalizationManager.Translate("تعذرت معاينة المرفق أو فشل التحقق منه.");
            ShowError(ex);
        }
        finally
        {
            if (plaintext is not null)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(plaintext);
            LongOperationActivityChanged?.Invoke(false);
        }
    }

    private static System.Windows.Media.Imaging.BitmapSource DecodeAttachmentPreview(byte[] content, string mediaType)
    {
        if (mediaType is not ("image/png" or "image/jpeg"))
            throw new InvalidDataException(LocalizationManager.Translate("نوع الصورة غير مدعوم للمعاينة الداخلية."));

        using var stream = new MemoryStream(content, writable: false);
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnDemand);
        if (decoder.Frames.Count == 0)
            throw new InvalidDataException(LocalizationManager.Translate("ملف الصورة لا يحتوي على إطار صالح."));

        var frame = decoder.Frames[0];
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width <= 0 || height <= 0 || width > 16000 || height > 16000 ||
            checked((long)width * height) > 40_000_000)
            throw new InvalidDataException(LocalizationManager.Translate("أبعاد الصورة أكبر من حد المعاينة الآمن."));

        stream.Position = 0;
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat;
        if (width >= height)
            image.DecodePixelWidth = Math.Min(1800, width);
        else
            image.DecodePixelHeight = Math.Min(1800, height);
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void ShowError(Exception ex) => MessageBox.Show(LocalizationManager.Format($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}"), LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
}
