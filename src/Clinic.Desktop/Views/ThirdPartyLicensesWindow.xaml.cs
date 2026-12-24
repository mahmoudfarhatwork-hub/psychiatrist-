using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Clinic.Desktop.Views;

public partial class ThirdPartyLicensesWindow : Window
{
    private sealed record NoticeFile(string Name, string Path);

    private readonly List<NoticeFile> _noticeFiles = [];

    public ThirdPartyLicensesWindow()
    {
        InitializeComponent();
        LoadNoticeFiles();
    }

    private void LoadNoticeFiles()
    {
        var root = AppContext.BaseDirectory;
        var allowedRootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SQLCIPHER-LICENSE.txt",
            "OPENSSL-APACHE-2.0.txt",
            "BUILD-METADATA.txt",
            "BUILD-TOOLCHAIN.txt",
            "NATIVE-DEPENDENCIES.tsv"
        };

        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (allowedRootFiles.Contains(name))
                _noticeFiles.Add(new NoticeFile(name, path));
        }

        AddDirectoryFiles(Path.Combine(root, "THIRD_PARTY_LICENSES"), "Native license");
        AddDirectoryFiles(Path.Combine(root, "compliance"), "Compliance");

        NoticeFilesList.ItemsSource = _noticeFiles.OrderBy(x => x.Name).ToArray();
        if (_noticeFiles.Count > 0)
            NoticeFilesList.SelectedIndex = 0;
        else
            NoticeContentText.Text = "No third-party notices were packaged with this build.\nلم يتم تضمين إشعارات مكونات خارجية في هذه النسخة.";
    }

    private void AddDirectoryFiles(string directory, string category)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(path);
            if (!extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".md", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = Path.GetRelativePath(AppContext.BaseDirectory, path);
            _noticeFiles.Add(new NoticeFile(string.Format("{0}: {1}", category, relative), path));
        }
    }

    private void NoticeFilesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NoticeFilesList.SelectedItem is not NoticeFile selected)
            return;

        try
        {
            var info = new FileInfo(selected.Path);
            if (!info.Exists)
            {
                NoticeContentText.Text = "The selected notice is no longer available.";
                return;
            }
            if (info.Length > 8 * 1024 * 1024)
            {
                NoticeContentText.Text = "This compliance file is larger than the in-app preview limit. Open it from the compliance folder.";
                return;
            }

            NoticeContentText.Text = File.ReadAllText(selected.Path, Encoding.UTF8);
            NoticeContentText.ScrollToHome();
        }
        catch (IOException ex)
        {
            NoticeContentText.Text = "Unable to read this notice: " + ex.Message;
        }
        catch (UnauthorizedAccessException)
        {
            NoticeContentText.Text = "Access to this notice was denied.";
        }
    }
}
