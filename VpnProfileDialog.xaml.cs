using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Services;

namespace KillTask;

public partial class VpnProfileDialog : Window
{
    private readonly NetworkAdminService _net;

    public VpnProfileDialog(NetworkAdminService net)
    {
        InitializeComponent();
        _net = net;
        Loaded += (_, _) => NameBox.Focus();
    }

    private async void CreateButton_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;
        var server = ServerBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(server))
        {
            AppDialog.ShowWarning(this, "Thiếu thông tin", "Vui lòng nhập đầy đủ Tên kết nối và Địa chỉ máy chủ VPN.");
            return;
        }

        var tunnel = (TunnelBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Automatic";
        var psk = PskBox.Text?.Trim();
        bool split = SplitTunnelCheck.IsChecked == true;

        var (ok, msg) = await _net.CreateVpnProfileAsync(name, server, tunnel, psk, split);
        if (!ok)
        {
            AppDialog.ShowError(this, "Không thể tạo VPN", msg);
            return;
        }

        if (RememberConfigCheck.IsChecked == true)
        {
            SavedVaultService.Shared.SaveOrUpdate(
                KillTask.Core.Models.SavedEntryCategory.Vpn,
                name,
                server,
                username: string.Empty,
                plainSecret: psk,
                extraJson: $"Tunnel={tunnel};Split={split}");
        }

        AppDialog.ShowSuccess(this, "Thành công", msg);
        DialogResult = true;
    }
}
