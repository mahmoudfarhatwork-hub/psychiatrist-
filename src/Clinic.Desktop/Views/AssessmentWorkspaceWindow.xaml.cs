using Clinic.Desktop.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;

namespace Clinic.Desktop.Views;

public sealed record AssessmentAnswerTypeOption(string Key, string Label);

public partial class AssessmentWorkspaceWindow : Window
{
    private readonly Patient _patient;
    private readonly SqliteAssessmentRepository _repository;
    private readonly ObservableCollection<AssessmentQuestionDraft> _questionDrafts = [];
    private readonly Dictionary<Guid, Control> _answerControls = [];
    private bool _loadingTemplates;

    public IReadOnlyList<AssessmentAnswerTypeOption> AnswerTypeOptions { get; } =
    [
        new("Text", LocalizationManager.Translate("نص")),
        new("Number", LocalizationManager.Translate("رقم")),
        new("Boolean", LocalizationManager.Translate("نعم / لا")),
        new("SingleChoice", LocalizationManager.Translate("اختيار واحد"))
    ];

    public AssessmentWorkspaceWindow(Patient patient, SqlCipherDatabase database)
    {
        InitializeComponent();
        _patient = patient;
        _repository = new SqliteAssessmentRepository(database);
        PatientHeader.Text = $"{patient.FullName} • {patient.FileNumber}";
        QuestionEditorGrid.ItemsSource = _questionDrafts;
        _questionDrafts.Add(new AssessmentQuestionDraft());
        RefreshData();
    }

    private void RefreshData(Guid? selectTemplateId = null)
    {
        _loadingTemplates = true;
        try
        {
            var templates = _repository.ListActiveTemplates();
            TemplateGrid.ItemsSource = templates;
            AssessmentTemplatePicker.ItemsSource = templates;
            if (selectTemplateId is { } selected)
                AssessmentTemplatePicker.SelectedValue = selected;
            if (AssessmentTemplatePicker.SelectedItem is null && templates.Count > 0)
                AssessmentTemplatePicker.SelectedIndex = 0;

            TemplateStatusText.Text = templates.Count == 0
                ? LocalizationManager.Translate("لا توجد قوالب نشطة. أنشئ قالبًا أولًا من الجزء الأيمن.")
                : LocalizationManager.Format($"عدد القوالب النشطة: {templates.Count}. حفظ التعديلات ينشئ إصدارًا جديدًا ولا يغير النتائج القديمة.");
            HistoryGrid.ItemsSource = _repository.ListForPatient(_patient.PatientId);
        }
        finally { _loadingTemplates = false; }
        BuildAssessmentQuestions();
    }

    private void SaveTemplate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            QuestionEditorGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            QuestionEditorGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var templateId = _repository.CreateTemplateVersion(
                TemplateNameInput.Text,
                TemplateDescriptionInput.Text,
                ScoringMethodInput.Text,
                _questionDrafts.ToArray());

            TemplateStatusText.Text = LocalizationManager.Translate("تم حفظ إصدار جديد من القالب. الإصدارات المستخدمة سابقًا لم تتغير.");
            RefreshData(templateId);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void AssessmentTemplatePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingTemplates && IsLoaded) BuildAssessmentQuestions();
    }

    private void BuildAssessmentQuestions()
    {
        QuestionsPanel.Children.Clear();
        _answerControls.Clear();
        if (AssessmentTemplatePicker.SelectedItem is not AssessmentTemplate template)
        {
            QuestionsPanel.Children.Add(new TextBlock
            {
                Text = LocalizationManager.Translate("اختر قالبًا نشطًا قبل بدء التقييم."),
                Foreground = System.Windows.Media.Brushes.DimGray,
                Margin = new Thickness(5)
            });
            return;
        }

        foreach (var question in _repository.ListQuestions(template.TemplateId))
        {
            var group = new StackPanel { Margin = new Thickness(5, 5, 5, 12) };
            group.Children.Add(new TextBlock
            {
                Text = question.Prompt,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 2, 2, 5)
            });

            Control editor;
            switch (question.AnswerType)
            {
                case "Boolean":
                    var booleanPicker = new ComboBox { Width = 180, HorizontalAlignment = HorizontalAlignment.Right };
                    booleanPicker.Items.Add(new ComboBoxItem { Content = LocalizationManager.Translate("نعم"), Tag = "true" });
                    booleanPicker.Items.Add(new ComboBoxItem { Content = LocalizationManager.Translate("لا"), Tag = "false" });
                    booleanPicker.SelectedIndex = -1;
                    editor = booleanPicker;
                    break;
                case "SingleChoice":
                    var choicePicker = new ComboBox
                    {
                        Width = 320,
                        ItemsSource = question.Options,
                        HorizontalAlignment = HorizontalAlignment.Right
                    };
                    editor = choicePicker;
                    break;
                case "Number":
                    editor = new TextBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Right };
                    break;
                default:
                    editor = new TextBox
                    {
                        MinHeight = 62,
                        AcceptsReturn = true,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                    };
                    break;
            }

            _answerControls.Add(question.QuestionId, editor);
            group.Children.Add(editor);
            QuestionsPanel.Children.Add(new Border
            {
                Child = group,
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(220, 231, 227)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(5)
            });
        }
    }

    private void SaveAssessment_Click(object sender, RoutedEventArgs e)
    {
        if (AssessmentTemplatePicker.SelectedItem is not AssessmentTemplate template)
        {
            MessageBox.Show(LocalizationManager.Translate("أنشئ أو اختر قالب تقييم نشط أولًا."), LocalizationManager.Translate("معلومة"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var answers = new Dictionary<Guid, string>();
            foreach (var pair in _answerControls)
            {
                var value = pair.Value switch
                {
                    TextBox text => text.Text,
                    ComboBox combo when combo.SelectedItem is ComboBoxItem item => item.Tag?.ToString() ?? string.Empty,
                    ComboBox combo => combo.SelectedItem?.ToString() ?? string.Empty,
                    _ => string.Empty
                };
                answers.Add(pair.Key, value);
            }

            double? score = null;
            if (!string.IsNullOrWhiteSpace(TotalScoreInput.Text))
            {
                if (!double.TryParse(TotalScoreInput.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed) &&
                    !double.TryParse(TotalScoreInput.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    throw new ArgumentException(LocalizationManager.Translate("الدرجة الإجمالية المدخلة ليست رقمًا صالحًا."));
                score = parsed;
            }

            _repository.SaveAssessment(_patient.PatientId, template.TemplateId, answers, score, AssessmentNotesInput.Text);
            AssessmentNotesInput.Clear();
            TotalScoreInput.Clear();
            BuildAssessmentQuestions();
            HistoryGrid.ItemsSource = _repository.ListForPatient(_patient.PatientId);
            MessageBox.Show(LocalizationManager.Translate("تم حفظ التقييم وربطه بإصدار القالب المستخدم."), LocalizationManager.Translate("تم الحفظ"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private static void ShowError(Exception ex) => MessageBox.Show(
        LocalizationManager.Format($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}"),
        LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
}
