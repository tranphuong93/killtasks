using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask.Views;

public partial class JunkCleanerView : System.Windows.Controls.UserControl
{
    private readonly JunkCleanerService _cleaner = new();
    private readonly ObservableCollection<JunkAppGroupViewModel> _displayedGroups = new();
    private readonly ObservableCollection<JunkItem> _flatItems = new();
    private List<JunkItem> _allItems = new();
    private bool _isBusy;
    private bool _initialized;
    private string _sortColumn = "TotalSizeBytes";
    private bool _sortAscending = false;

    public JunkCleanerView()
    {
        InitializeComponent();
        JunkGroupsListView.ItemsSource = _displayedGroups;
        FlatJunkListView.ItemsSource = _flatItems;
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
        SetBusy(true, "Đang quét file/folder thừa và registry không còn thuộc ứng dụng nào...");
        try
        {
            var result = await _cleaner.ScanAsync();
            _allItems = result.Items;
            ApplyFilter();
            StatusText.Text = $"Quét xong: {_displayedGroups.Count} nhóm ứng dụng ({result.FileFolderCount} file/folder, {result.RegistryCount} Registry thừa).";
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(OwnerWindow, "Lỗi", $"Lỗi khi quét rác: {ex.Message}");
        }
        finally
        {
            SetBusy(false, StatusText.Text);
        }
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        var filteredItems = _allItems.Where(item =>
        {
            if (FilterFiles.IsChecked == true && item.Category == JunkCategory.OrphanRegistry) return false;
            if (FilterRegistry.IsChecked == true && item.Category != JunkCategory.OrphanRegistry) return false;
            if (FilterNonZero.IsChecked == true && item.SizeBytes <= 0) return false;

            if (!string.IsNullOrEmpty(query))
            {
                return item.AppGroup.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       item.TargetPath.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        var groupedQuery = filteredItems
            .GroupBy(i => i.AppGroup, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                var vm = new JunkAppGroupViewModel
                {
                    AppName = list[0].AppGroup,
                    Hint = list.Select(x => x.AppGroupHint).FirstOrDefault(h => !string.IsNullOrEmpty(h)) ?? string.Empty,
                    SamplePath = list[0].TargetPath,
                    FileFolderCount = list.Count(i => i.Category != JunkCategory.OrphanRegistry),
                    RegistryCount = list.Count(i => i.Category == JunkCategory.OrphanRegistry),
                    TotalSizeBytes = list.Sum(i => i.SizeBytes),
                    IsSelected = list.Any(i => i.IsSelected)
                };
                foreach (var item in list) vm.Items.Add(item);
                return vm;
            });

        IEnumerable<JunkAppGroupViewModel> sortedGroups = _sortColumn switch
        {
            "AppName" => _sortAscending ? groupedQuery.OrderBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase) : groupedQuery.OrderByDescending(g => g.AppName, StringComparer.CurrentCultureIgnoreCase),
            "ItemCount" => _sortAscending ? groupedQuery.OrderBy(g => g.Items.Count).ThenBy(g => g.AppName) : groupedQuery.OrderByDescending(g => g.Items.Count).ThenBy(g => g.AppName),
            "SamplePath" => _sortAscending ? groupedQuery.OrderBy(g => g.SamplePath, StringComparer.CurrentCultureIgnoreCase) : groupedQuery.OrderByDescending(g => g.SamplePath, StringComparer.CurrentCultureIgnoreCase),
            _ => _sortAscending ? groupedQuery.OrderBy(g => g.TotalSizeBytes).ThenBy(g => g.Items.Count) : groupedQuery.OrderByDescending(g => g.TotalSizeBytes).ThenByDescending(g => g.Items.Count)
        };

        _displayedGroups.Clear();
        foreach (var g in sortedGroups) _displayedGroups.Add(g);

        if (GroupModeCheckBox.IsChecked == false)
        {
            IEnumerable<JunkItem> sortedFlat = _sortColumn switch
            {
                "AppName" => _sortAscending ? filteredItems.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase) : filteredItems.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
                "ItemCount" => _sortAscending ? filteredItems.OrderBy(i => i.CategoryLabel) : filteredItems.OrderByDescending(i => i.CategoryLabel),
                "SamplePath" => _sortAscending ? filteredItems.OrderBy(i => i.TargetPath, StringComparer.CurrentCultureIgnoreCase) : filteredItems.OrderByDescending(i => i.TargetPath, StringComparer.CurrentCultureIgnoreCase),
                _ => _sortAscending ? filteredItems.OrderBy(i => i.SizeBytes) : filteredItems.OrderByDescending(i => i.SizeBytes)
            };

            _flatItems.Clear();
            foreach (var item in sortedFlat) _flatItems.Add(item);
        }

        UpdateSummary();
    }

