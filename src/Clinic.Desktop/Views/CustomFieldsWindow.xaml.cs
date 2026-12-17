using Clinic.Desktop.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Data;

namespace Clinic.Desktop.Views;

public partial class CustomFieldsWindow : Window
{
    private readonly Patient _patient;
    private readonly SqliteCustomFieldRepository _repository;
    private readonly Dictionary<Guid, (PatientCustomField Field, Control Editor)> _editors = [];

    public CustomFieldsWindow(Patient patient, SqlCipherDatabase database)
    {
        InitializeComponent();
        _patient = patient;
        _repository = new SqliteCustomFieldRepository(database);
        PatientHeader.Text = $"{patient.FullName} • {patient.FileNumber}";
        LoadFields();
    }

    private void LoadFields()
    {
        var fields = _repository.ListForPatient(_patient.PatientId);
        DefinitionsGrid.ItemsSource = fields;
        FieldsPanel.Children.Clear();
        _editors.Clear();

        if (fields.Count == 0)
        {
            FieldsPanel.Children.Add(new TextBlock
            {
                Text = LocalizationManager.Translate("لا توجد حقول مخصصة حتى الآن. افتح تبويب إدارة الحقول لإنشاء أول حقل."),
                Foreground = Brushes.DimGray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 12, 6, 12)
            });
            return;
        }

        foreach (var section in fields.GroupBy(x => x.SectionName, StringComparer.OrdinalIgnoreCase))
        {
            FieldsPanel.Children.Add(new TextBlock
            {
                Text = section.Key,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(23, 63, 58)),
                Margin = new Thickness(3, 12, 3, 6)
            });

            foreach (var field in section.OrderBy(x => x.SortOrder).ThenBy(x => x.FieldName, StringComparer.OrdinalIgnoreCase))
            {
                var group = new StackPanel { Margin = new Thickness(4, 4, 4, 12) };
                group.Children.Add(new TextBlock
                {
                    Text = field.IsRequired ? field.FieldName + " *" : field.FieldName,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 0, 2, 4)
                });
                var editor = CreateEditor(field);
                _editors.Add(field.FieldId, (field, editor));
                group.Children.Add(editor);
                FieldsPanel.Children.Add(group);
            }
        }
    }

    private static Control CreateEditor(PatientCustomField field)
    {
        switch (field.DataType)
        {
            case "Boolean":
                var boolean = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Right };
                boolean.Items.Add(new ComboBoxItem { Content = LocalizationManager.Translate("نعم"), Tag = "true" });
                boolean.Items.Add(new ComboBoxItem { Content = LocalizationManager.Translate("لا"), Tag = "false" });
                if (field.ValueText == "true") boolean.SelectedIndex = 0;
                else if (field.ValueText == "false") boolean.SelectedIndex = 1;
                return boolean;
            case "Date":
                var date = new DatePicker { Width = 220, HorizontalAlignment = HorizontalAlignment.Right };
                if (DateTime.TryParseExact(field.ValueText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsedDate))
                    date.SelectedDate = parsedDate;
                return date;
            case "Number":
                return new TextBox
                {
                    Width = 220,
                    Text = field.ValueText ?? string.Empty,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
            default:
                return new TextBox
                {
                    MinHeight = 58,
                    Text = field.ValueText ?? string.Empty,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
        }
    }

    private void SaveCustomFields_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var values = new Dictionary<Guid, string?>();
            foreach (var (id, entry) in _editors)
            {
                var value = entry.Editor switch
                {
                    TextBox text => text.Text,
                    DatePicker date => date.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ComboBox combo when combo.SelectedItem is ComboBoxItem item => item.Tag?.ToString(),
                    _ => null
                };
                values.Add(id, value);
            }
            _repository.SavePatientValues(_patient.PatientId, values);
            DefinitionStatusText.Text = LocalizationManager.Translate("تم حفظ القيم كسجل جديد. القيم السابقة ما زالت محفوظة.");
            LoadFields();
            MessageBox.Show(LocalizationManager.Translate("تم حفظ الحقول المخصصة."), LocalizationManager.Translate("تم الحفظ"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void CreateField_Click(object sender, RoutedEventArgs e)
    {
        if (FieldTypePicker.SelectedItem is not ComboBoxItem type)
        {
            MessageBox.Show(LocalizationManager.Translate("اختر نوع الحقل."), LocalizationManager.Translate("بيانات ناقصة"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(SortOrderInput.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sortOrder))
        {
            MessageBox.Show(LocalizationManager.Translate("ترتيب الظهور يجب أن يكون رقمًا صحيحًا."), LocalizationManager.Translate("بيانات غير صالحة"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            _repository.CreatePatientFieldVersion(
                SectionNameInput.Text,
                FieldNameInput.Text,
                type.Tag?.ToString() ?? string.Empty,
                RequiredInput.IsChecked == true,
                sortOrder);
            FieldNameInput.Clear();
            DefinitionStatusText.Text = LocalizationManager.Translate("تم إنشاء إصدار جديد. قيم التعريف السابق محفوظة ولن تُنقل تلقائيًا.");
            LoadFields();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private static void ShowError(Exception ex) => MessageBox.Show(
        LocalizationManager.Format($"تعذر إتمام العملية.\n{ex.GetType().Name}: {ex.Message}"), LocalizationManager.Translate("خطأ"), MessageBoxButton.OK, MessageBoxImage.Error);
}
