using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using KillTask.Converters;
using KillTask.Core.Models;
using KillTask.Models;
using KillTask.Services;

namespace KillTask;

public partial class GroupProcessesWindow : Window
{
    private readonly AppGroupItem _group;
    private readonly ProcessMonitorService _monitor;
    private readonly Func<string, int, ImportanceLevel, string, bool> _confirmKill;
    private readonly ObservableCollection<ProcessItem> _displayed = new();
    private string _sortColumn = "Pid";
    private bool _sortAscending = true;

    public bool DidKillAny { get; private set; }

    public GroupProcessesWindow(
        AppGroupItem group,
        ProcessMonitorService monitor,
        Func<string, int, ImportanceLevel, string, bool> confirmKill)
    {
        InitializeComponent();
        _group = group;
        _monitor = monitor;
        _confirmKill = confirmKill;

        Title = $"Danh sách tiến trình — {group.AppName}";
        AppIconImage.Source = group.Icon;
        AppNameText.Text = group.AppName;
        PathText.Text = group.ExecutablePath;
        ReasonText.Text = group.ImportanceReason;
        ImportanceBadgeText.Text = group.ImportanceBadge;

        var bgConv = new ImportanceToBackgroundConverter();
        var fgConv = new ImportanceToForegroundConverter();
        var bdConv = new ImportanceToBorderConverter();
        ImportanceBadgeBorder.Background = (System.Windows.Media.Brush)bgConv.Convert(group.Importance, typeof(System.Windows.Media.Brush), null!, System.Globalization.CultureInfo.CurrentCulture);
        ImportanceBadgeBorder.BorderBrush = (System.Windows.Media.Brush)bdConv.Convert(group.Importance, typeof(System.Windows.Media.Brush), null!, System.Globalization.CultureInfo.CurrentCulture);
        ImportanceBadgeText.Foreground = (System.Windows.Media.Brush)fgConv.Convert(group.Importance, typeof(System.Windows.Media.Brush), null!, System.Globalization.CultureInfo.CurrentCulture);

        ProcessesListView.ItemsSource = _displayed;
        ApplyFilterAndSort();
    }

    private void ApplyFilterAndSort()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var filtered = _group.Processes.Where(p =>
            string.IsNullOrEmpty(query) ||
            p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) ||
            p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            p.WindowTitle.Contains(query, StringComparison.OrdinalIgnoreCase));

        IEnumerable<ProcessItem> sorted = _sortColumn switch
        {
            "ProcessName" => _sortAscending
                ? filtered.OrderBy(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase),
            "WindowTitle" => _sortAscending
                ? filtered.OrderBy(p => p.WindowTitle, StringComparer.CurrentCultureIgnoreCase)
                : filtered.OrderByDescending(p => p.WindowTitle, StringComparer.CurrentCultureIgnoreCase),
            _ => _sortAscending
                ? filtered.OrderBy(p => p.Pid)
                : filtered.OrderByDescending(p => p.Pid)
        };

        var list = sorted.ToList();
        _displayed.Clear();
        foreach (var item in list)
            _displayed.Add(item);

        CountText.Text = $"Hiển thị {list.Count}/{_group.Processes.Count} tiến trình";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilterAndSort();

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string col })
            return;

        if (_sortColumn == col)
            _sortAscending = !_sortAscending;
        else
        {
            _sortColumn = col;
            _sortAscending = true;
        }

        string Arrow(string c) => _sortColumn == c ? (_sortAscending ? " ▲" : " ▼") : string.Empty;
        SortPidHeader.Content = "PID" + Arrow("Pid");
        SortNameHeader.Content = "Tên tiến trình" + Arrow("ProcessName");
        SortTitleHeader.Content = "Tiêu đề cửa sổ" + Arrow("WindowTitle");

        ApplyFilterAndSort();
    }

    private async void KillSingleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ProcessItem proc })
            return;

        if (!_confirmKill($"{proc.ProcessName} (PID: {proc.Pid})", 1, proc.Importance, proc.ImportanceReason))
            return;

        var (ok, err) = await Task.Run(() => _monitor.KillProcess(proc.Pid));
        if (!ok)
        {
            AppDialog.ShowError(this, "Lỗi", $"Không thể tắt PID {proc.Pid}: {err}");
            return;
        }

        DidKillAny = true;
        _group.Processes.Remove(proc);
        ApplyFilterAndSort();
    }

    private async void KillAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_group.Processes.Count == 0) return;

        if (!_confirmKill(_group.AppName, _group.Processes.Count, _group.Importance, _group.ImportanceReason))
            return;

        var pids = _group.Processes.Select(p => p.Pid).ToList();
        var (killed, failed, lastError) = await Task.Run(() => _monitor.KillGroup(pids));
        DidKillAny = killed > 0;

        if (failed > 0)
        {
            AppDialog.ShowWarning(this, "Thông báo", $"Đã tắt {killed}, thất bại {failed}: {lastError}");
        }
        else
        {
            Close();
        }
    }

    private void CopyProcName_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessesListView.SelectedItem is ProcessItem p)
            System.Windows.Clipboard.SetText(p.ProcessName);
    }

    private void CopyProcPid_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessesListView.SelectedItem is ProcessItem p)
            System.Windows.Clipboard.SetText(p.Pid.ToString());
    }
}
