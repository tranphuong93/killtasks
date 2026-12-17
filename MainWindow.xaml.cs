using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KillTask.Core.Models;
using KillTask.Core.Services;
using KillTask.Models;
using KillTask.Services;

namespace KillTask;

public partial class MainWindow : Window
{
    private readonly ProcessMonitorService _monitor = new();
    private readonly DispatcherTimer _timer;
    private readonly ObservableCollection<AppGroupItem> _filteredGroups = new();
    private readonly ObservableCollection<ProcessItem> _flatProcesses = new();
    private List<ProcessSnapshotGroup> _latestSnapshot = new();
    private readonly HashSet<string> _expandedGroupKeys = new(StringComparer.OrdinalIgnoreCase);

    private bool _isPaused;
    private bool _isRefreshing;
    private string? _selectedGroupKey;
    private string _sortColumn = "AppName";
    private bool _sortAscending = true;
    private bool _isSidebarCollapsed;
    private double _expandedSidebarWidth = 220;

    public MainWindow()
    {
        InitializeComponent();
        AppGroupsListView.ItemsSource = _filteredGroups;
        FlatProcessesListView.ItemsSource = _flatProcesses;

        DiagnosticsView.LookupRequested += async query =>
        {
            SwitchSection("Lookup");
            await ErrorLookupView.SearchWithQueryAsync(query);
        };

        Closing += (_, _) => NetworkAdminView.StopBackgroundTasks();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();

        Loaded += async (_, _) =>
        {
            await RefreshAsync();
            _timer.Start();
        };
    }

    private async Task RefreshAsync()
    {
        if (_isRefreshing)
            return;

        _isRefreshing = true;
        try
        {
            foreach (var group in _filteredGroups)
            {
                if (group.IsExpanded)
                    _expandedGroupKeys.Add(group.GroupKey);
                else
                    _expandedGroupKeys.Remove(group.GroupKey);
            }

            var snapshot = await Task.Run(() => _monitor.CaptureSnapshot());
            _latestSnapshot = snapshot;
            ApplyFilterAndBind();
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void ApplyFilterAndBind()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var filtered = _latestSnapshot.Where(g =>
        {
            if (FilterWindowed.IsChecked == true && !g.HasVisibleWindow)
                return false;
            if (FilterImportant.IsChecked == true && g.Importance == ImportanceLevel.Normal)
                return false;
            if (FilterNormal.IsChecked == true && g.Importance != ImportanceLevel.Normal)
                return false;
            if (FilterMultiProc.IsChecked == true && g.Processes.Count <= 1)
                return false;

            if (!string.IsNullOrEmpty(query))
            {
                bool matchApp = g.AppName.Contains(query, StringComparison.OrdinalIgnoreCase);
                bool matchPath = g.ExecutablePath.Contains(query, StringComparison.OrdinalIgnoreCase);
                bool matchProc = g.Processes.Any(p =>
                    p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.WindowTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase));

                if (!matchApp && !matchPath && !matchProc)
                    return false;
            }

            return true;
        });

        IEnumerable<ProcessSnapshotGroup> sorted = _sortColumn switch
        {
            "ProcessCount" => _sortAscending
                ? filtered.OrderBy(g => g.Processes.Count).ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(g => g.Processes.Count).ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase),
            "Importance" => _sortAscending
                ? filtered.OrderBy(g => g.Importance).ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(g => g.Importance).ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase),
            "ExecutablePath" => _sortAscending
                ? filtered.OrderBy(g => g.ExecutablePath, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(g => g.ExecutablePath, StringComparer.CurrentCultureIgnoreCase),
            _ => _sortAscending
                ? filtered.OrderByDescending(g => g.HasVisibleWindow).ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(g => g.HasVisibleWindow).ThenByDescending(g => g.AppName, StringComparer.CurrentCultureIgnoreCase)
        };

        var sortedList = sorted.ToList();

        foreach (var existing in _filteredGroups)
        {
            if (existing.IsExpanded)
                _expandedGroupKeys.Add(existing.GroupKey);
            else
                _expandedGroupKeys.Remove(existing.GroupKey);
        }

        _filteredGroups.Clear();
        AppGroupItem? toSelect = null;