    private void GroupMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool isGrouped = GroupModeCheckBox.IsChecked == true;
        JunkGroupsListView.Visibility = isGrouped ? Visibility.Visible : Visibility.Collapsed;
        FlatJunkListView.Visibility = isGrouped ? Visibility.Collapsed : Visibility.Visible;
        ApplyFilter();
    }

    private void ViewGroupDetailButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: JunkAppGroupViewModel group }) return;
        var beforeIds = group.Items.Select(i => i.Id).ToHashSet();
        var win = new JunkGroupDetailWindow(group, _cleaner) { Owner = OwnerWindow };
        win.ShowDialog();

        if (win.DidCleanAny)
        {
            var remainingIds = group.Items.Select(i => i.Id).ToHashSet();
            var removedIds = beforeIds.Where(id => !remainingIds.Contains(id)).ToHashSet();
            _allItems.RemoveAll(i => removedIds.Contains(i.Id));
            ApplyFilter();
        }
        else
        {
            JunkGroupsListView.Items.Refresh();
            UpdateSummary();
        }
    }

    private void UpdateSummary()
    {
        var selected = _allItems.Where(i => i.IsSelected).ToList();
        long selectedBytes = selected.Sum(i => i.SizeBytes);
        SummaryText.Text = $"{_displayedGroups.Count} nhóm • Chọn {selected.Count}/{_allItems.Count} mục • Giải phóng: {JunkItem.FormatBytes(selectedBytes)}";
        CleanButton.IsEnabled = !_isBusy && selected.Count > 0;
    }

    private void SetBusy(bool busy, string status)
    {
        _isBusy = busy;
        ScanButton.IsEnabled = !busy;
        CleanButton.IsEnabled = !busy && _allItems.Any(i => i.IsSelected);
        StatusText.Text = status;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e) => await RunScanAsync();
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) ApplyFilter(); }
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) ApplyFilter(); }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string column }) return;
        if (_sortColumn == column) _sortAscending = !_sortAscending;
        else { _sortColumn = column; _sortAscending = column is "AppName" or "SamplePath"; }

        string Arrow(string col) => _sortColumn == col ? (_sortAscending ? " ▲" : " ▼") : string.Empty;
        SortAppHeader.Content = "Ứng dụng / Nhóm" + Arrow("AppName");
        SortItemsHeader.Content = "Số mục" + Arrow("ItemCount");
        SortSizeHeader.Content = "Dung lượng" + Arrow("TotalSizeBytes");
        SortPathHeader.Content = "Đường dẫn mẫu" + Arrow("SamplePath");
        ApplyFilter();
    }

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (GroupModeCheckBox.IsChecked == false)
        {
            foreach (var item in _flatItems) item.IsSelected = true;
            FlatJunkListView.Items.Refresh();
        }
        else
        {
            foreach (var group in _displayedGroups) group.SetAllItemsSelected(true);
            JunkGroupsListView.Items.Refresh();
        }
        UpdateSummary();
    }

    private void DeselectAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (GroupModeCheckBox.IsChecked == false)
        {
            foreach (var item in _flatItems) item.IsSelected = false;
            FlatJunkListView.Items.Refresh();
        }
        else
        {
            foreach (var group in _displayedGroups) group.SetAllItemsSelected(false);
            JunkGroupsListView.Items.Refresh();
        }
        UpdateSummary();
    }

    private void GroupCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox { DataContext: JunkAppGroupViewModel group } cb)
        {
            group.SetAllItemsSelected(cb.IsChecked == true);
            JunkGroupsListView.Items.Refresh();
            UpdateSummary();
        }
    }

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e)
    {
        foreach (var group in _displayedGroups) group.SyncSelectionFromChildren();
        UpdateSummary();
    }

    private async void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _allItems.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) return;

        long bytes = selected.Sum(i => i.SizeBytes);
        if (!AppDialog.Confirm(OwnerWindow, "Xác nhận dọn rác",
            $"Bạn có chắc chắn muốn xóa {selected.Count} mục rác đã chọn (dự kiến giải phóng {JunkItem.FormatBytes(bytes)})?\n\nLưu ý: Thao tác xóa file/folder và khóa Registry thừa không thể hoàn tác.",
            AppDialogType.Warning, "Dọn ngay", "Hủy"))
            return;

        SetBusy(true, "Đang dọn rác...");
        var progress = new Progress<(int Done, int Total, string Current)>(p =>
        {
            StatusText.Text = $"Đang dọn ({p.Done}/{p.Total}): {p.Current}";
        });

        var cleanResult = await Task.Run(() => _cleaner.Clean(selected, progress));
        if (cleanResult.CleanedItemIds.Count > 0)
        {
            _allItems.RemoveAll(i => cleanResult.CleanedItemIds.Contains(i.Id));
            ApplyFilter();
        }

        var summaryMsg =
            $"Hoàn tất dọn rác!\n\n" +
            $"• Đã dọn thành công: {cleanResult.CleanedCount} mục\n" +
            $"• Không thể xóa / Bỏ qua: {cleanResult.FailedCount} mục\n" +
            $"• Dung lượng đã giải phóng: {JunkItem.FormatBytes(cleanResult.FreedBytes)}";

        if (cleanResult.Errors.Count > 0)
            summaryMsg += $"\n\nLý do các mục chưa xóa được:\n  - {string.Join("\n  - ", cleanResult.Errors.Take(5))}";

        if (cleanResult.NeedsAdmin && !IsRunningAsAdmin())
        {
            summaryMsg += "\n\nMột số mục (như khóa Registry HKLM hoặc C:\\Windows\\Temp) yêu cầu quyền Administrator.\nBạn có muốn khởi động lại KillTask với quyền Administrator ngay không?";
            if (AppDialog.Confirm(OwnerWindow, "Kết quả dọn rác", summaryMsg, AppDialogType.Info, "Mở quyền Admin", "Đóng"))
            {
                RestartAsAdmin();
                return;
            }
        }
        else
        {
            if (cleanResult.FailedCount > 0 && cleanResult.CleanedCount == 0)
                AppDialog.ShowWarning(OwnerWindow, "Kết quả dọn rác", summaryMsg);
            else
                AppDialog.ShowSuccess(OwnerWindow, "Kết quả dọn rác", summaryMsg);
        }

        SetBusy(false, $"Đã xóa {cleanResult.CleanedCount} mục, còn lại {_allItems.Count} mục.");
    }

    private static bool IsRunningAsAdmin()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var principal = new System.Security.Principal.WindowsPrincipal(identity);
        return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    private void RestartAsAdmin()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true,
                    Verb = "runas"
                });
                System.Windows.Application.Current.Shutdown();
            }
        }
        catch (Exception ex)
        {
            AppDialog.ShowWarning(OwnerWindow, "Thông báo", $"Không thể mở quyền Administrator: {ex.Message}");
        }
    }

    private void CopyJunkGroupName_Click(object sender, RoutedEventArgs e)
    {
        if (JunkGroupsListView.SelectedItem is JunkAppGroupViewModel g)
        {
            System.Windows.Clipboard.SetText(g.AppName);
            StatusText.Text = $"Đã sao chép: {g.AppName}";
        }
    }

    private void CopyJunkGroupPath_Click(object sender, RoutedEventArgs e)
    {
        if (JunkGroupsListView.SelectedItem is JunkAppGroupViewModel g)
        {
            System.Windows.Clipboard.SetText(g.SamplePath);
            StatusText.Text = $"Đã sao chép: {g.SamplePath}";
        }
    }

    private void CopyFlatJunkName_Click(object sender, RoutedEventArgs e)
    {
        if (FlatJunkListView.SelectedItem is JunkItem i)
        {
            System.Windows.Clipboard.SetText(i.Name);
            StatusText.Text = $"Đã sao chép: {i.Name}";
        }
    }

    private void CopyFlatJunkPath_Click(object sender, RoutedEventArgs e)
    {
        if (FlatJunkListView.SelectedItem is JunkItem i)
        {
            System.Windows.Clipboard.SetText(i.TargetPath);
            StatusText.Text = $"Đã sao chép: {i.TargetPath}";
        }
    }
}
