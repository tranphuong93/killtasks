using System.Windows;
using KillTask.Core.Services;

namespace KillTask;

public partial class VpnConnectDialog : Window
{
    private readonly NetworkAdminService _net;
    private readonly string _vpnName;

    public VpnConnectDialog(NetworkAdminService net, string vpnName)
    {
        InitializeComponent();
        _net = net;
        _vpnName = vpnName;
        TitleText.Text = $"Kết nối VPN: {vpnName}";
        Loaded += (_, _) =>
        {
            var saved = SavedVaultService.Shared.FindByCategoryAndName(
                KillTask.Core.Models.SavedEntryCategory.Vpn, _vpnName);
            if (saved != null)
            {
                if (!string.IsNullOrWhiteSpace(saved.Username))
                    UserBox.Text = saved.Username;
                var secret = SavedVaultService.Shared.UnprotectSecret(saved);
                if (!string.IsNullOrWhiteSpace(secret))
                    PassBox.Password = secret;
            }
            UserBox.Focus();
        };
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        ConnectButton.IsEnabled = false;
        ConnectButton.Content = "Đang kết nối...";
        try
        {
            var user = UserBox.Text?.Trim();
            var pass = PassBox.Password;
            var (ok, msg) = await _net.ConnectVpnAsync(_vpnName, user, pass);
            if (!ok)
            {
                AppDialog.ShowError(this, "Kết nối VPN thất bại", msg);
                return;
            }

            if (RememberAccountCheck.IsChecked == true && !string.IsNullOrWhiteSpace(user))
            {
                var existing = SavedVaultService.Shared.FindByCategoryAndName(
                    KillTask.Core.Models.SavedEntryCategory.Vpn, _vpnName);
                SavedVaultService.Shared.SaveOrUpdate(
                    KillTask.Core.Models.SavedEntryCategory.Vpn,
                    _vpnName,
                    existing?.Target ?? _vpnName,
                    username: user,
                    plainSecret: pass);
            }

            AppDialog.ShowSuccess(this, "Đã kết nối VPN", string.IsNullOrWhiteSpace(msg) ? $"Đã kết nối tới '{_vpnName}'." : msg);
            DialogResult = true;
        }
        finally
        {
            ConnectButton.IsEnabled = true;
            ConnectButton.Content = "▶ Kết nối";
        }
    }
}
