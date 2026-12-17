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
        if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(element)))
            return;

        var label = FindPrecedingLabel(element);
        if (!string.IsNullOrWhiteSpace(label))
        {
            AutomationProperties.SetName(element, label);
            return;
        }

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
            AutomationProperties.SetName(
                element,
                string.IsNullOrWhiteSpace(columnsLabel) ? tableLabel : $"{tableLabel}: {columnsLabel}");
            return;
        }

        if (!string.IsNullOrWhiteSpace(element.Name))
        {
            var friendlyName = Regex.Replace(element.Name, "([a-z0-9])([A-Z])", "$1 $2");
            friendlyName = Regex.Replace(friendlyName, "(Input|Picker|Grid|Button)$", string.Empty).Trim();
            AutomationProperties.SetName(element, friendlyName);
        }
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
