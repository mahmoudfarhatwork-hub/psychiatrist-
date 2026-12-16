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
            HistoryVersionText.Text = "لا يوجد تاريخ سريري مسجل بعد. أول حفظ سيُنشئ الإصدار 1.";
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
            HistoryVersionText.Text = $"الإصدار الحالي: {history.VersionNo} — {history.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}. أي حفظ سينشئ إصدارًا جديدًا.";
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
                MessageBox.Show("لا توجد إصدارات سابقة للتاريخ الطبي والنفسي.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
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
            HistoryVersionText.Text = $"تم حفظ الإصدار {version}. السجل السابق ما زال محفوظًا.";
            MessageBox.Show("تم حفظ إصدار جديد من التاريخ الطبي والنفسي.", "تم الحفظ", MessageBoxButton.OK, MessageBoxImage.Information);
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
            MessageBox.Show("أدخل وصف الخطة العلاجية.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            PlanStatusText.Text = "تم إنشاء الخطة العلاجية.";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AddGoal_Click(object sender, RoutedEventArgs e)
    {
        if (PlansGrid.SelectedItem is not TreatmentPlan plan)
        {
            MessageBox.Show("اختر خطة علاجية أولًا.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            _plans.AddGoal(plan.PlanId, GoalTextInput.Text);
            GoalTextInput.Clear();
            GoalsGrid.ItemsSource = _plans.ListGoals(plan.PlanId);
            PlanStatusText.Text = "تمت إضافة الهدف للخطة.";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void UpdateGoal_Click(object sender, RoutedEventArgs e)
    {
        if (GoalsGrid.SelectedItem is not TreatmentGoal goal)
        {
            MessageBox.Show("اختر هدفًا من الجدول أولًا.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var status = (GoalStatusInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "InProgress";
            _plans.UpdateGoal(goal.GoalId, status, Clean(GoalReviewNotesInput.Text));
            if (PlansGrid.SelectedItem is TreatmentPlan plan) GoalsGrid.ItemsSource = _plans.ListGoals(plan.PlanId);
            PlanStatusText.Text = "تم تحديث متابعة الهدف.";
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
            ConsentStatusText.Text = "تم تسجيل الموافقة مع الاحتفاظ بنوع النموذج وإصداره وتاريخ التسجيل.";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void WithdrawConsent_Click(object sender, RoutedEventArgs e)
    {
        if (ConsentsGrid.SelectedItem is not PatientConsent selected)
        {
            MessageBox.Show("اختر موافقة من السجل أولًا.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (selected.IsWithdrawn)
        {
            MessageBox.Show("تم سحب هذه الموافقة بالفعل.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show("سيتم تسجيل سحب الموافقة مع الاحتفاظ بسجلها. هل تريد المتابعة؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _consents.Withdraw(selected.ConsentId, Clean(ConsentNotesInput.Text));
            ConsentsGrid.ItemsSource = _consents.List(_patient.PatientId);
            ConsentStatusText.Text = "تم تسجيل سحب الموافقة. لم يتم حذف السجل الأصلي.";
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
            DiagnosisStatusText.Text = "تم تسجيل التشخيص.";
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
            MedicationStatusText.Text = "تمت إضافة سجل الدواء. أدخل البيانات كما قررها الطبيب.";
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void DiscontinueMedication_Click(object sender, RoutedEventArgs e)
    {
        if (MedicationsGrid.SelectedItem is not PatientMedication selected)
        {
            MessageBox.Show("حدد سجل دواء أولًا.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show("سيتم تسجيل الدواء كموقوف مع الاحتفاظ بسجله. هل تريد المتابعة؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _repository.DiscontinueMedication(selected.MedicationId);
            MedicationsGrid.ItemsSource = _repository.ListMedications(_patient.PatientId);
            MedicationStatusText.Text = "تم تسجيل إيقاف الدواء.";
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
            MessageBox.Show("تم إرسال الملخص إلى الطابعة المختارة. يمكن اختيار Microsoft Print to PDF لحفظ نسخة PDF محلية.",
                "تم الإرسال", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex); }
        finally { NativeFileDialogActivityChanged?.Invoke(false); }
    }

    private FlowDocument BuildClinicalSummary()
    {
        var document = new FlowDocument
        {
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new System.Windows.Media.FontFamily("Arial"),
            FontSize = 12,
            PagePadding = new Thickness(42)
        };
        AddReportHeading(document, "الملخص الطبي والنفسي");
        AddReportLine(document, "اسم المريض", _patient.FullName);
        AddReportLine(document, "رقم الملف", _patient.FileNumber);
        AddReportLine(document, "تاريخ استخراج التقرير", DateTime.Now.ToString("dd/MM/yyyy HH:mm"));

        AddReportHeading(document, "التاريخ الطبي والنفسي");
        var history = _repository.GetCurrentHistory(_patient.PatientId);
        if (history is null)
            AddReportLine(document, "الحالة", "لا يوجد تاريخ طبي أو نفسي مسجل.");
        else
        {
            AddReportLine(document, "الشكوى الأساسية", history.ChiefComplaint);
            AddReportLine(document, "التاريخ النفسي السابق", history.PsychiatricHistory);
            AddReportLine(document, "مسار الأعراض", history.SymptomCourse);
            AddReportLine(document, "التاريخ العائلي والاجتماعي", history.FamilySocialHistory);
            AddReportLine(document, "ملخص التاريخ الطبي", history.MedicalSummary);
            AddReportLine(document, "العمليات السابقة", history.Surgeries);
            AddReportLine(document, "الأمراض المزمنة", history.ChronicConditions);
            AddReportLine(document, "الحساسية", history.Allergies);
            AddReportLine(document, "الأدوية الحالية", history.CurrentMedications);
            AddReportLine(document, "الأدوية السابقة", history.PreviousMedications);
            AddReportLine(document, "رقم إصدار التاريخ", history.VersionNo.ToString());
        }

        AddReportHeading(document, "التشخيصات المسجلة");
        var diagnoses = _repository.ListDiagnoses(_patient.PatientId);
        if (diagnoses.Count == 0) AddReportLine(document, "الحالة", "لا توجد تشخيصات مسجلة.");
        foreach (var diagnosis in diagnoses)
        {
            AddReportLine(document, "التشخيص", diagnosis.Description);
            AddReportLine(document, "الكود", diagnosis.Code);
            AddReportLine(document, "الحالة", diagnosis.Status);
            AddReportLine(document, "التاريخ", diagnosis.DiagnosedAt.ToLocalTime().ToString("dd/MM/yyyy"));
            AddReportLine(document, "ملاحظات", diagnosis.Notes);
        }

        AddReportHeading(document, "سجل الأدوية");
        var medications = _repository.ListMedications(_patient.PatientId);
        if (medications.Count == 0) AddReportLine(document, "الحالة", "لا توجد سجلات أدوية.");
        foreach (var medication in medications)
        {
            AddReportLine(document, "الدواء", medication.Name);
            AddReportLine(document, "الجرعة المسجلة", medication.Dose);
            AddReportLine(document, "الحالة", medication.Status);
            AddReportLine(document, "التعليمات", medication.Instructions);
            AddReportLine(document, "تاريخ البداية", medication.StartedAt?.ToString("dd/MM/yyyy"));
            AddReportLine(document, "تاريخ النهاية", medication.EndedAt?.ToString("dd/MM/yyyy"));
        }

        AddReportHeading(document, "الخطط العلاجية والأهداف");
        var plans = _plans.ListPlans(_patient.PatientId);
        if (plans.Count == 0) AddReportLine(document, "الحالة", "لا توجد خطط علاجية مسجلة.");
        foreach (var plan in plans)
        {
            AddReportLine(document, "الخطة", plan.Description);
            AddReportLine(document, "حالة الخطة", plan.Status);
            AddReportLine(document, "تاريخ البدء", plan.StartedAt.ToString("dd/MM/yyyy"));
            AddReportLine(document, "موعد المراجعة", plan.ReviewAt?.ToString("dd/MM/yyyy"));
            foreach (var goal in _plans.ListGoals(plan.PlanId))
            {
                AddReportLine(document, "الهدف", goal.GoalText);
                AddReportLine(document, "حالة التقدم", goal.ProgressStatus);
                AddReportLine(document, "ملاحظات المراجعة", goal.ReviewNotes);
            }
        }

        AddReportHeading(document, "التقييمات المسجلة");
        var assessmentRepository = new SqliteAssessmentRepository(_repositoryDatabase);
        var assessments = assessmentRepository.ListForPatient(_patient.PatientId);
        if (assessments.Count == 0) AddReportLine(document, "الحالة", "لا توجد تقييمات مسجلة.");
        foreach (var assessment in assessments)
        {
            AddReportLine(document, "اسم التقييم", $"{assessment.TemplateName} — الإصدار {assessment.TemplateVersion}");
            AddReportLine(document, "التاريخ", assessment.TakenAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"));
            AddReportLine(document, "الدرجة التي أدخلها الطبيب", assessment.TotalScore?.ToString() ?? "غير مسجلة");
            AddReportLine(document, "ملاحظات", assessment.Notes);
        }

        AddReportHeading(document, "الوصفات الطبية");
        var prescriptionRepository = new SqlitePrescriptionRepository(_repositoryDatabase);
        var prescriptions = prescriptionRepository.ListLatestForPatient(_patient.PatientId);
        if (prescriptions.Count == 0) AddReportLine(document, "الحالة", "لا توجد وصفات مسجلة.");
        foreach (var prescription in prescriptions)
        {
            AddReportLine(document, "الوصفة", $"الإصدار {prescription.VersionNo} — {prescription.IssuedAt.ToLocalTime():dd/MM/yyyy}");
            AddReportLine(document, "ملاحظات الطبيب", prescription.Notes);
            foreach (var item in prescriptionRepository.ListItems(prescription.VersionId))
            {
                AddReportLine(document, "الدواء", item.MedicationName);
                AddReportLine(document, "الجرعة المدخلة", item.Dose);
                AddReportLine(document, "الطريق", item.Route);
                AddReportLine(document, "التكرار", item.Frequency);
                AddReportLine(document, "المدة", item.Duration);
                AddReportLine(document, "التعليمات", item.Instructions);
            }
        }

        AddReportHeading(document, "الموافقات والإقرارات");
        var consents = _consents.List(_patient.PatientId);
        if (consents.Count == 0) AddReportLine(document, "الحالة", "لا توجد موافقات مسجلة.");
        foreach (var consent in consents)
        {
            AddReportLine(document, "نوع الموافقة", consent.ConsentType);
            AddReportLine(document, "إصدار النموذج", consent.FormVersion);
            AddReportLine(document, "تاريخ التسجيل", consent.RecordedAt.ToLocalTime().ToString("dd/MM/yyyy"));
            AddReportLine(document, "الحالة", consent.IsWithdrawn ? "تم سحب الموافقة" : "سارية حسب السجل");
            AddReportLine(document, "ملاحظات", consent.Notes);
        }

        AddReportHeading(document, "المرفقات");
        var attachments = _attachments.ListForPatient(_patient.PatientId);
        if (attachments.Count == 0) AddReportLine(document, "الحالة", "لا توجد مرفقات.");
        foreach (var attachment in attachments)
            AddReportLine(document, "ملف", $"{attachment.DisplayName} — {attachment.MediaType} — {attachment.CreatedAt.ToLocalTime():dd/MM/yyyy}");

        document.Blocks.Add(new Paragraph(new Run(
            "هذا الملخص يعرض البيانات المسجلة في النظام وقت الطباعة، ولا يضيف تشخيصًا أو توصية طبية تلقائية."))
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
            Filter = "ملفات PDF وصور|*.pdf;*.png;*.jpg;*.jpeg;*.webp|كل الملفات|*.*"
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
            if (!file.Exists) throw new FileNotFoundException("الملف المحدد غير موجود.");
            if (file.Length <= 0 || file.Length > 50L * 1024 * 1024)
                throw new InvalidDataException("حجم المرفق يجب أن يكون أكبر من صفر ولا يتجاوز 50 ميجابايت.");

            AttachmentStatusText.Text = "جارٍ تشفير المرفق وحفظه...";
            LongOperationActivityChanged?.Invoke(true);
            await using var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var saved = await _attachments.AddForPatientAsync(_patient.PatientId, file.Name, source);
            RefreshAttachmentLists();
            AttachmentStatusText.Text = $"تم حفظ المرفق مشفّرًا: {saved.DisplayName} ({saved.PlainSize:N0} بايت).";
        }
        catch (Exception ex)
        {
            AttachmentStatusText.Text = "تعذر حفظ المرفق.";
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
            AttachmentStatusText.Text = "تم تحديث قائمة المرفقات.";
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
            MessageBox.Show("اختر مرفقًا من القائمة أولًا.", "معلومة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (selected.MediaType is not ("image/png" or "image/jpeg" or "application/pdf"))
        {
            MessageBox.Show(
                "المعاينة الداخلية متاحة لصور PNG وJPG وملفات PDF فقط. ملف WEBP يظل مشفرًا داخل النظام ولا يُفتح في برنامج خارجي.",
                "نوع الملف غير مدعوم للمعاينة",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        byte[]? plaintext = null;
        LongOperationActivityChanged?.Invoke(true);
        try
        {
            AttachmentStatusText.Text = "جارٍ فك تشفير المرفق والتحقق منه في الذاكرة...";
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

            AttachmentStatusText.Text = "انتهت المعاينة. لم يُنشأ ملف مؤقت غير مشفر.";
        }
        catch (Exception ex)
        {
            AttachmentStatusText.Text = "تعذرت معاينة المرفق أو فشل التحقق منه.";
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
            throw new InvalidDataException("نوع الصورة غير مدعوم للمعاينة الداخلية.");

        using var stream = new MemoryStream(content, writable: false);
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnDemand);
        if (decoder.Frames.Count == 0)
            throw new InvalidDataException("ملف الصورة لا يحتوي على إطار صالح.");

        var frame = decoder.Frames[0];
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width <= 0 || height <= 0 || width > 16000 || height > 16000 ||
            checked((long)width * height) > 40_000_000)
            throw new InvalidDataException("أبعاد الصورة أكبر من حد المعاينة الآمن.");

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
    private static void ShowError(Exception ex) => MessageBox.Show($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
}
