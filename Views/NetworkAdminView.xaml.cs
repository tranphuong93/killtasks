using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask.Views;

public partial class NetworkAdminView : System.Windows.Controls.UserControl
{
    private readonly NetworkAdminService _net = new();
    private readonly CoreProcessMonitorService _procMonitor = new();

    private readonly ObservableCollection<PortConnectionItem> _displayedPorts = new();
    private List<PortConnectionItem> _allPorts = new();
    private string _portSortCol = "LocalPort";
    private bool _portSortAsc = true;

    private readonly ObservableCollection<FirewallRuleItem> _displayedFw = new();
    private List<FirewallRuleItem> _allFw = new();

    private readonly ObservableCollection<NetworkAdapterItem> _adapters = new();
    private readonly ObservableCollection<VpnProfileItem> _vpnProfiles = new();
    private readonly ObservableCollection<PingStepResult> _pingResults = new();
    private CancellationTokenSource? _pingCts;
    private bool _initialized;

    public NetworkAdminView()
    {
        InitializeComponent();
        PortsListView.ItemsSource = _displayedPorts;
        FirewallListView.ItemsSource = _displayedFw;
        AdaptersListView.ItemsSource = _adapters;
        VpnProfilesListView.ItemsSource = _vpnProfiles;
        PingListView.ItemsSource = _pingResults;
    }

    public async Task InitializeIfNeededAsync()
    {
        if (_initialized) return;
        _initialized = true;

        var savedPing = SavedVaultService.Shared.FindByCategoryAndName(SavedEntryCategory.NetworkTarget, "PingHost");
        if (savedPing != null && !string.IsNullOrWhiteSpace(savedPing.Target))
            PingHostBox.Text = savedPing.Target;

        var savedDns = SavedVaultService.Shared.FindByCategoryAndName(SavedEntryCategory.NetworkTarget, "DnsDomain");
        if (savedDns != null && !string.IsNullOrWhiteSpace(savedDns.Target))
            DnsDomainBox.Text = savedDns.Target;

        var savedPort = SavedVaultService.Shared.FindByCategoryAndName(SavedEntryCategory.NetworkTarget, "TestPort");
        if (savedPort != null && savedPort.Target.Contains(':'))
        {
            var idx = savedPort.Target.LastIndexOf(':');
            TestPortHostBox.Text = savedPort.Target[..idx];
            TestPortNumBox.Text = savedPort.Target[(idx + 1)..];
        }

        RefreshPorts();
        RefreshAdapters();
        await RefreshVpnSummaryAsync();
        await RefreshFirewallAsync();
    }

    public void StopBackgroundTasks() => _pingCts?.Cancel();

    private Window? OwnerWindow => Window.GetWindow(this);

    private void RefreshPorts()
    {
        _allPorts = _net.GetActivePorts();
        ApplyPortFilterAndSort();
    }

