using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask.Views;

public partial class DiagnosticsView : System.Windows.Controls.UserControl
{
    private readonly SystemDiagnosticsService _diagnostics = new();
    private readonly CoreProcessMonitorService _monitor = new();
    private readonly TranslationService _translator = new();
    private readonly ObservableCollection<DiagnosticIssue> _displayed = new();
    private List<DiagnosticIssue> _allIssues = new();
    private bool _isBusy;
    private bool _initialized;
    private string _sortColumn = "Severity";
    private bool _sortAscending = false;

    public event Action<string>? LookupRequested;

    public DiagnosticsView()
    {
        InitializeComponent();
        IssuesListView.ItemsSource = _displayed;
    }

    public async Task InitializeIfNeededAsync()
    {
        if (_initialized) return;
        _initialized = true;
        await RunScanAsync();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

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
            AppDialog.ShowError(OwnerWindow, "Lỗi chẩn đoán", $"Không thể hoàn tất quét chẩn đoán: {ex.Message}");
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
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        var filtered = _allIssues.Where(i =>
        {
            if (FilterHang.IsChecked == true && i.Category is not (DiagnosticCategory.HungProcess or DiagnosticCategory.EventLogHangCrash)) return false;
            if (FilterConflict.IsChecked == true && i.Category is not (DiagnosticCategory.SoftwareConflict or DiagnosticCategory.PortConflict)) return false;
            if (FilterDriver.IsChecked == true && i.Category is not (DiagnosticCategory.DriverDeviceConflict or DiagnosticCategory.ServiceFailure)) return false;
            if (FilterPath.IsChecked == true && i.Category != DiagnosticCategory.PathStartupConflict) return false;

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
            "Category" => _sortAscending ? filtered.OrderBy(i => i.CategoryLabel) : filtered.OrderByDescending(i => i.CategoryLabel),
            "Title" => _sortAscending ? filtered.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase) : filtered.OrderByDescending(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => _sortAscending ? filtered.OrderBy(i => i.Severity).ThenBy(i => i.Title) : filtered.OrderByDescending(i => i.Severity).ThenBy(i => i.Title)
        };

        var list = sorted.ToList();
        _displayed.Clear();
        foreach (var item in list) _displayed.Add(item);

        int crit = _allIssues.Count(i => i.Severity == DiagnosticSeverity.Critical);
        int warn = _allIssues.Count(i => i.Severity == DiagnosticSeverity.Warning);
        int info = _allIssues.Count(i => i.Severity == DiagnosticSeverity.Info);

        SummaryText.Text = _allIssues.Count == 0
            ? "Hệ thống ổn định — Không phát hiện treo ứng dụng hay xung đột."
            : $"Hiển thị {list.Count}/{_allIssues.Count} vấn đề • {crit} Nghiêm trọng • {warn} Cảnh báo • {info} Thông tin";
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e) => await RunScanAsync();
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) ApplyFilterAndSort(); }
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) ApplyFilterAndSort(); }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string col }) return;
        if (_sortColumn == col) _sortAscending = !_sortAscending;
        else { _sortColumn = col; _sortAscending = col != "Severity"; }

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
        if (sender is not System.Windows.Controls.Button { Tag: DiagnosticIssue issue } || !issue.TargetPid.HasValue) return;

        if (!AppDialog.Confirm(OwnerWindow, "Xác nhận tắt tiến trình",
            $"Bạn có muốn tắt tiến trình PID {issue.TargetPid.Value} liên quan đến:\n{issue.Title}?",
            AppDialogType.Warning, "Tắt tiến trình", "Hủy"))
            return;

        var (ok, err) = await Task.Run(() => _monitor.KillProcess(issue.TargetPid.Value));
        if (!ok) { AppDialog.ShowError(OwnerWindow, "Không thể tắt tiến trình", $"Lỗi: {err}"); return; }

        _allIssues.RemoveAll(i => i.Id == issue.Id);
        ApplyFilterAndSort();
        AppDialog.ShowSuccess(OwnerWindow, "Đã xử lý", $"Đã tắt tiến trình PID {issue.TargetPid.Value}.");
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
        AppDialog.ShowSuccess(OwnerWindow, "Đã sao chép", $"Đã sao chép báo cáo ({_displayed.Count} mục) vào Clipboard.");
    }

    private void OpenEventViewer_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("eventvwr.msc") { UseShellExecute = true }); }
        catch (Exception ex) { AppDialog.ShowError(OwnerWindow, "Lỗi", $"Không thể mở Event Viewer: {ex.Message}"); }
    }

    private void OpenDeviceManager_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); }
        catch (Exception ex) { AppDialog.ShowError(OwnerWindow, "Lỗi", $"Không thể mở Device Manager: {ex.Message}"); }
    }

    private void RunFixAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: DiagnosticIssue issue } || string.IsNullOrWhiteSpace(issue.FixCommand)) return;
        var (ok, err) = CoreProcessMonitorService.RunApplication(issue.FixCommand, false);
        if (!ok) AppDialog.ShowError(OwnerWindow, "Không thể mở công cụ", $"Lỗi: {err}");
    }

    private void LookupIssue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: DiagnosticIssue issue }) return;
        var query = issue.Title;
        var parenIdx = query.IndexOf('(');
        if (parenIdx > 3) query = query[..parenIdx].Trim();
        LookupRequested?.Invoke(query);
    }

    private void CopyIssueTitle_Click(object sender, RoutedEventArgs e)
    {
        if (IssuesListView.SelectedItem is DiagnosticIssue i)
        {
            System.Windows.Clipboard.SetText(i.Title);
            SummaryText.Text = $"Đã sao chép tiêu đề: {i.Title}";
        }
    }

    private void CopyIssueCause_Click(object sender, RoutedEventArgs e)
    {
        if (IssuesListView.SelectedItem is DiagnosticIssue i)
        {
            System.Windows.Clipboard.SetText($"Nguyên nhân: {i.RootCause}\nKhuyến nghị: {i.Recommendation}");
            SummaryText.Text = "Đã sao chép nguyên nhân & khuyến nghị.";
        }
    }

    private void CopyIssueAll_Click(object sender, RoutedEventArgs e)
    {
        if (IssuesListView.SelectedItem is DiagnosticIssue i)
        {
            System.Windows.Clipboard.SetText($"[{i.SeverityLabel}] {i.Title}\nChi tiết: {i.Description}\nNguyên nhân: {i.RootCause}\nKhuyến nghị: {i.Recommendation}");
            SummaryText.Text = "Đã sao chép toàn bộ thông tin vấn đề.";
        }
    }

    private async void TranslateSelectedIssue_Click(object sender, RoutedEventArgs e)
    {
        if (IssuesListView.SelectedItem is not DiagnosticIssue i)
        {
            AppDialog.ShowInfo(OwnerWindow, "Chưa chọn mục", "Vui lòng chọn một vấn đề trong danh sách để dịch.");
            return;
        }

        SummaryText.Text = "Đang dịch chi tiết thông báo hệ thống...";
        var raw = $"{i.Title}\n{i.Description}\n{i.RootCause}";
        var (translated, online) = await _translator.TranslateToVietnameseAsync(raw);
        var mode = online ? "Dịch trực tuyến" : "Dịch bằng từ điển ngoại tuyến";
        AppDialog.ShowInfo(OwnerWindow, $"Bản dịch thông báo ({mode})", translated);
        SummaryText.Text = $"Đã dịch xong ({mode}).";
    }
}
