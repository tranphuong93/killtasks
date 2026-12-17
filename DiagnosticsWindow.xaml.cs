using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask;

public partial class DiagnosticsWindow : Window
{
    private readonly SystemDiagnosticsService _diagnostics = new();
    private readonly CoreProcessMonitorService _monitor = new();
    private readonly ObservableCollection<DiagnosticIssue> _displayed = new();
    private List<DiagnosticIssue> _allIssues = new();
    private bool _isBusy;
    private string _sortColumn = "Severity";
    private bool _sortAscending = false;

    public DiagnosticsWindow()
    {
        InitializeComponent();
        IssuesListView.ItemsSource = _displayed;
        Loaded += async (_, _) => await RunScanAsync();
    }

    private async Task RunScanAsync()
    {
        if (_isBusy) return;
        _isBusy = true;
        ScanButton.IsEnabled = false;
        SummaryText.Text = "Đang rà soát tiến trình treo, Event Log, cổng mạng, Driver và xung đột...";

        try
        {
            var report = await _diagnostics.ScanAllAsync();
            _allIssues = report.Issues;
            ApplyFilterAndSort();
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(this, "Lỗi chẩn đoán", $"Không thể hoàn tất quét chẩn đoán: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            ScanButton.IsEnabled = true;
        }
    }

    private void ApplyFilterAndSort()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var filtered = _allIssues.Where(i =>
        {
            if (FilterHang.IsChecked == true &&
                i.Category is not (DiagnosticCategory.HungProcess or DiagnosticCategory.EventLogHangCrash))
                return false;

            if (FilterConflict.IsChecked == true &&
                i.Category is not (DiagnosticCategory.SoftwareConflict or DiagnosticCategory.PortConflict))
                return false;

            if (FilterDriver.IsChecked == true &&
                i.Category is not (DiagnosticCategory.DriverDeviceConflict or DiagnosticCategory.ServiceFailure))
                return false;

            if (FilterPath.IsChecked == true &&
                i.Category != DiagnosticCategory.PathStartupConflict)
                return false;

            if (!string.IsNullOrEmpty(query))
            {
                return i.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       i.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       i.RootCause.Contains(query, StringComparison.OrdinalIgnoreCase);
            }

            return true;
        });

        IEnumerable<DiagnosticIssue> sorted = _sortColumn switch
        {
            "Category" => _sortAscending
                ? filtered.OrderBy(i => i.CategoryLabel)
                : filtered.OrderByDescending(i => i.CategoryLabel),
            "Title" => _sortAscending
                ? filtered.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => _sortAscending
                ? filtered.OrderBy(i => i.Severity).ThenBy(i => i.Title)
                : filtered.OrderByDescending(i => i.Severity).ThenBy(i => i.Title)
        };

        var list = sorted.ToList();
        _displayed.Clear();
        foreach (var item in list)
            _displayed.Add(item);

        int crit = _allIssues.Count(i => i.Severity == DiagnosticSeverity.Critical);
        int warn = _allIssues.Count(i => i.Severity == DiagnosticSeverity.Warning);
        int info = _allIssues.Count(i => i.Severity == DiagnosticSeverity.Info);

        SummaryText.Text = _allIssues.Count == 0
            ? "Hệ thống ổn định — Không phát hiện treo ứng dụng hay xung đột."
            : $"Hiển thị {list.Count}/{_allIssues.Count} vấn đề • {crit} Nghiêm trọng • {warn} Cảnh báo • {info} Thông tin";
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e) => await RunScanAsync();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyFilterAndSort();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyFilterAndSort();
    }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string col }) return;
        if (_sortColumn == col)
            _sortAscending = !_sortAscending;
        else
        {
            _sortColumn = col;
            _sortAscending = col != "Severity";
        }

        string Arrow(string c) => _sortColumn == c ? (_sortAscending ? " ▲" : " ▼") : string.Empty;
        SortSeverityHeader.Content = "Mức độ" + Arrow("Severity");
        SortCategoryHeader.Content = "Phân loại" + Arrow("Category");
        SortTitleHeader.Content = "Vấn đề & Nguyên nhân" + Arrow("Title");

        ApplyFilterAndSort();
    }

    private void IssuesListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IssuesListView.SelectedItem is DiagnosticIssue issue)
        {
            DetailTitleText.Text = $"{issue.Title} [{issue.SeverityLabel}]";
            DetailDescText.Text = $"{issue.Description}\nNguyên nhân: {issue.RootCause}";
            DetailRecommendText.Text = $"Khuyến nghị: {issue.Recommendation}";
        }
    }

    private async void KillIssueProcess_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: DiagnosticIssue issue } || !issue.TargetPid.HasValue)
            return;

        var okConfirm = AppDialog.Confirm(
            this,
            "Xác nhận tắt tiến trình",
            $"Bạn có muốn tắt tiến trình PID {issue.TargetPid.Value} liên quan đến:\n{issue.Title}?",
            AppDialogType.Warning,
            "Tắt tiến trình",
            "Hủy");

        if (!okConfirm) return;

        var (ok, err) = await Task.Run(() => _monitor.KillProcess(issue.TargetPid.Value));
        if (!ok)
        {
            AppDialog.ShowError(this, "Không thể tắt tiến trình", $"Lỗi: {err}");
            return;
        }

        _allIssues.RemoveAll(i => i.Id == issue.Id);
        ApplyFilterAndSort();
        AppDialog.ShowSuccess(this, "Đã xử lý", $"Đã tắt tiến trình PID {issue.TargetPid.Value}.");
    }

    private void CopyReportButton_Click(object sender, RoutedEventArgs e)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== BÁO CÁO CHẨN ĐOÁN HỆ THỐNG ({DateTime.Now:dd/MM/yyyy HH:mm:ss}) ===");
        foreach (var i in _displayed)
        {
            sb.AppendLine($"[{i.SeverityLabel}] [{i.CategoryLabel}] {i.Title}");
            sb.AppendLine($"  Chi tiết   : {i.Description}");
            sb.AppendLine($"  Nguyên nhân: {i.RootCause}");
            sb.AppendLine($"  Khuyến nghị: {i.Recommendation}");
            sb.AppendLine();
        }

        System.Windows.Clipboard.SetText(sb.ToString());
        AppDialog.ShowSuccess(this, "Đã sao chép", $"Đã sao chép báo cáo ({_displayed.Count} mục) vào Clipboard.");
    }

    private void OpenEventViewer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("eventvwr.msc") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(this, "Lỗi", $"Không thể mở Event Viewer: {ex.Message}");
        }
    }

    private void OpenDeviceManager_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(this, "Lỗi", $"Không thể mở Device Manager: {ex.Message}");
        }
    }

    private void RunFixAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: DiagnosticIssue issue } ||
            string.IsNullOrWhiteSpace(issue.FixCommand))
            return;

        var (ok, err) = CoreProcessMonitorService.RunApplication(issue.FixCommand, false);
        if (!ok)
            AppDialog.ShowError(this, "Không thể mở công cụ", $"Lỗi: {err}");
    }

    private void LookupIssue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: DiagnosticIssue issue })
            return;

        var query = issue.Title;
        var parenIdx = query.IndexOf('(');
        if (parenIdx > 3)
            query = query[..parenIdx].Trim();

        var win = new ErrorLookupWindow(query)
        {
            Owner = this
        };
        win.ShowDialog();
    }
}
