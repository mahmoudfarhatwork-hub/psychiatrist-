using Clinic.Desktop.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;
using Microsoft.Win32;

namespace Clinic.Desktop.Views;

public partial class PrescriptionWindow : Window
{
    private readonly Patient _patient;
    private readonly SqlitePrescriptionRepository _repository;
    private readonly System.Collections.ObjectModel.ObservableCollection<PrescriptionItemDraft> _itemDrafts = [];
    private Guid? _editingPrescriptionId;

    public event Action<bool>? NativePrintDialogActivityChanged;

    public PrescriptionWindow(Patient patient, SqlCipherDatabase database)
    {
        InitializeComponent();
        _patient = patient;
        _repository = new SqlitePrescriptionRepository(database);
        PatientHeader.Text = $"{patient.FullName} • {patient.FileNumber}";
        ItemsGrid.ItemsSource = _itemDrafts;
        RefreshPrescriptions();
        NewPrescription();
    }

    private void RefreshPrescriptions(Guid? selectPrescriptionId = null)
    {
        var list = _repository.ListLatestForPatient(_patient.PatientId);
        PrescriptionsGrid.ItemsSource = list;
        if (selectPrescriptionId is { } id)
            PrescriptionsGrid.SelectedItem = list.FirstOrDefault(x => x.PrescriptionId == id);
        if (PrescriptionsGrid.SelectedItem is null && list.Count > 0)
            PrescriptionsGrid.SelectedIndex = 0;
    }

    private void PrescriptionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PrescriptionsGrid.SelectedItem is not PrescriptionVersion selected)
        {
            VersionsGrid.ItemsSource = null;
            return;
        }
        VersionsGrid.ItemsSource = _repository.ListVersions(selected.PrescriptionId);
        VersionsGrid.SelectedIndex = 0;
    }

    private void NewPrescription_Click(object sender, RoutedEventArgs e) => NewPrescription();

    private void NewPrescription()
    {
        _editingPrescriptionId = null;
        EditorModeText.Text = LocalizationManager.Translate("إنشاء وصفة جديدة");
        NotesInput.Clear();
        InstructionsInput.Clear();
        _itemDrafts.Clear();
        _itemDrafts.Add(new PrescriptionItemDraft());
    }

    private void NewVersion_Click(object sender, RoutedEventArgs e)
    {
        if (PrescriptionsGrid.SelectedItem is not PrescriptionVersion selected)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر وصفة مسجلة أولًا."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var latest = _repository.GetLatestVersion(selected.PrescriptionId);
        if (latest is null) return;
        _editingPrescriptionId = latest.PrescriptionId;
        EditorModeText.Text = LocalizationManager.Format($"إنشاء إصدار جديد — الإصدار التالي بعد {latest.VersionNo}");
        NotesInput.Text = latest.Notes ?? string.Empty;
        _itemDrafts.Clear();
        foreach (var item in _repository.ListItems(latest.VersionId))
        {
            _itemDrafts.Add(new PrescriptionItemDraft
            {
                MedicationName = item.MedicationName,
                Dose = item.Dose,
                Route = item.Route ?? string.Empty,
                Frequency = item.Frequency ?? string.Empty,
                Duration = item.Duration ?? string.Empty,
                Instructions = item.Instructions ?? string.Empty
            });
        }
        InstructionsInput.Clear();
        StatusText.Text = LocalizationManager.Translate("تم تحميل أحدث إصدار. الحفظ سينشئ إصدارًا جديدًا دون تعديل السابق.");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ItemsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var items = _itemDrafts.Select(item => new PrescriptionItemDraft
            {
                MedicationName = item.MedicationName,
                Dose = item.Dose,
                Route = item.Route,
                Frequency = item.Frequency,
                Duration = item.Duration,
                Instructions = string.IsNullOrWhiteSpace(item.Instructions) ? InstructionsInput.Text : item.Instructions
            }).ToArray();

            Guid prescriptionId;
            if (_editingPrescriptionId is { } existing)
            {
                _repository.CreateNextVersion(existing, NotesInput.Text, items);
                prescriptionId = existing;
                StatusText.Text = LocalizationManager.Translate("تم إنشاء إصدار جديد. الإصدارات السابقة لم تتغير.");
            }
            else
            {
                prescriptionId = _repository.CreateFirst(_patient.PatientId, NotesInput.Text, items);
                StatusText.Text = LocalizationManager.Translate("تم حفظ الوصفة كإصدار أول.");
            }
            RefreshPrescriptions(prescriptionId);
            NewPrescription();
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizationManager.Format($"تعذر حفظ الوصفة.\n{ex.GetType().Name}: {ex.Message}"), LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PrintSelected_Click(object sender, RoutedEventArgs e)
    {
        var version = VersionsGrid.SelectedItem as PrescriptionVersion
            ?? PrescriptionsGrid.SelectedItem as PrescriptionVersion;
        if (version is null)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر وصفة أو إصدارًا للطباعة."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var dialog = new PrintDialog();
            NativePrintDialogActivityChanged?.Invoke(true);
            bool? accepted;
            try { accepted = dialog.ShowDialog(); }
            finally { NativePrintDialogActivityChanged?.Invoke(false); }
            if (accepted != true) return;

            var items = _repository.ListItems(version.VersionId);
            var document = BuildDocument(version, items);
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator,
                $"Prescription-{version.PrescriptionId:N}-v{version.VersionNo}");
            StatusText.Text = LocalizationManager.Translate("تم إرسال الوصفة إلى الطابعة المختارة.");
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationManager.Translate("تعذرت الطباعة.");
            MessageBox.Show(LocalizationManager.Format($"تعذرت طباعة الوصفة.\n{ex.GetType().Name}: {ex.Message}"), LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private FlowDocument BuildDocument(PrescriptionVersion version, IReadOnlyList<PrescriptionItem> items)
    {
        var document = new FlowDocument
        {
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new System.Windows.Media.FontFamily("Arial"),
            FontSize = 14,
            PagePadding = new Thickness(45)
        };
        document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Translate("وصفة طبية")))
        {
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center
        });
        document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"المريض: {_patient.FullName}    رقم الملف: {_patient.FileNumber}"))));
        document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"تاريخ الإصدار: {version.IssuedAt.ToLocalTime():dd/MM/yyyy HH:mm}    رقم الإصدار: {version.VersionNo}"))));
        if (!string.IsNullOrWhiteSpace(version.Notes))
            document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"ملاحظات الطبيب: {version.Notes}"))));

        foreach (var item in items)
        {
            document.Blocks.Add(new Paragraph(new Run(item.MedicationName))
            {
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 12, 0, 2)
            });
            document.Blocks.Add(new Paragraph(new Run(
                LocalizationManager.Format($"الجرعة المدخلة: {item.Dose}    الطريق: {item.Route ?? "—LocalizationManager.Translate("}    التكرار: {item.Frequency ?? ")—LocalizationManager.Translate("}    المدة: {item.Duration ?? ")—"}"))));
            if (!string.IsNullOrWhiteSpace(item.Instructions))
                document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Format($"تعليمات الطبيب: {item.Instructions}"))));
        }
        document.Blocks.Add(new Paragraph(new Run(LocalizationManager.Translate("هذه الوصفة سجل لما أدخله الطبيب، ولا يتضمن البرنامج توصية دوائية أو مراجعة تلقائية للجرعات.")))
        {
            Margin = new Thickness(0, 24, 0, 0),
            FontSize = 10
        });
        return document;
    }
}
