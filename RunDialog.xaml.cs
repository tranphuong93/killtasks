using System.Windows;
using KillTask.Core.Services;

namespace KillTask;

public partial class RunDialog : Window
{
    private static readonly List<string> History = new()
    {
        "notepad",
        "calc",
        "cmd",
        "powershell",
        "explorer",
        "msconfig",
        "control"
    };

    public RunDialog()
    {
        InitializeComponent();
        var savedRuns = SavedVaultService.Shared
            .Search(null, KillTask.Core.Models.SavedEntryCategory.RunCommand)
            .Select(e => e.Target)
            .ToList();
        foreach (var s in savedRuns)
        {
            if (!History.Contains(s, StringComparer.OrdinalIgnoreCase))
                History.Insert(0, s);
        }
        CommandComboBox.ItemsSource = History.ToList();
        Loaded += (_, _) =>
        {
            CommandComboBox.Focus();
        };
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn ứng dụng hoặc tệp để chạy",
            Filter = "Chương trình (*.exe;*.bat;*.cmd;*.msc)|*.exe;*.bat;*.cmd;*.msc|Tất cả tệp (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
            CommandComboBox.Text = $"\"{dlg.FileName}\"";
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        var cmd = CommandComboBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cmd))
        {
            AppDialog.ShowInfo(this, "Thiếu lệnh", "Vui lòng nhập tên ứng dụng hoặc đường dẫn cần chạy.");
            return;
        }

        bool runAsAdmin = RunAsAdminCheckBox.IsChecked == true;
        var (ok, error) = CoreProcessMonitorService.RunApplication(cmd, runAsAdmin);
        if (!ok)
        {
            AppDialog.ShowError(this, "Không thể chạy ứng dụng", $"Windows không thể tìm thấy hoặc mở '{cmd}'.\n\nChi tiết: {error}");
            return;
        }

        History.RemoveAll(h => string.Equals(h, cmd, StringComparison.OrdinalIgnoreCase));
        History.Insert(0, cmd);
        if (History.Count > 20)
            History.RemoveAt(History.Count - 1);

        SavedVaultService.Shared.SaveOrUpdate(
            KillTask.Core.Models.SavedEntryCategory.RunCommand,
            cmd,
            cmd,
            extraJson: runAsAdmin ? "RunAsAdmin=true" : "RunAsAdmin=false");

        DialogResult = true;
    }
}
