using Clinic.Desktop.Localization;
using System.Windows;
using System.Windows.Media;

namespace Clinic.Desktop.Views;

public partial class AttachmentPreviewWindow : Window
{
    public AttachmentPreviewWindow(string displayName, ImageSource image)
    {
        InitializeComponent();
        FileNameText.Text = displayName;
        PreviewImage.Source = image ?? throw new ArgumentNullException(nameof(image));
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
