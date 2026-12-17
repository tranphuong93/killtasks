using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask;

public partial class JunkGroupDetailWindow : Window
{
    private readonly JunkAppGroupViewModel _group;
    private readonly JunkCleanerService _cleaner;
    private readonly ObservableCollection<JunkItem> _displayed = new();
    private string _sortColumn = "Size";
    private bool _sortAscending = false;

    public bool DidCleanAny { get; private set; }

    public JunkGroupDetailWindow(JunkAppGroupViewModel group, JunkCleanerService cleaner)
    {
        InitializeComponent();
        _group = group;
        _cleaner = cleaner;

        Title = $"Danh sách rác — {group.AppName}";
        GroupTitleText.Text = group.AppName;
        GroupHintText.Text = $"{group.Hint} • {group.Items.Count} mục";

        ItemsListView.ItemsSource = _displayed;
        ApplyFilterAndSort();
    }

    private void ApplyFilterAndSort()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var filtered = _group.Items.Where(i =>
            string.IsNullOrEmpty(query) ||
            i.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            i.TargetPath.Contains(query, StringComparison.OrdinalIgnoreCase));

        IEnumerable<JunkItem> sorted = _sortColumn switch
        {
            "Category" => _sortAscending
                ? filtered.OrderBy(i => i.CategoryLabel)
                : filtered.OrderByDescending(i => i.CategoryLabel),
            "Name" => _sortAscending
                ? filtered.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            "Path" => _sortAscending
                ? filtered.OrderBy(i => i.TargetPath, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(i => i.TargetPath, StringComparer.CurrentCultureIgnoreCase),
            _ => _sortAscending
                ? filtered.OrderBy(i => i.SizeBytes)
                : filtered.OrderByDescending(i => i.SizeBytes)
        };

        _displayed.Clear();
        foreach (var item in sorted)
            _displayed.Add(item);

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var selected = _group.Items.Where(i => i.IsSelected).ToList();
        SummaryText.Text = $"Chọn {selected.Count}/{_group.Items.Count} mục • {JunkItem.FormatBytes(selected.Sum(i => i.SizeBytes))}";
        CleanGroupButton.IsEnabled = selected.Count > 0;
        _group.SyncSelectionFromChildren();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilterAndSort();

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string col }) return;
        if (_sortColumn == col)
            _sortAscending = !_sortAscending;
        else
        {
            _sortColumn = col;
            _sortAscending = col != "Size";
        }

        string Arrow(string c) => _sortColumn == c ? (_sortAscending ? " ▲" : " ▼") : string.Empty;
        SortCatHeader.Content = "Loại" + Arrow("Category");
        SortNameHeader.Content = "Tên mục rác" + Arrow("Name");
        SortSizeHeader.Content = "Dung lượng" + Arrow("Size");
        SortPathHeader.Content = "Đường dẫn / Khóa" + Arrow("Path");

        ApplyFilterAndSort();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _displayed) item.IsSelected = true;
        ItemsListView.Items.Refresh();
        UpdateSummary();
    }

    private void DeselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _displayed) item.IsSelected = false;
        ItemsListView.Items.Refresh();
        UpdateSummary();
    }

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private async void CleanGroupButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _group.Items.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) return;

        var confirm = AppDialog.Confirm(
            this,
            "Xác nhận dọn rác nhóm",
            $"Dọn {selected.Count} mục rác của nhóm '{_group.AppName}' ({JunkItem.FormatBytes(selected.Sum(i => i.SizeBytes))})?",
            AppDialogType.Warning,
            "Dọn ngay",
            "Hủy");

        if (!confirm) return;

        var res = await Task.Run(() => _cleaner.Clean(selected));
        DidCleanAny = res.CleanedCount > 0;

        if (res.CleanedItemIds.Count > 0)
        {
            for (int i = _group.Items.Count - 1; i >= 0; i--)
            {
                if (res.CleanedItemIds.Contains(_group.Items[i].Id))
                    _group.Items.RemoveAt(i);
            }
            ApplyFilterAndSort();
        }

        var msg = $"Đã dọn {res.CleanedCount} mục, bỏ qua/lỗi {res.FailedCount} mục, giải phóng {JunkItem.FormatBytes(res.FreedBytes)}.";
        if (res.Errors.Count > 0)
            msg += $"\n\nLý do:\n  - {string.Join("\n  - ", res.Errors.Take(4))}";

        if (res.FailedCount > 0 && res.CleanedCount == 0)
            AppDialog.ShowWarning(this, "Hoàn tất", msg);
        else
            AppDialog.ShowSuccess(this, "Hoàn tất", msg);

        if (_group.Items.Count == 0)
            Close();
    }

    private void CopyDetailName_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsListView.SelectedItem is JunkItem i)
            System.Windows.Clipboard.SetText(i.Name);
    }

    private void CopyDetailPath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsListView.SelectedItem is JunkItem i)
            System.Windows.Clipboard.SetText(i.TargetPath);
    }
}
