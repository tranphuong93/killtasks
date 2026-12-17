using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KillTask.Core.Services;

namespace KillTask;

public partial class ErrorLookupWindow : Window
{
    private readonly ErrorLookupService _lookup = new();
    private readonly TranslationService _translator = new();
    private readonly ObservableCollection<ErrorLookupResult> _results = new();
    private bool _isBusy;

    public ErrorLookupWindow(string? initialQuery = null)
    {
        InitializeComponent();
        ResultsListView.ItemsSource = _results;

        if (!string.IsNullOrWhiteSpace(initialQuery))
        {
            QueryTextBox.Text = initialQuery;
            Loaded += async (_, _) => await RunSearchAsync();
        }
        else
        {
            Loaded += (_, _) => QueryTextBox.Focus();
        }
    }

    private async Task RunSearchAsync()
    {
        if (_isBusy) return;
        var query = QueryTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
        {
            AppDialog.ShowInfo(this, "Thiếu từ khóa", "Vui lòng nhập mã lỗi, tên DLL hoặc nội dung lỗi cần tra cứu.");
            return;
        }

        _isBusy = true;
        SearchButton.IsEnabled = false;
        StatusText.Text = AutoTranslateCheckBox.IsChecked == true
            ? $"Đang tra cứu '{query}' và dịch kết quả sang Tiếng Việt..."
            : $"Đang tra cứu '{query}'...";

        try
        {
            var resp = await _lookup.SearchAsync(query, AutoTranslateCheckBox.IsChecked == true);
            _results.Clear();
            foreach (var r in resp.Results)
                _results.Add(r);

            StatusText.Text = resp.Results.Count == 0
                ? $"Không tìm thấy kết quả phù hợp cho '{query}'."
                : $"Tìm thấy {resp.Results.Count} kết quả cho '{query}'.";

            if (!string.IsNullOrWhiteSpace(resp.NetworkWarning))
                StatusText.Text += $" ({resp.NetworkWarning})";
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(this, "Lỗi tra cứu", $"Không thể tra cứu: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            SearchButton.IsEnabled = true;
        }
    }

    private void QueryTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        QueryPlaceholder.Visibility = string.IsNullOrEmpty(QueryTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void QueryTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await RunSearchAsync();
        }
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private async void QuickChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Content is string text)
        {
            QueryTextBox.Text = text;
            await RunSearchAsync();
        }
    }

    private void OpenUrlButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ErrorLookupResult item } ||
            string.IsNullOrWhiteSpace(item.Url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(this, "Lỗi", $"Không thể mở trình duyệt: {ex.Message}");
        }
    }

    private void CopyItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ErrorLookupResult item })
            return;

        var text = $"[{item.Source}] {item.TranslatedTitle}\nGốc: {item.OriginalTitle}\nMô tả: {item.TranslatedDescription}\nLink: {item.Url}";
        System.Windows.Clipboard.SetText(text);
        AppDialog.ShowSuccess(this, "Đã sao chép", "Đã sao chép nội dung tra cứu vào Clipboard.");
    }

    private async void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        var input = TranslateInputBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            AppDialog.ShowInfo(this, "Thiếu nội dung", "Vui lòng dán đoạn văn bản hoặc thông báo lỗi tiếng Anh cần dịch.");
            return;
        }

        TranslateButton.IsEnabled = false;
        try
        {
            var (translated, online) = await _translator.TranslateToVietnameseAsync(input);
            var note = online ? "(Đã dịch trực tuyến)" : "(Dịch bằng từ điển ngoại tuyến)";
            AppDialog.ShowInfo(this, $"Kết quả dịch {note}", $"Văn bản gốc:\n{input}\n\nBản dịch Tiếng Việt:\n{translated}");
        }
        finally
        {
            TranslateButton.IsEnabled = true;
        }
    }
}