    private void ApplyPortFilterAndSort()
    {
        var query = PortSearchBox.Text?.Trim() ?? string.Empty;
        PortSearchPlaceholder.Visibility = string.IsNullOrEmpty(PortSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        var filtered = _allPorts.Where(p =>
        {
            if (PortFilterListen.IsChecked == true && p.State != "LISTEN") return false;
            if (PortFilterEst.IsChecked == true && p.State != "ESTABLISHED") return false;
            if (!string.IsNullOrEmpty(query))
            {
                return p.LocalPort.ToString().Contains(query) ||
                       p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       p.Pid.ToString().Contains(query) ||
                       p.RemoteAddress.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        IEnumerable<PortConnectionItem> sorted = _portSortCol switch
        {
            "Protocol" => _portSortAsc ? filtered.OrderBy(x => x.Protocol) : filtered.OrderByDescending(x => x.Protocol),
            "LocalAddress" => _portSortAsc ? filtered.OrderBy(x => x.LocalAddress) : filtered.OrderByDescending(x => x.LocalAddress),
            "RemoteAddress" => _portSortAsc ? filtered.OrderBy(x => x.RemoteAddress) : filtered.OrderByDescending(x => x.RemoteAddress),
            "State" => _portSortAsc ? filtered.OrderBy(x => x.State) : filtered.OrderByDescending(x => x.State),
            "Pid" => _portSortAsc ? filtered.OrderBy(x => x.Pid) : filtered.OrderByDescending(x => x.Pid),
            "ProcessName" => _portSortAsc ? filtered.OrderBy(x => x.ProcessName) : filtered.OrderByDescending(x => x.ProcessName),
            _ => _portSortAsc ? filtered.OrderBy(x => x.LocalPort) : filtered.OrderByDescending(x => x.LocalPort)
        };

        var list = sorted.ToList();
        _displayedPorts.Clear();
        foreach (var item in list) _displayedPorts.Add(item);

        PortSummaryText.Text = $"{list.Count}/{_allPorts.Count} kết nối ({_allPorts.Count(p => p.State == "LISTEN")} LISTEN)";
    }

    private void RefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshPorts();
    private void PortSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyPortFilterAndSort();
    private void PortFilter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) ApplyPortFilterAndSort(); }

    private void PortSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string col }) return;
        if (_portSortCol == col) _portSortAsc = !_portSortAsc;
        else { _portSortCol = col; _portSortAsc = true; }
        ApplyPortFilterAndSort();
    }

    private async void KillPortProcess_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: PortConnectionItem item }) return;
        if (item.Pid <= 4)
        {
            AppDialog.ShowWarning(OwnerWindow, "Không thể tắt", "Đây là tiến trình nhân hệ thống Windows (PID <= 4).");
            return;
        }

        var type = item.Importance == ImportanceLevel.MustNotKill ? AppDialogType.Danger
            : item.Importance == ImportanceLevel.ShouldNotKill ? AppDialogType.Warning
            : AppDialogType.Question;

        if (!AppDialog.Confirm(OwnerWindow, "Tắt tiến trình giữ Port",
            $"Bạn muốn tắt {item.ProcessName} (PID {item.Pid}) đang giữ cổng {item.Protocol} {item.LocalPort}?", type, "Tắt PID", "Hủy"))
            return;

        var (ok, err) = await Task.Run(() => _procMonitor.KillProcess(item.Pid));
        if (!ok) AppDialog.ShowError(OwnerWindow, "Không thể tắt", $"Lỗi: {err}");
        else RefreshPorts();
    }

    private async Task RefreshFirewallAsync()
    {
        FirewallStatusText.Text = await _net.GetFirewallProfilesSummaryAsync();
        _allFw = await _net.GetFirewallRulesAsync();
        ApplyFwFilter();
    }

    private void ApplyFwFilter()
    {
        var query = FwSearchBox.Text?.Trim() ?? string.Empty;
        FwSearchPlaceholder.Visibility = string.IsNullOrEmpty(FwSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        var filtered = _allFw.Where(r =>
        {
            if (FwFilterBlock.IsChecked == true && !r.Action.Contains("Block")) return false;
            if (FwFilterEnabled.IsChecked == true && r.Enabled != "Đang bật") return false;
            if (!string.IsNullOrEmpty(query))
            {
                return r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       r.LocalPort.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       r.Program.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        _displayedFw.Clear();
        foreach (var r in filtered) _displayedFw.Add(r);
    }

    private async void RefreshFirewall_Click(object sender, RoutedEventArgs e) => await RefreshFirewallAsync();
    private void FwSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFwFilter();
    private void FwFilter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) ApplyFwFilter(); }

    private async void FwQuickAllow_Click(object sender, RoutedEventArgs e) => await CreateQuickFwRuleAsync(true);
    private async void FwQuickBlock_Click(object sender, RoutedEventArgs e) => await CreateQuickFwRuleAsync(false);

    private async Task CreateQuickFwRuleAsync(bool allow)
    {
        if (!int.TryParse(FwPortBox.Text?.Trim(), out int port) || port < 1 || port > 65535)
        {
            AppDialog.ShowWarning(OwnerWindow, "Sai số Port", "Vui lòng nhập số Port hợp lệ (1 - 65535).");
            return;
        }

        string proto = (FwProtoBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "TCP";
        bool inbound = FwDirBox.SelectedIndex == 0;
        string actionLabel = allow ? "Allow" : "Block";
        string ruleName = $"KillTask_{actionLabel}_{proto}_{port}";

        var (ok, msg, needsAdmin) = await _net.AddQuickPortRuleAsync(ruleName, port, proto, allow, inbound);
        if (ok)
        {
            SavedVaultService.Shared.SaveOrUpdate(
                SavedEntryCategory.FirewallRule,
                ruleName,
                $"{proto} {port} ({(inbound ? "Inbound" : "Outbound")} - {actionLabel})");
            AppDialog.ShowSuccess(OwnerWindow, "Thành công", $"Đã tạo Rule '{ruleName}' cho cổng {proto} {port}.");
            await RefreshFirewallAsync();
        }
        else
        {
            AppDialog.ShowError(OwnerWindow, needsAdmin ? "Cần quyền Administrator" : "Lỗi tạo Rule",
                needsAdmin ? "Thao tác thay đổi Windows Firewall yêu cầu chạy KillTask với quyền Administrator." : msg);
        }
    }

    private async void ToggleFirewallRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: FirewallRuleItem rule }) return;
        bool targetEnable = rule.Enabled != "Đang bật";
        var (ok, msg, needsAdmin) = await _net.SetFirewallRuleEnabledAsync(rule.Name, targetEnable);
        if (ok)
        {
            AppDialog.ShowSuccess(OwnerWindow, "Đã cập nhật", $"Rule '{rule.Name}' đã {(targetEnable ? "BẬT" : "TẮT")}.");
            await RefreshFirewallAsync();
        }
        else
        {
            AppDialog.ShowError(OwnerWindow, needsAdmin ? "Cần quyền Administrator" : "Không thể sửa Rule",
                needsAdmin ? "Cần chạy KillTask với quyền Administrator để bật/tắt Firewall Rule." : msg);
        }
    }

    private void OpenFirewallMsc_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("wf.msc") { UseShellExecute = true }); }
        catch (Exception ex) { AppDialog.ShowError(OwnerWindow, "Lỗi", ex.Message); }
    }

    private void RefreshAdapters()
    {
        _adapters.Clear();
        foreach (var a in _net.GetNetworkAdapters()) _adapters.Add(a);
    }

    private async Task RefreshVpnSummaryAsync()
    {
        VpnSummaryText.Text = await _net.GetRasVpnAndRunningVpnSummaryAsync();
        var profiles = await _net.GetVpnProfilesAsync();
        _vpnProfiles.Clear();
        foreach (var p in profiles) _vpnProfiles.Add(p);
    }

    private async void CreateVpn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new VpnProfileDialog(_net) { Owner = OwnerWindow };
        if (dlg.ShowDialog() == true)
        {
            await RefreshVpnSummaryAsync();
            RefreshAdapters();
        }
    }

    private async void ConnectVpn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: VpnProfileItem vpn }) return;
        var dlg = new VpnConnectDialog(_net, vpn.Name) { Owner = OwnerWindow };
        if (dlg.ShowDialog() == true)
        {
            await RefreshVpnSummaryAsync();
            RefreshAdapters();
        }
    }

    private async void DisconnectVpn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: VpnProfileItem vpn }) return;
        var (ok, msg) = await _net.DisconnectVpnAsync(vpn.Name);
        if (ok) AppDialog.ShowSuccess(OwnerWindow, "Đã ngắt VPN", string.IsNullOrWhiteSpace(msg) ? $"Đã ngắt '{vpn.Name}'." : msg);
        else AppDialog.ShowWarning(OwnerWindow, "Thông báo", msg);
        await RefreshVpnSummaryAsync();
        RefreshAdapters();
    }

    private async void DeleteVpn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: VpnProfileItem vpn }) return;
        if (!AppDialog.Confirm(OwnerWindow, "Xóa cấu hình VPN", $"Bạn có chắc muốn xóa cấu hình VPN '{vpn.Name}'?", AppDialogType.Warning, "Xóa", "Hủy"))
            return;

        var (ok, msg) = await _net.DeleteVpnProfileAsync(vpn.Name);
        if (ok) AppDialog.ShowSuccess(OwnerWindow, "Đã xóa", msg);
        else AppDialog.ShowError(OwnerWindow, "Lỗi", msg);
        await RefreshVpnSummaryAsync();
    }

    private void OpenVpnSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:network-vpn") { UseShellExecute = true }); }
        catch (Exception ex) { AppDialog.ShowError(OwnerWindow, "Lỗi", ex.Message); }
    }

    private async void RefreshAdapters_Click(object sender, RoutedEventArgs e)
    {
        RefreshAdapters();
        await RefreshVpnSummaryAsync();
    }

    private async void FlushDns_Click(object sender, RoutedEventArgs e)
    {
        var (ok, output) = await _net.RunQuickNetworkUtilityAsync("ipconfig.exe", "/flushdns");
        if (ok) AppDialog.ShowSuccess(OwnerWindow, "Xóa DNS Cache", output);
        else AppDialog.ShowWarning(OwnerWindow, "Thông báo", output);
    }

    private async void RenewIp_Click(object sender, RoutedEventArgs e)
    {
        BottomStatusText.Text = "Đang cấp lại IP (ipconfig /renew)...";
        var (_, output) = await _net.RunQuickNetworkUtilityAsync("ipconfig.exe", "/renew");
        RefreshAdapters();
        BottomStatusText.Text = "Đã hoàn tất ipconfig /renew.";
        AppDialog.ShowInfo(OwnerWindow, "Kết quả cấp lại IP", string.IsNullOrWhiteSpace(output) ? "Đã gửi yêu cầu DHCP renew." : output);
    }

    private void OpenNcpa_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ncpa.cpl") { UseShellExecute = true }); }
        catch (Exception ex) { AppDialog.ShowError(OwnerWindow, "Lỗi", ex.Message); }
    }

    private async void CheckPublicIp_Click(object sender, RoutedEventArgs e)
    {
        CheckPublicIpButton.IsEnabled = false;
        PublicIpText.Text = "Đang kiểm tra IP Public...";
        try
        {
            var info = await _net.GetPublicIpInfoAsync();
            PublicIpText.Text = info.Success
                ? $"IP Public: {info.Ip}\nVị trí: {info.City}, {info.Country}\nNhà mạng / Tổ chức (ISP): {info.Isp}"
                : $"Không thể lấy IP Public: {info.Error}";
        }
        finally { CheckPublicIpButton.IsEnabled = true; }
    }

    private async void LookupDns_Click(object sender, RoutedEventArgs e)
    {
        var domain = DnsDomainBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(domain)) return;

        SavedVaultService.Shared.SaveOrUpdate(SavedEntryCategory.NetworkTarget, "DnsDomain", domain);
        var (ok, addrs, ms, err) = await _net.LookupDnsAsync(domain);
        DnsResultText.Text = ok
            ? $"Tên miền: {domain} ({ms} ms)\nĐịa chỉ IP:\n  • {string.Join("\n  • ", addrs)}"
            : $"Không phân giải được '{domain}': {err}";
    }

    private void PingPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Content is string host)
            PingHostBox.Text = host;
    }

    private async void PingStart_Click(object sender, RoutedEventArgs e)
    {
        var host = PingHostBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(host)) return;

        SavedVaultService.Shared.SaveOrUpdate(SavedEntryCategory.NetworkTarget, "PingHost", host);
        _pingCts?.Cancel();
        _pingCts = new CancellationTokenSource();
        var ct = _pingCts.Token;

        _pingResults.Clear();
        PingStartButton.IsEnabled = false;
        PingStopButton.IsEnabled = true;

        int sent = 0, received = 0;
        long minMs = long.MaxValue, maxMs = 0, sumMs = 0;

        try
        {
            while (!ct.IsCancellationRequested && sent < 100)
            {
                sent++;
                var step = await _net.PingOnceAsync(host, sent);
                _pingResults.Insert(0, step);

                if (step.Success)
                {
                    received++;
                    if (step.RoundtripMs < minMs) minMs = step.RoundtripMs;
                    if (step.RoundtripMs > maxMs) maxMs = step.RoundtripMs;
                    sumMs += step.RoundtripMs;
                }

                double loss = (sent - received) * 100.0 / sent;
                string rttInfo = received > 0
                    ? $"Min={minMs}ms | Avg={sumMs / received}ms | Max={maxMs}ms"
                    : "Chưa có phản hồi";
                PingStatsText.Text = $"Gửi: {sent} | Nhận: {received} | Mất gói: {loss:0.#}% | {rttInfo}";

                await Task.Delay(1000, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            PingStartButton.IsEnabled = true;
            PingStopButton.IsEnabled = false;
        }
    }

    private void PingStop_Click(object sender, RoutedEventArgs e) => _pingCts?.Cancel();

    private async void TestPort_Click(object sender, RoutedEventArgs e)
    {
        var host = TestPortHostBox.Text?.Trim() ?? string.Empty;
        if (!int.TryParse(TestPortNumBox.Text?.Trim(), out int port) || port < 1 || port > 65535)
        {
            AppDialog.ShowWarning(OwnerWindow, "Sai số Port", "Vui lòng nhập Port hợp lệ (1 - 65535).");
            return;
        }

        TestPortButton.IsEnabled = false;
        TestPortResultText.Text = $"Đang kiểm tra {host}:{port}...";
        SavedVaultService.Shared.SaveOrUpdate(SavedEntryCategory.NetworkTarget, "TestPort", $"{host}:{port}");
        try
        {
            var (_, _, msg) = await _net.TestTcpPortAsync(host, port);
            TestPortResultText.Text = msg;
        }
        finally { TestPortButton.IsEnabled = true; }
    }

    private void TabHelp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tabKey })
            return;

        var (title, guide) = tabKey switch
        {
            "Ports" => (
                "Hướng dẫn: Quản lý Port & Kết nối",
                "• Mục đích: Xem ứng dụng nào đang mở cổng lắng nghe (LISTEN) hoặc đang kết nối ra ngoài (ESTABLISHED).\n\n" +
                "• Cách dùng:\n" +
                "  1) Gõ số Port (vd: 8080, 443) hoặc tên app vào ô tìm kiếm.\n" +
                "  2) Bấm vào tiêu đề cột để sắp xếp theo Port, PID hoặc Trạng thái.\n" +
                "  3) Nếu bị lỗi 'Port đã có người dùng', chọn dòng đang LISTEN cổng đó và bấm '✕ Tắt PID' để giải phóng."),
            "Firewall" => (
                "Hướng dẫn: Quản lý Tường lửa (Windows Firewall)",
                "• Mục đích: Kiểm tra trạng thái tường lửa, tạo nhanh rule Mở/Chặn cổng và bật/tắt rule hiện có.\n\n" +
                "• Cách dùng:\n" +
                "  1) Nhập số Port (vd: 8080), chọn TCP/UDP và hướng (Inbound/Outbound), rồi bấm 'Mở Port' hoặc 'Chặn Port'.\n" +
                "  2) Dùng ô tìm kiếm để lọc nhanh rule theo tên hoặc số port, bấm 'Bật / Tắt' để đổi trạng thái.\n" +
                "  • Lưu ý: Thay đổi Firewall cần chạy KillTask với quyền Administrator."),
            "Vpn" => (
                "Hướng dẫn: Quản lý Mạng & VPN",
                "• Mục đích: Xem toàn bộ card mạng vật lý (Wi-Fi/Ethernet) và giao diện VPN đang hoạt động.\n\n" +
                "• Các công cụ nhanh:\n" +
                "  - 'Xóa DNS Cache': Sửa lỗi không vào được web vừa đổi IP hoặc lỗi phân giải tên miền.\n" +
                "  - 'Cấp lại IP (renew)': Xin cấp lại địa chỉ IP mới từ Router/DHCP khi mạng bị chấm than vàng.\n" +
                "  - 'Mở Network Connections': Mở nhanh ncpa.cpl để bật/tắt hoặc đặt IP tĩnh."),
            "IpDns" => (
                "Hướng dẫn: Kiểm tra IP Public & DNS",
                "• Mục đích: Kiểm tra địa chỉ IP thật đi ra Internet (IP Public) và kiểm tra tên miền trỏ về IP nào.\n\n" +
                "• Cách dùng:\n" +
                "  1) Bấm 'Kiểm tra IP Public' để xem IP, thành phố và nhà mạng (ISP) — rất hữu ích để kiểm tra VPN đã đổi IP chưa.\n" +
                "  2) Nhập tên miền (vd: google.com) và bấm 'Tra cứu DNS' để xem các địa chỉ IP phân giải."),
            "Ping" => (
                "Hướng dẫn: Ping & Kiểm tra mở cổng (Test Port)",
                "• Ping liên tục: Nhập IP/tên miền rồi bấm 'Bắt đầu Ping' để theo dõi độ trễ (ms) và tỷ lệ mất gói (%).\n" +
                "  - Độ trễ < 50ms: Mạng ổn định.\n" +
                "  - Mất gói > 0%: Mạng chập chờn hoặc bị chặn ICMP.\n\n" +
                "• Kiểm tra cổng TCP: Nhập Host + Port (vd: google.com : 443) để biết cổng đó đang MỞ hay bị Firewall chặn."),
            _ => ("Hướng dẫn", "Chọn một tab để xem hướng dẫn.")
        };

        AppDialog.ShowInfo(OwnerWindow, title, guide);
    }

    private void CopyPortAddr_Click(object sender, RoutedEventArgs e)
    {
        if (PortsListView.SelectedItem is PortConnectionItem p) CopyNet($"{p.LocalAddress}:{p.LocalPort}");
    }

    private void CopyPortApp_Click(object sender, RoutedEventArgs e)
    {
        if (PortsListView.SelectedItem is PortConnectionItem p) CopyNet(p.ProcessName);
    }

    private void CopyPortAll_Click(object sender, RoutedEventArgs e)
    {
        if (PortsListView.SelectedItem is PortConnectionItem p)
            CopyNet($"{p.Protocol} {p.LocalAddress}:{p.LocalPort} -> {p.RemoteAddress} | {p.State} | PID {p.Pid} | {p.ProcessName}");
    }

    private void CopyFwName_Click(object sender, RoutedEventArgs e)
    {
        if (FirewallListView.SelectedItem is FirewallRuleItem r) CopyNet(r.Name);
    }

    private void CopyFwAll_Click(object sender, RoutedEventArgs e)
    {
        if (FirewallListView.SelectedItem is FirewallRuleItem r)
            CopyNet($"{r.Name} | {r.Direction} | {r.Action} | Port: {r.LocalPort} | {r.Enabled}");
    }

    private void CopyAdapterIp_Click(object sender, RoutedEventArgs e)
    {
        if (AdaptersListView.SelectedItem is NetworkAdapterItem a) CopyNet(a.IpAddresses);
    }

    private void CopyAdapterAll_Click(object sender, RoutedEventArgs e)
    {
        if (AdaptersListView.SelectedItem is NetworkAdapterItem a)
            CopyNet($"{a.Name} ({a.InterfaceType}) | {a.Status} | IP: {a.IpAddresses} | GW: {a.Gateway} | DNS: {a.DnsServers}");
    }

    private void CopyPing_Click(object sender, RoutedEventArgs e)
    {
        if (PingListView.SelectedItem is PingStepResult s)
            CopyNet($"#{s.Sequence} {s.Host} -> {s.ReplyAddress}: {s.RoundtripMs} ms (TTL={s.Ttl}) [{s.Status}]");
    }

    private void CopyNet(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        System.Windows.Clipboard.SetText(text);
        BottomStatusText.Text = $"Đã sao chép: {(text.Length > 80 ? text[..80] + "..." : text)}";
    }
}
