using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask.Views;

public sealed class SavedVaultRowViewModel : INotifyPropertyChanged
{
    private bool _secretVisible;

    public SavedVaultEntry Entry { get; }
    public string Id => Entry.Id;
    public string CategoryLabel => Entry.CategoryLabel;
    public string Name => Entry.Name;
    public string Target => Entry.Target;
    public string Username => string.IsNullOrWhiteSpace(Entry.Username) ? "-" : Entry.Username;
    public string ExtraJson => Entry.ExtraJson;
    public bool HasSecret => !string.IsNullOrWhiteSpace(Entry.EncryptedSecret);

    public string DisplaySecret => !HasSecret
        ? "-"
        : (_secretVisible ? SavedVaultService.Shared.UnprotectSecret(Entry) : "••••••••");

    public SavedVaultRowViewModel(SavedVaultEntry entry) => Entry = entry;

    public void ToggleSecret()
    {
        _secretVisible = !_secretVisible;
        OnPropertyChanged(nameof(DisplaySecret));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public partial class SavedVaultView : System.Windows.Controls.UserControl
{
    private readonly ObservableCollection<SavedVaultRowViewModel> _displayed = new();
    private string _sortCol = "UpdatedAt";
    private bool _sortAsc = false;

    public SavedVaultView()
    {
        InitializeComponent();
        VaultListView.ItemsSource = _displayed;
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    public void RefreshList()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        SavedEntryCategory? cat = null;
        if (FilterVpn.IsChecked == true) cat = SavedEntryCategory.Vpn;
        else if (FilterRun.IsChecked == true) cat = SavedEntryCategory.RunCommand;
        else if (FilterFirewall.IsChecked == true) cat = SavedEntryCategory.FirewallRule;
        else if (FilterNet.IsChecked == true) cat = SavedEntryCategory.NetworkTarget;

        var raw = SavedVaultService.Shared.Search(query, cat);

        IEnumerable<SavedVaultEntry> sorted = _sortCol switch
        {
            "Category" => _sortAsc ? raw.OrderBy(e => e.CategoryLabel) : raw.OrderByDescending(e => e.CategoryLabel),
            "Name" => _sortAsc ? raw.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase) : raw.OrderByDescending(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
            "Target" => _sortAsc ? raw.OrderBy(e => e.Target, StringComparer.CurrentCultureIgnoreCase) : raw.OrderByDescending(e => e.Target, StringComparer.CurrentCultureIgnoreCase),
            "Username" => _sortAsc ? raw.OrderBy(e => e.Username, StringComparer.CurrentCultureIgnoreCase) : raw.OrderByDescending(e => e.Username, StringComparer.CurrentCultureIgnoreCase),
            _ => raw
        };

        _displayed.Clear();
        foreach (var e in sorted)
            _displayed.Add(new SavedVaultRowViewModel(e));

        SummaryText.Text = $"Hiển thị {_displayed.Count} cấu hình / tài khoản đã lưu";
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshList();
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) RefreshList(); }
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) RefreshList(); }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string col }) return;
        if (_sortCol == col) _sortAsc = !_sortAsc;
        else { _sortCol = col; _sortAsc = true; }
        RefreshList();
    }

    private void ToggleSecret_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: SavedVaultRowViewModel row })
            row.ToggleSecret();
    }

    private void CopyRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: SavedVaultRowViewModel row }) return;
        var secret = row.HasSecret ? SavedVaultService.Shared.UnprotectSecret(row.Entry) : string.Empty;
        var text = string.IsNullOrEmpty(secret)
            ? $"{row.Name} | {row.Target} | Tài khoản: {row.Username}"
            : $"{row.Name} | {row.Target} | Tài khoản: {row.Username} | Mật khẩu: {secret}";
        System.Windows.Clipboard.SetText(text);
        StatusText.Text = $"Đã sao chép thông tin '{row.Name}'.";
    }

    private void DeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: SavedVaultRowViewModel row }) return;
        if (!AppDialog.Confirm(OwnerWindow, "Xóa ghi nhớ", $"Bạn có chắc muốn xóa ghi nhớ '{row.Name}' ({row.CategoryLabel})?", AppDialogType.Warning, "Xóa", "Hủy"))
            return;

        SavedVaultService.Shared.DeleteById(row.Id);
        RefreshList();
        StatusText.Text = $"Đã xóa ghi nhớ '{row.Name}'.";
    }

    private void DeleteFiltered_Click(object sender, RoutedEventArgs e)
    {
        if (_displayed.Count == 0) return;
        if (!AppDialog.Confirm(OwnerWindow, "Xóa hàng loạt", $"Xóa toàn bộ {_displayed.Count} mục đang hiển thị khỏi Kho ghi nhớ?", AppDialogType.Danger, "Xóa tất cả", "Hủy"))
            return;

        var ids = _displayed.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        SavedVaultService.Shared.DeleteWhere(entry => ids.Contains(entry.Id));
        RefreshList();
        StatusText.Text = $"Đã xóa {ids.Count} mục ghi nhớ.";
    }

    private void CopyName_Click(object sender, RoutedEventArgs e)
    {
        if (VaultListView.SelectedItem is SavedVaultRowViewModel r) CopyText(r.Name);
    }

    private void CopyTarget_Click(object sender, RoutedEventArgs e)
    {
        if (VaultListView.SelectedItem is SavedVaultRowViewModel r) CopyText(r.Target);
    }

    private void CopyUsername_Click(object sender, RoutedEventArgs e)
    {
        if (VaultListView.SelectedItem is SavedVaultRowViewModel r) CopyText(r.Entry.Username);
    }

    private void CopySecret_Click(object sender, RoutedEventArgs e)
    {
        if (VaultListView.SelectedItem is SavedVaultRowViewModel r && r.HasSecret)
            CopyText(SavedVaultService.Shared.UnprotectSecret(r.Entry));
    }

    private void CopyText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        System.Windows.Clipboard.SetText(text);
        StatusText.Text = "Đã sao chép vào Clipboard.";
    }
}
