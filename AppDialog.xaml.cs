using System.Windows;
using KillTask.Core.Services;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace KillTask;

public enum AppDialogType
{
    Info,
    Success,
    Warning,
    Danger,
    Error,
    Question
}

public partial class AppDialog : Window
{
    private static readonly TranslationService Translator = new();
    private readonly string _originalMessage;
    private string? _translatedMessage;
    private bool _showingTranslated;

    public bool Confirmed { get; private set; }

    private AppDialog(
        string title,
        string message,
        AppDialogType type,
        bool isConfirm,
        string primaryText,
        string secondaryText)
    {
        InitializeComponent();

        _originalMessage = message;
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;

        PrimaryButton.Content = primaryText;
        SecondaryButton.Content = secondaryText;
        SecondaryButton.Visibility = isConfirm ? Visibility.Visible : Visibility.Collapsed;

        ApplyTheme(type);
    }

    private void ApplyTheme(AppDialogType type)
    {
        switch (type)
        {
            case AppDialogType.Danger:
            case AppDialogType.Error:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(254, 226, 226));
                IconBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 165, 165));
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                IconGlyph.Text = type == AppDialogType.Danger ? "⛔" : "✕";
                PrimaryButton.Style = (Style)FindResource("DangerButton");
                break;

            case AppDialogType.Warning:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
                IconBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 211, 77));
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
                IconGlyph.Text = "⚠";
                break;

            case AppDialogType.Success:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
                IconBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(134, 239, 172));
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
                IconGlyph.Text = "✓";
                break;

            case AppDialogType.Question:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(219, 234, 254));
                IconBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(29, 78, 216));
                IconGlyph.Text = "?";
                break;

            default:
                IconBadge.Background = new SolidColorBrush(Color.FromRgb(219, 234, 254));
                IconBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(29, 78, 216));
                IconGlyph.Text = "ℹ";
                break;
        }
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        DialogResult = true;
    }

    private void SecondaryButton_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        DialogResult = false;
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText($"{TitleText.Text}\n\n{MessageText.Text}");
        CopyButton.Content = "✓ Đã chép";
    }

    private async void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_showingTranslated)
        {
            MessageText.Text = _originalMessage;
            TranslateButton.Content = "🌐 Dịch Tiếng Việt";
            _showingTranslated = false;
            return;
        }

        if (!string.IsNullOrEmpty(_translatedMessage))
        {
            MessageText.Text = _translatedMessage;
            TranslateButton.Content = "↺ Xem bản gốc";
            _showingTranslated = true;
            return;
        }

        TranslateButton.IsEnabled = false;
        TranslateButton.Content = "Đang dịch...";
        try
        {
            var (translated, online) = await Translator.TranslateToVietnameseAsync(_originalMessage);
            var modeTag = online ? "[Dịch trực tuyến]" : "[Dịch ngoại tuyến - Từ điển hệ thống]";
            _translatedMessage = $"{modeTag}\n{translated}";
            MessageText.Text = _translatedMessage;
            TranslateButton.Content = "↺ Xem bản gốc";
            _showingTranslated = true;
        }
        finally
        {
            TranslateButton.IsEnabled = true;
        }
    }

    public static void ShowInfo(Window? owner, string title, string message)
        => ShowModal(owner, title, message, AppDialogType.Info, false, "Đóng", string.Empty);

    public static void ShowSuccess(Window? owner, string title, string message)
        => ShowModal(owner, title, message, AppDialogType.Success, false, "Đóng", string.Empty);

    public static void ShowWarning(Window? owner, string title, string message)
        => ShowModal(owner, title, message, AppDialogType.Warning, false, "Đóng", string.Empty);

    public static void ShowError(Window? owner, string title, string message)
        => ShowModal(owner, title, message, AppDialogType.Error, false, "Đóng", string.Empty);

    public static bool Confirm(
        Window? owner,
        string title,
        string message,
        AppDialogType type = AppDialogType.Question,
        string yesText = "Xác nhận",
        string noText = "Hủy")
        => ShowModal(owner, title, message, type, true, yesText, noText);

    private static bool ShowModal(
        Window? owner,
        string title,
        string message,
        AppDialogType type,
        bool isConfirm,
        string primaryText,
        string secondaryText)
    {
        var dlg = new AppDialog(title, message, type, isConfirm, primaryText, secondaryText);
        if (owner != null && owner.IsVisible)
            dlg.Owner = owner;
        else
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        dlg.ShowDialog();
        return dlg.Confirmed;
    }
}