        foreach (var snap in sortedList)
        {
            var item = new AppGroupItem
            {
                GroupKey = snap.GroupKey,
                AppName = snap.AppName,
                ExecutablePath = snap.ExecutablePath,
                DirectoryPath = snap.DirectoryPath,
                CompanyName = snap.CompanyName,
                Icon = !string.IsNullOrWhiteSpace(snap.DirectoryPath)
                    ? _monitor.GetIcon(snap.ExecutablePath)
                    : null,
                HasVisibleWindow = snap.HasVisibleWindow,
                Importance = snap.Importance,
                ImportanceBadge = snap.ImportanceBadge,
                ImportanceReason = snap.ImportanceReason,
                ProcessCount = snap.Processes.Count,
                IsExpanded = _expandedGroupKeys.Contains(snap.GroupKey)
            };

            foreach (var p in snap.Processes)
                item.Processes.Add(p);

            _filteredGroups.Add(item);

            if (_selectedGroupKey != null &&
                string.Equals(item.GroupKey, _selectedGroupKey, StringComparison.OrdinalIgnoreCase))
            {
                toSelect = item;
            }
        }

        if (toSelect != null)
            AppGroupsListView.SelectedItem = toSelect;

        int totalApps = _latestSnapshot.Count;
        int totalProcs = _latestSnapshot.Sum(g => g.Processes.Count);
        int importantApps = _latestSnapshot.Count(g => g.Importance != ImportanceLevel.Normal);

        if (GroupModeCheckBox.IsChecked == false)
        {
            var flat = sortedList
                .SelectMany(g => g.Processes)
                .Where(p =>
                {
                    if (FilterWindowed.IsChecked == true && !p.HasWindow) return false;
                    if (FilterImportant.IsChecked == true && p.Importance == ImportanceLevel.Normal) return false;
                    if (FilterNormal.IsChecked == true && p.Importance != ImportanceLevel.Normal) return false;
                    if (!string.IsNullOrEmpty(query))
                    {
                        return p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               p.WindowTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               p.ExecutablePath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase);
                    }
                    return true;
                });

            IEnumerable<ProcessItem> sortedFlat = _sortColumn switch
            {
                "ProcessCount" => _sortAscending ? flat.OrderBy(p => p.Pid) : flat.OrderByDescending(p => p.Pid),
                "Importance" => _sortAscending ? flat.OrderBy(p => p.Importance) : flat.OrderByDescending(p => p.Importance),
                "ExecutablePath" => _sortAscending ? flat.OrderBy(p => p.ExecutablePath, StringComparer.CurrentCultureIgnoreCase) : flat.OrderByDescending(p => p.ExecutablePath, StringComparer.CurrentCultureIgnoreCase),
                _ => _sortAscending ? flat.OrderBy(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase) : flat.OrderByDescending(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase)
            };

            var flatList = sortedFlat.ToList();
            _flatProcesses.Clear();
            foreach (var p in flatList)
                _flatProcesses.Add(p);

