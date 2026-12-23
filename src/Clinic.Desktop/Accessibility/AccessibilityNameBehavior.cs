using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Clinic.Desktop.Localization;

namespace Clinic.Desktop.Accessibility;

/// <summary>
/// Supplies a useful UI Automation name for common form controls by associating them
/// with the preceding visible TextBlock label in the same layout panel.
/// Explicit AutomationProperties.Name values always take precedence.
/// </summary>
public static class AccessibilityNameBehavior
{
    public static readonly DependencyProperty UsePreviousTextBlockAsNameProperty =
        DependencyProperty.RegisterAttached(
            "UsePreviousTextBlockAsName",
            typeof(bool),
            typeof(AccessibilityNameBehavior),
            new PropertyMetadata(false, OnUsePreviousTextBlockAsNameChanged));

    private static readonly DependencyProperty LanguageHandlerProperty =
        DependencyProperty.RegisterAttached(
            "LanguageHandler",
            typeof(PropertyChangedEventHandler),
            typeof(AccessibilityNameBehavior),
            new PropertyMetadata(null));

    private static readonly DependencyProperty GeneratedAutomationNameProperty =
        DependencyProperty.RegisterAttached(
            "GeneratedAutomationName",
            typeof(string),
            typeof(AccessibilityNameBehavior),
            new PropertyMetadata(null));

    public static void SetUsePreviousTextBlockAsName(DependencyObject element, bool value) =>
        element.SetValue(UsePreviousTextBlockAsNameProperty, value);

    public static bool GetUsePreviousTextBlockAsName(DependencyObject element) =>
        (bool)element.GetValue(UsePreviousTextBlockAsNameProperty);

    private static void OnUsePreviousTextBlockAsNameChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not FrameworkElement element)
            return;

        if (e.NewValue is true)
        {
            element.Loaded += Element_Loaded;
            element.Unloaded += Element_Unloaded;
            if (element.IsLoaded)
                Attach(element);
        }
        else
        {
            element.Loaded -= Element_Loaded;
            element.Unloaded -= Element_Unloaded;
            Detach(element);
        }
    }

    private static void Element_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            Attach(element);
    }

    private static void Element_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            Detach(element);
    }

    private static void Attach(FrameworkElement element)
    {
        Detach(element);
        ApplyAutomationName(element);

        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName is not (nameof(LocalizationManager.LanguageCode) or "Item[]"))
                return;

            element.Dispatcher.BeginInvoke(
                DispatcherPriority.DataBind,
                new Action(() =>
                {
                    if (element.IsLoaded)
                        ApplyAutomationName(element);
                }));
        };

        element.SetValue(LanguageHandlerProperty, handler);
        LocalizationManager.Current.PropertyChanged += handler;
    }

    private static void Detach(FrameworkElement element)
    {
        if (element.GetValue(LanguageHandlerProperty) is PropertyChangedEventHandler handler)
        {
            LocalizationManager.Current.PropertyChanged -= handler;
            element.ClearValue(LanguageHandlerProperty);
        }
    }

    private static void ApplyAutomationName(FrameworkElement element)
    {
        var existingName = AutomationProperties.GetName(element);
        var previousGeneratedName = element.GetValue(GeneratedAutomationNameProperty) as string;

        // Keep explicitly-authored or bound names intact. Only refresh names generated here.
        if (!string.IsNullOrWhiteSpace(existingName) &&
            (previousGeneratedName is null ||
             !string.Equals(existingName, previousGeneratedName, StringComparison.Ordinal)))
            return;

        string? generatedName = null;

        if (element is DataGrid grid)
        {
            var headers = grid.Columns
                .Select(column => Convert.ToString(column.Header, LocalizationManager.Current.Culture))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Take(6)
                .ToArray();

            var separator = LocalizationManager.Current.LanguageCode == "en-US" ? ", " : "، ";
            var columnsLabel = string.Join(separator, headers);
            var tableLabel = LocalizationManager.Translate("جدول البيانات");
            generatedName = string.IsNullOrWhiteSpace(columnsLabel)
                ? tableLabel
                : $"{tableLabel}: {columnsLabel}";
        }
        else
        {
            generatedName = FindPrecedingLabel(element);
            if (string.IsNullOrWhiteSpace(generatedName) && !string.IsNullOrWhiteSpace(element.Name))
            {
                generatedName = Regex.Replace(element.Name, "([a-z0-9])([A-Z])", "$1 $2");
                generatedName = Regex.Replace(generatedName, "(Input|Picker|Grid|Button)$", string.Empty).Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(generatedName))
        {
            if (previousGeneratedName is not null)
            {
                AutomationProperties.SetName(element, string.Empty);
                element.ClearValue(GeneratedAutomationNameProperty);
            }
            return;
        }

        AutomationProperties.SetName(element, generatedName);
        element.SetValue(GeneratedAutomationNameProperty, generatedName);
    }

    private static string? FindPrecedingLabel(FrameworkElement element)
    {
        DependencyObject child = element;
        var parent = VisualTreeHelper.GetParent(child);

        while (parent is not null)
        {
            if (parent is Panel panel && child is UIElement childElement)
            {
                var index = panel.Children.IndexOf(childElement);
                for (var current = index - 1; current >= 0; current--)
                {
                    if (panel.Children[current] is TextBlock textBlock &&
                        textBlock.IsVisible &&
                        !string.IsNullOrWhiteSpace(textBlock.Text))
                    {
                        return textBlock.Text.Trim();
                    }
                }
            }

            child = parent;
            parent = VisualTreeHelper.GetParent(parent);
        }

        return null;
    }
}