            SummaryText.Text = $"Chế độ không gom nhóm: {flatList.Count}/{totalProcs} tiến trình";
        }
        else
        {
            SummaryText.Text = $"Hiển thị {sortedList.Count}/{totalApps} ứng dụng • {totalProcs} tiến trình • {importantApps} quan trọng";
        }
    }

    private void GroupMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool isGrouped = GroupModeCheckBox.IsChecked == true;
        AppGroupsListView.Visibility = isGrouped ? Visibility.Visible : Visibility.Collapsed;
        FlatProcessesListView.Visibility = isGrouped ? Visibility.Collapsed : Visibility.Visible;
        Col0HeaderText.Text = isGrouped ? "Mở" : "PID";
        ApplyFilterAndBind();
    }

    private async void ViewGroupProcessesButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: AppGroupItem group })
            return;

        var win = new GroupProcessesWindow(group, _monitor, ConfirmKill)
        {
            Owner = this
        };
        win.ShowDialog();
        if (win.DidKillAny)
            await RefreshAsync();
    }

    private void FlatProcessesListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FlatProcessesListView.SelectedItem is ProcessItem proc)
        {
            DetailTitleText.Text = $"{proc.ProcessName} (PID: {proc.Pid} • {proc.ImportanceBadge})";
            DetailReasonText.Text = proc.ImportanceReason;
            DetailPathText.Text = $"Vị trí: {(string.IsNullOrWhiteSpace(proc.ExecutablePath) ? "Tiến trình hệ thống" : proc.ExecutablePath)}";
            CopyPathButton.IsEnabled = !string.IsNullOrWhiteSpace(proc.ExecutablePath);
        }
    }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string column })
            return;

        if (_sortColumn == column)
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            _sortAscending = column is "AppName" or "ExecutablePath";
        }

        UpdateSortHeaderLabels();
        ApplyFilterAndBind();
    }

    private void UpdateSortHeaderLabels()
    {
        string Arrow(string col) => _sortColumn == col ? (_sortAscending ? " ▲" : " ▼") : string.Empty;
        SortAppNameHeader.Content = "Ứng dụng" + Arrow("AppName");
        SortCountHeader.Content = "SL" + Arrow("ProcessCount");
        SortImportanceHeader.Content = "Mức độ" + Arrow("Importance");
        SortPathHeader.Content = "Vị trí tệp thực thi" + Arrow("ExecutablePath");
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.R && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            OpenRunDialog();
        }
    }

    private void RunAppButton_Click(object sender, RoutedEventArgs e)
    {
        OpenRunDialog();
    }

    private async void NavProcessesButton_Click(object sender, RoutedEventArgs e)
    {
        SwitchSection("Processes");
        await RefreshAsync();
    }

    private async void JunkCleanerButton_Click(object sender, RoutedEventArgs e)
    {
        SwitchSection("Junk");
        await JunkCleanerView.InitializeIfNeededAsync();
    }

    private async void DiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        SwitchSection("Diagnostics");
        await DiagnosticsView.InitializeIfNeededAsync();
    }

    private void ErrorLookupButton_Click(object sender, RoutedEventArgs e)
    {
        SwitchSection("Lookup");
    }

    private void SavedVaultButton_Click(object sender, RoutedEventArgs e)
    {
        SwitchSection("Vault");
        SavedVaultView.RefreshList();
    }

    private async void NetworkAdminButton_Click(object sender, RoutedEventArgs e)
    {
        SwitchSection("Network");
        await NetworkAdminView.InitializeIfNeededAsync();
    }

    private void SwitchSection(string section)
    {
        ProcessesView.Visibility = section == "Processes" ? Visibility.Visible : Visibility.Collapsed;
        NetworkAdminView.Visibility = section == "Network" ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsView.Visibility = section == "Diagnostics" ? Visibility.Visible : Visibility.Collapsed;
        ErrorLookupView.Visibility = section == "Lookup" ? Visibility.Visible : Visibility.Collapsed;
        JunkCleanerView.Visibility = section == "Junk" ? Visibility.Visible : Visibility.Collapsed;
        SavedVaultView.Visibility = section == "Vault" ? Visibility.Visible : Visibility.Collapsed;

        SetNavButtonActive(NavProcessesButton, section == "Processes");
        SetNavButtonActive(NavNetworkButton, section == "Network");
        SetNavButtonActive(NavDiagnosticsButton, section == "Diagnostics");
        SetNavButtonActive(NavLookupButton, section == "Lookup");
        SetNavButtonActive(NavJunkButton, section == "Junk");
        SetNavButtonActive(NavVaultButton, section == "Vault");
    }

    private static void SetNavButtonActive(System.Windows.Controls.Button btn, bool active)
    {
        if (active)
        {
            btn.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 246, 255));
            btn.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(29, 78, 216));
            btn.FontWeight = FontWeights.Bold;
        }
        else
        {
            btn.Background = System.Windows.Media.Brushes.Transparent;
            btn.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));
            btn.FontWeight = FontWeights.Medium;
        }
    }

    private void ToggleSidebarButton_Click(object sender, RoutedEventArgs e)
    {
        _isSidebarCollapsed = !_isSidebarCollapsed;
        if (_isSidebarCollapsed)
        {
            _expandedSidebarWidth = Math.Max(170, SidebarColumn.ActualWidth);
            SidebarColumn.MinWidth = 56;
            SidebarColumn.Width = new GridLength(56);
            SplitterColumn.Width = new GridLength(0);
            SidebarSplitter.IsEnabled = false;
            ToggleSidebarButton.Content = "▶";

            SetSidebarLabelsVisibility(Visibility.Collapsed);
        }
        else
        {
            SidebarColumn.MinWidth = 170;
            SidebarColumn.Width = new GridLength(_expandedSidebarWidth);
            SplitterColumn.Width = new GridLength(5);
            SidebarSplitter.IsEnabled = true;
            ToggleSidebarButton.Content = "◀";

            SetSidebarLabelsVisibility(Visibility.Visible);
        }
    }

    private void SetSidebarLabelsVisibility(Visibility vis)
    {
        SidebarBrandPanel.Visibility = vis;
        SidebarFooterHint.Visibility = vis;
        NavProcText.Visibility = vis;
        NavNetText.Visibility = vis;
        NavDiagText.Visibility = vis;
        NavLookupText.Visibility = vis;
        NavJunkText.Visibility = vis;
        NavVaultText.Visibility = vis;
    }

    private void SidebarSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (!_isSidebarCollapsed && SidebarColumn.ActualWidth >= 170)
            _expandedSidebarWidth = SidebarColumn.ActualWidth;
    }

    private async void OpenRunDialog()
    {
        var dlg = new RunDialog
        {
            Owner = this
        };

        if (dlg.ShowDialog() == true)
        {
            await Task.Delay(350);
            await RefreshAsync();
        }
    }

    private void TogglePauseButton_Click(object sender, RoutedEventArgs e)
    {
        _isPaused = !_isPaused;
        if (_isPaused)
        {
            _timer.Stop();
            TogglePauseButton.Content = "▶ Tiếp tục";
            LiveStatusText.Text = "Đã tạm dừng";
            LiveDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(217, 119, 6));
        }
        else
        {
            _timer.Start();
            TogglePauseButton.Content = "⏸ Tạm dừng";
            LiveStatusText.Text = "Theo dõi thời gian thực";
            LiveDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 163, 74));
            _ = RefreshAsync();
        }
    }

    private async void RefreshNowButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilterAndBind();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        ApplyFilterAndBind();
    }

    private void AppGroupsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppGroupsListView.SelectedItem is AppGroupItem group)
        {
            _selectedGroupKey = group.GroupKey;
            DetailTitleText.Text = $"{group.AppName} ({group.ImportanceBadge})";
            DetailReasonText.Text = group.ImportanceReason;
            DetailPathText.Text = $"Vị trí: {group.ExecutablePath}";
            CopyPathButton.IsEnabled = !string.IsNullOrWhiteSpace(group.DirectoryPath);
        }
        else
        {
            CopyPathButton.IsEnabled = false;
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: AppGroupItem group })
            return;

        if (string.IsNullOrWhiteSpace(group.ExecutablePath) || !File.Exists(group.ExecutablePath))
        {
            if (!string.IsNullOrWhiteSpace(group.DirectoryPath) && Directory.Exists(group.DirectoryPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{group.DirectoryPath}\"")
                {
                    UseShellExecute = true
                });
            }
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{group.ExecutablePath}\"")
        {
            UseShellExecute = true
        });
    }

    private async void KillGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: AppGroupItem group })
            return;

        if (!ConfirmKill(group.AppName, group.ProcessCount, group.Importance, group.ImportanceReason))
            return;

        var pids = group.Processes.Select(p => p.Pid).ToList();
        var (killed, failed, lastError) = await Task.Run(() => _monitor.KillGroup(pids));

        if (failed > 0)
        {
            AppDialog.ShowWarning(
                this,
                "Thông báo kết quả",
                $"Đã tắt {killed} tiến trình, nhưng có {failed} tiến trình không thể tắt.\n\nChi tiết: {lastError ?? "Không đủ quyền (Access Denied). Hãy thử chạy ứng dụng với quyền Administrator."}");
        }

        await RefreshAsync();
    }

    private async void KillSingleProcessButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ProcessItem proc })
            return;

        if (!ConfirmKill($"{proc.ProcessName} (PID: {proc.Pid})", 1, proc.Importance, proc.ImportanceReason))
            return;

        var (ok, error) = await Task.Run(() => _monitor.KillProcess(proc.Pid));
        if (!ok)
        {
            AppDialog.ShowError(
                this,
                "Không thể tắt tiến trình",
                $"Không thể tắt tiến trình PID {proc.Pid}.\n\nLỗi: {error}\nGợi ý: Tiến trình hệ thống có thể yêu cầu quyền Administrator hoặc được Windows bảo vệ.");
        }

        await RefreshAsync();
    }

    private bool ConfirmKill(string targetName, int count, ImportanceLevel level, string reason)
    {
        if (level == ImportanceLevel.MustNotKill)
        {
            return AppDialog.Confirm(
                this,
                "Cảnh báo tiến trình hệ thống cốt lõi",
                $"CẢNH BÁO NGHIÊM TRỌNG — KHÔNG ĐƯỢC TẮT!\n\n" +
                $"Tiến trình: {targetName} ({count} tiến trình)\n" +
                $"Lý do: {reason}\n\n" +
                $"Nếu bạn cố tình tắt, Windows có thể bị màn hình xanh (BSOD), mất dữ liệu chưa lưu hoặc khởi động lại ngay lập tức.\n\n" +
                $"Bạn có chắc chắn vẫn muốn thử tắt không?",
                AppDialogType.Danger,
                "Vẫn tắt",
                "Giữ nguyên");
        }

        if (level == ImportanceLevel.ShouldNotKill)
        {
            return AppDialog.Confirm(
                this,
                "Xác nhận tắt tiến trình quan trọng",
                $"LƯU Ý — KHÔNG NÊN TẮT\n\n" +
                $"Tiến trình: {targetName} ({count} tiến trình)\n" +
                $"Lý do: {reason}\n\n" +
                $"Bạn có muốn tiếp tục tắt tiến trình này không?",
                AppDialogType.Warning,
                "Tiếp tục tắt",
                "Hủy");
        }

        return AppDialog.Confirm(
            this,
            "Xác nhận tắt ứng dụng",
            $"Bạn có muốn tắt {targetName} ({count} tiến trình) ngay bây giờ không?",
            AppDialogType.Question,
            "Tắt ngay",
            "Hủy");
    }

    private void CopyPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppGroupsListView.SelectedItem is AppGroupItem group &&
            !string.IsNullOrWhiteSpace(group.ExecutablePath))
        {
            System.Windows.Clipboard.SetText(group.ExecutablePath);
            DetailPathText.Text = $"Đã sao chép: {group.ExecutablePath}";
        }
        else if (FlatProcessesListView.SelectedItem is ProcessItem proc &&
                 !string.IsNullOrWhiteSpace(proc.ExecutablePath))
        {
            System.Windows.Clipboard.SetText(proc.ExecutablePath);
            DetailPathText.Text = $"Đã sao chép: {proc.ExecutablePath}";
        }
    }

    private void CopyGroupAppName_Click(object sender, RoutedEventArgs e)
    {
        if (AppGroupsListView.SelectedItem is AppGroupItem g)
            CopyWithFeedback(g.AppName);
    }

    private void CopyGroupPath_Click(object sender, RoutedEventArgs e)
    {
        if (AppGroupsListView.SelectedItem is AppGroupItem g)
            CopyWithFeedback(g.ExecutablePath);
    }

    private void CopyGroupAll_Click(object sender, RoutedEventArgs e)
    {
        if (AppGroupsListView.SelectedItem is AppGroupItem g)
            CopyWithFeedback($"{g.AppName} ({g.ProcessCount} tiến trình) | {g.ImportanceBadge}\nVị trí: {g.ExecutablePath}\nGhi chú: {g.ImportanceReason}");
    }

    private void CopyFlatProcName_Click(object sender, RoutedEventArgs e)
    {
        if (FlatProcessesListView.SelectedItem is ProcessItem p)
            CopyWithFeedback(p.ProcessName);
    }

    private void CopyFlatPid_Click(object sender, RoutedEventArgs e)
    {
        if (FlatProcessesListView.SelectedItem is ProcessItem p)
            CopyWithFeedback(p.Pid.ToString());
    }

    private void CopyFlatPath_Click(object sender, RoutedEventArgs e)
    {
        if (FlatProcessesListView.SelectedItem is ProcessItem p)
            CopyWithFeedback(string.IsNullOrWhiteSpace(p.ExecutablePath) ? p.ProcessName : p.ExecutablePath);
    }

    private void CopyWithFeedback(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        System.Windows.Clipboard.SetText(text);
        DetailPathText.Text = $"Đã sao chép: {(text.Length > 90 ? text[..90] + "..." : text)}";
    }
}
