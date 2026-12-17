using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using KillTask.Core.Models;
using Microsoft.Win32;

namespace KillTask.Core.Services;

public sealed class SystemDiagnosticsService
{
    private const int AF_INET = 2;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int dwOutBufLen,
        bool sort,
        int ipVersion,
        int tblClass,
        uint reserved = 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint state;
        public uint localAddr;
        public uint localPort;
        public uint remoteAddr;
        public uint remotePort;
        public int owningPid;
    }

    public async Task<DiagnosticsReport> ScanAllAsync(CancellationToken ct = default)
    {
        var issues = new List<DiagnosticIssue>();

        var t1 = Task.Run(() => ScanRunningProcessHealth(ct), ct);
        var t2 = Task.Run(() => ScanSoftwareConflicts(ct), ct);
        var t3 = Task.Run(() => ScanPortConflicts(ct), ct);
        var t4 = Task.Run(() => ScanEventLogs(ct), ct);
        var t5 = Task.Run(() => ScanDevicesAndServices(ct), ct);
        var t6 = Task.Run(() => ScanPathAndStartupConflicts(ct), ct);

        var results = await Task.WhenAll(t1, t2, t3, t4, t5, t6);
        foreach (var list in results)
            issues.AddRange(list);

        var sorted = issues
            .OrderByDescending(i => i.Severity)
            .ThenBy(i => i.Category)
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new DiagnosticsReport
        {
            ScannedAt = DateTime.Now,
            Issues = sorted
        };
    }

    private static List<DiagnosticIssue> ScanRunningProcessHealth(CancellationToken ct)
    {
        var issues = new List<DiagnosticIssue>();
        var processes = Process.GetProcesses();

        foreach (var proc in processes)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (proc.Id is 0 or 4) continue;

                bool hasWindow = false;
                bool responding = true;
                string title = string.Empty;
                try
                {
                    hasWindow = proc.MainWindowHandle != IntPtr.Zero;
                    if (hasWindow)
                    {
                        responding = proc.Responding;
                        title = proc.MainWindowTitle ?? string.Empty;
                    }
                }
                catch { }

                int handles = 0;
                int threads = 0;
                long memMb = 0;
                try
                {
                    handles = proc.HandleCount;
                    threads = proc.Threads.Count;
                    memMb = proc.WorkingSet64 / (1024 * 1024);
                }
                catch { }

                string? exePath = TryGetExePathSafe(proc);

                if (hasWindow && !responding)
                {
                    var reasons = new List<string> { "Luồng giao diện (UI Thread) không phản hồi thông điệp của Windows" };
                    if (memMb > 1500) reasons.Add($"chiếm RAM cao ({memMb:N0} MB)");
                    if (handles > 4000) reasons.Add($"số Handle bất thường ({handles:N0})");
                    if (threads > 120) reasons.Add($"quá nhiều luồng ({threads})");

                    issues.Add(new DiagnosticIssue
                    {
                        Severity = DiagnosticSeverity.Critical,
                        Category = DiagnosticCategory.HungProcess,
                        Title = $"Ứng dụng đang bị treo: {proc.ProcessName} (PID: {proc.Id})",
                        Description = string.IsNullOrWhiteSpace(title)
                            ? $"Cửa sổ của {proc.ProcessName} đang ở trạng thái Not Responding."
                            : $"Cửa sổ \"{title}\" đang ở trạng thái Not Responding.",
                        RootCause = $"Nguyên nhân có thể: {string.Join(", ", reasons)}.",
                        Recommendation = "Đợi vài giây nếu ứng dụng đang xử lý tác vụ nặng, hoặc bấm 'Tắt tiến trình' để giải phóng.",
                        TargetPid = proc.Id,
                        ExecutablePath = exePath
                    });
                }
                else if (handles > 10000)
                {
                    issues.Add(new DiagnosticIssue
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Category = DiagnosticCategory.HungProcess,
                        Title = $"Rò rỉ Handle nghiêm trọng: {proc.ProcessName} (PID: {proc.Id})",
                        Description = $"Tiến trình đang giữ {handles:N0} Windows Handles và {memMb:N0} MB RAM.",
                        RootCause = "Rò rỉ tài nguyên (Handle Leak) dễ làm ứng dụng tự treo hoặc làm chậm toàn bộ hệ thống.",
                        Recommendation = "Nên khởi động lại ứng dụng này khi có thể.",
                        TargetPid = proc.Id,
                        ExecutablePath = exePath
                    });
                }
                else if (memMb > 4096)
                {
                    issues.Add(new DiagnosticIssue
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Category = DiagnosticCategory.HungProcess,
                        Title = $"Tiêu tốn RAM rất cao: {proc.ProcessName} ({memMb:N0} MB)",
                        Description = $"Tiến trình PID {proc.Id} đang sử dụng hơn {memMb / 1024.0:0.1} GB bộ nhớ.",
                        RootCause = "Chiếm dụng RAM quá mức có thể gây tràn bộ nhớ (paging) và khiến các ứng dụng khác bị giật/treo.",
                        Recommendation = "Kiểm tra các tab/tác vụ đang mở trong ứng dụng hoặc tắt bớt nếu không cần thiết.",
                        TargetPid = proc.Id,
                        ExecutablePath = exePath
                    });
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        return issues;
    }

    private static List<DiagnosticIssue> ScanSoftwareConflicts(CancellationToken ct)
    {
        var issues = new List<DiagnosticIssue>();
        var runningNames = new Dictionary<string, (int Pid, string? Path)>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!runningNames.ContainsKey(proc.ProcessName))
                    runningNames[proc.ProcessName] = (proc.Id, TryGetExePathSafe(proc));
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        // 1. Multiple Vietnamese IMEs (Keyboard hook conflict)
        string[] imeNames = ["UniKeyNT", "EVKey", "EVKey64", "GoTiengViet", "OpenKey"];
        var activeImes = imeNames.Where(runningNames.ContainsKey).ToList();
        if (activeImes.Count >= 2)
        {
            issues.Add(new DiagnosticIssue
            {
                Severity = DiagnosticSeverity.Critical,
                Category = DiagnosticCategory.SoftwareConflict,
                Title = $"Xung đột bộ gõ tiếng Việt ({string.Join(" & ", activeImes)})",
                Description = $"Có {activeImes.Count} bộ gõ tiếng Việt đang chạy song song cùng lúc.",
                RootCause = "Nhiều bộ gõ cùng cài Keyboard Hook toàn cục sẽ tranh chấp phím bấm, gây kẹt chữ, mất dấu hoặc treo cửa sổ đang nhập liệu.",
                Recommendation = $"Chỉ giữ lại 1 bộ gõ duy nhất và tắt các bộ gõ còn lại (ví dụ tắt {activeImes[1]}).",
                TargetPid = runningNames[activeImes[1]].Pid,
                ExecutablePath = runningNames[activeImes[1]].Path
            });
        }

        // 2. Multiple Antivirus engines
        string[] avNames = ["MsMpEng", "avp", "avgui", "avastui", "bdagent", "egui", "ekrn", "mcshield", "bkav", "360tray"];
        var activeAvs = avNames.Where(runningNames.ContainsKey).ToList();
        if (activeAvs.Count >= 2)
        {
            issues.Add(new DiagnosticIssue
            {
                Severity = DiagnosticSeverity.Critical,
                Category = DiagnosticCategory.SoftwareConflict,
                Title = $"Xung đột phần mềm diệt virus ({string.Join(" & ", activeAvs)})",
                Description = $"Phát hiện {activeAvs.Count} trình bảo vệ thời gian thực đang chạy cùng lúc.",
                RootCause = "Hai trình diệt virus cùng quét tệp hệ thống (File System Filter Driver) gây khóa chéo I/O, làm máy cực kỳ chậm và treo ứng dụng.",
                Recommendation = "Chỉ nên bật 1 phần mềm diệt virus chính thức và tắt/gỡ phần mềm còn lại."
            });
        }

        // 3. Multiple VPN / Tunnel clients
        string[] vpnNames = ["ProtonVPN", "ProtonVPNService", "nordvpn-service", "Cloudflare WARP", "warp-svc", "openvpn", "wireguard", "v2rayN", "Clash for Windows"];
        var activeVpns = vpnNames.Where(runningNames.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (activeVpns.Count >= 2)
        {
            issues.Add(new DiagnosticIssue
            {
                Severity = DiagnosticSeverity.Warning,
                Category = DiagnosticCategory.SoftwareConflict,
                Title = $"Nhiều phần mềm VPN / Proxy chạy song song ({string.Join(", ", activeVpns)})",
                Description = $"Có {activeVpns.Count} tiến trình VPN/Proxy đang hoạt động đồng thời.",
                RootCause = "Tranh chấp bảng định tuyến (Routing Table) và DNS ảo, dễ gây mất mạng hoặc treo kết nối của trình duyệt.",
                Recommendation = "Ngắt kết nối hoặc tắt bớt phần mềm VPN không sử dụng.",
                TargetPid = runningNames[activeVpns[0]].Pid,
                ExecutablePath = runningNames[activeVpns[0]].Path
            });
        }

        return issues;
    }

    private static List<DiagnosticIssue> ScanPortConflicts(CancellationToken ct)
    {
        var issues = new List<DiagnosticIssue>();
        var listeners = new List<(int Port, string Ip, int Pid)>();

        int bufferSize = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL);
        if (bufferSize <= 0) return issues;

        IntPtr tcpTablePtr = Marshal.AllocHGlobal(bufferSize);
        try
        {
            uint ret = GetExtendedTcpTable(tcpTablePtr, ref bufferSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL);
            if (ret != 0) return issues;

            int rowCount = Marshal.ReadInt32(tcpTablePtr);
            IntPtr rowPtr = IntPtr.Add(tcpTablePtr, 4);
            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

            for (int i = 0; i < rowCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);

                if (row.state == 2) // MIB_TCP_STATE_LISTEN
                {
                    int port = IPAddress.NetworkToHostOrder((short)row.localPort) & 0xFFFF;
                    var ip = new IPAddress(row.localAddr).ToString();
                    listeners.Add((port, ip, row.owningPid));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(tcpTablePtr);
        }

        var procNames = new Dictionary<int, string>();
        foreach (var p in Process.GetProcesses())
        {
            try { procNames[p.Id] = p.ProcessName; }
            catch { }
            finally { p.Dispose(); }
        }

        foreach (var grp in listeners.GroupBy(l => l.Port))
        {
            var distinctPids = grp.Select(x => x.Pid).Distinct().ToList();
            if (distinctPids.Count >= 2)
            {
                var holders = distinctPids.Select(pid =>
                    procNames.TryGetValue(pid, out var name) ? $"{name} (PID {pid})" : $"PID {pid}");

                issues.Add(new DiagnosticIssue
                {
                    Severity = DiagnosticSeverity.Warning,
                    Category = DiagnosticCategory.PortConflict,
                    Title = $"Trùng cổng mạng TCP {grp.Key} ({distinctPids.Count} tiến trình)",
                    Description = $"Cổng {grp.Key} đang bị nhiều tiến trình khác nhau lắng nghe trên các IP khác nhau: {string.Join(", ", holders)}.",
                    RootCause = "Hai ứng dụng cùng lắng nghe một cổng có thể gây lỗi 'Address already in use' hoặc nhận nhầm lưu lượng mạng.",
                    Recommendation = "Kiểm tra và tắt tiến trình không cần thiết đang giữ cổng này.",
                    TargetPid = distinctPids[0]
                });
            }
        }

        return issues;
    }

    private static List<DiagnosticIssue> ScanEventLogs(CancellationToken ct)
    {
        var issues = new List<DiagnosticIssue>();
        try
        {
            var xmlOutput = RunProcessCapture(
                "wevtutil.exe",
                "qe Application /q:\"*[System[(EventID=1000 or EventID=1002)]]\" /c:25 /rd:true /f:xml",
                4000,
                ct);

            if (string.IsNullOrWhiteSpace(xmlOutput))
                return issues;

            var wrapped = $"<Events>{xmlOutput}</Events>";
            var doc = XDocument.Parse(wrapped);
            XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";

            var parsedEvents = new List<(int EventId, DateTime Time, string AppName, string ModuleName, string ExceptionCode, string AppPath)>();

            foreach (var ev in doc.Descendants(ns + "Event"))
            {
                ct.ThrowIfCancellationRequested();
                var sys = ev.Element(ns + "System");
                if (sys == null) continue;

                int eventId = int.TryParse(sys.Element(ns + "EventID")?.Value, out var id) ? id : 0;
                var timeStr = sys.Element(ns + "TimeCreated")?.Attribute("SystemTime")?.Value;
                DateTime.TryParse(timeStr, out var time);

                var dataItems = ev.Element(ns + "EventData")?.Elements(ns + "Data").Select(d => d.Value).ToList() ?? [];
                if (dataItems.Count == 0) continue;

                string appName = dataItems.ElementAtOrDefault(0) ?? "Unknown";
                if (appName.Equals("KillTask.exe", StringComparison.OrdinalIgnoreCase)) continue;

                string moduleName = eventId == 1000 ? (dataItems.ElementAtOrDefault(3) ?? string.Empty) : "UI Hang (Not Responding)";
                string exCode = eventId == 1000 ? (dataItems.ElementAtOrDefault(6) ?? string.Empty) : (dataItems.ElementAtOrDefault(4) ?? string.Empty);
                string appPath = eventId == 1000 ? (dataItems.ElementAtOrDefault(10) ?? string.Empty) : (dataItems.ElementAtOrDefault(6) ?? string.Empty);

                parsedEvents.Add((eventId, time.ToLocalTime(), appName, moduleName, exCode, appPath));
            }

            foreach (var grp in parsedEvents.GroupBy(e => e.AppName, StringComparer.OrdinalIgnoreCase))
            {
                var latest = grp.OrderByDescending(e => e.Time).First();
                int hangCount = grp.Count(e => e.EventId == 1002);
                int crashCount = grp.Count(e => e.EventId == 1000);

                string typeLabel = hangCount > 0 && crashCount > 0
                    ? $"treo {hangCount} lần & crash {crashCount} lần"
                    : hangCount > 0 ? $"bị treo {hangCount} lần" : $"bị crash {crashCount} lần";

                var (rootCause, recommendation, fixCmd, fixLabel) = DiagnoseEventRootCause(
                    latest.AppName,
                    latest.EventId,
                    latest.ModuleName,
                    latest.ExceptionCode,
                    latest.AppPath);

                issues.Add(new DiagnosticIssue
                {
                    Severity = grp.Count() >= 3 ? DiagnosticSeverity.Critical : DiagnosticSeverity.Warning,
                    Category = DiagnosticCategory.EventLogHangCrash,
                    Title = $"{latest.AppName} ({typeLabel} gần đây)",
                    Description = $"Gần nhất lúc {latest.Time:dd/MM/yyyy HH:mm:ss}. Đường dẫn: {(string.IsNullOrWhiteSpace(latest.AppPath) ? "Không rõ" : latest.AppPath)}",
                    RootCause = rootCause,
                    Recommendation = recommendation,
                    ExecutablePath = string.IsNullOrWhiteSpace(latest.AppPath) ? null : latest.AppPath,
                    FixCommand = fixCmd,
                    FixLabel = fixLabel,
                    Timestamp = latest.Time
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        return issues;
    }

    private static List<DiagnosticIssue> ScanDevicesAndServices(CancellationToken ct)
    {
        var issues = new List<DiagnosticIssue>();
        try
        {
            const string psScript = """
                $OutputEncoding = [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
                Get-CimInstance Win32_PnPEntity -Filter "ConfigManagerErrorCode != 0" | ForEach-Object {
                    "DEV|$($_.Name)|$($_.ConfigManagerErrorCode)|$($_.PNPDeviceID)"
                }
                Get-CimInstance Win32_Service -Filter "StartMode = 'Auto' AND State != 'Running'" | Select-Object -First 15 | ForEach-Object {
                    "SVC|$($_.Name)|$($_.DisplayName)|$($_.State)"
                }
                """;

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
            var output = RunProcessCapture("powershell.exe", $"-NoProfile -NonInteractive -EncodedCommand {encoded}", 6000, ct);

            if (string.IsNullOrWhiteSpace(output))
                return issues;

            foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = rawLine.Split('|');
                if (parts.Length < 4) continue;

                if (parts[0] == "DEV")
                {
                    int code = int.TryParse(parts[2], out var c) ? c : -1;
                    // Error 22 = Device disabled by user, treat as Info; others are Warning/Critical
                    issues.Add(new DiagnosticIssue
                    {
                        Severity = code == 22 ? DiagnosticSeverity.Info : DiagnosticSeverity.Critical,
                        Category = DiagnosticCategory.DriverDeviceConflict,
                        Title = $"Thiết bị / Driver lỗi: {parts[1]} (Mã lỗi {code})",
                        Description = $"Device ID: {parts[3]}",
                        RootCause = DescribeDeviceErrorCode(code),
                        Recommendation = "1) Mở Device Manager -> tìm thiết bị có dấu chấm than vàng. 2) Chuột phải -> Update driver hoặc Uninstall device rồi khởi động lại máy.",
                        FixCommand = "devmgmt.msc",
                        FixLabel = "Mở Device Manager"
                    });
                }
                else if (parts[0] == "SVC")
                {
                    // Skip known delayed/trigger-stopped Windows services like MapsBroker, edgeupdate, sppsvc, WbioSrvc
                    var svcName = parts[1];
                    if (svcName is "sppsvc" or "MapsBroker" or "edgeupdate" or "GoogleUpdaterService" or "gupdate" or "clr_optimization_v4.0.30319_32" or "clr_optimization_v4.0.30319_64")
                        continue;

                    issues.Add(new DiagnosticIssue
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Category = DiagnosticCategory.ServiceFailure,
                        Title = $"Dịch vụ tự động bị dừng: {parts[2]} ({svcName})",
                        Description = $"Dịch vụ cấu hình khởi động cùng Windows (Auto) nhưng hiện ở trạng thái '{parts[3]}'.",
                        RootCause = "Dịch vụ nền bị lỗi hoặc bị xung đột khiến không thể chạy liên tục.",
                        Recommendation = "1) Mở Services -> tìm dịch vụ này. 2) Nếu không dùng phần mềm liên quan (Updater/SQL), chuyển Startup type sang Manual để tránh báo lỗi.",
                        FixCommand = "services.msc",
                        FixLabel = "Mở Services"
                    });
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        return issues;
    }

    private static List<DiagnosticIssue> ScanPathAndStartupConflicts(CancellationToken ct)
    {
        var issues = new List<DiagnosticIssue>();

        // 1. Check User & Machine PATH
        void CheckPathVar(EnvironmentVariableTarget target, string label)
        {
            var raw = Environment.GetEnvironmentVariable("PATH", target);
            if (string.IsNullOrWhiteSpace(raw)) return;

            var entries = raw.Split(';', StringSplitOptions.RemoveEmptyEntries)
                             .Select(e => e.Trim().Trim('"'))
                             .Where(e => !string.IsNullOrEmpty(e))
                             .ToList();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var duplicates = new List<string>();
            var missing = new List<string>();

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (!seen.Add(entry))
                    duplicates.Add(entry);

                var expanded = Environment.ExpandEnvironmentVariables(entry);
                if (!Directory.Exists(expanded))
                    missing.Add(entry);
            }

            if (missing.Count > 0)
            {
                bool hasOtherDrive = missing.Any(p => p.Length >= 2 && p[1] == ':' && char.ToUpperInvariant(p[0]) != 'C');
                issues.Add(new DiagnosticIssue
                {
                    Severity = hasOtherDrive ? DiagnosticSeverity.Critical : DiagnosticSeverity.Warning,
                    Category = DiagnosticCategory.PathStartupConflict,
                    Title = $"Biến môi trường PATH ({label}) có {missing.Count} thư mục không tồn tại",
                    Description = $"Các đường dẫn lỗi: {string.Join("; ", missing.Take(5))}",
                    RootCause = hasOtherDrive
                        ? "Đường dẫn trỏ tới ổ đĩa không còn kết nối/tồn tại (ngoài ổ C:). Khi Windows hoặc ứng dụng tìm kiếm DLL/lệnh qua PATH, hệ thống có thể bị khựng/treo tạm thời do chờ timeout ổ đĩa."
                        : "Ứng dụng đã gỡ bỏ nhưng vẫn để lại đường dẫn trong PATH, làm chậm quá trình tìm kiếm tệp/DLL.",
                    Recommendation = "1) Mở Environment Variables -> chọn biến Path -> Edit. 2) Xóa các dòng trỏ tới thư mục không còn tồn tại rồi bấm OK.",
                    FixCommand = "rundll32.exe sysdm.cpl,EditEnvironmentVariables",
                    FixLabel = "Sửa biến PATH"
                });
            }

            if (duplicates.Count > 0)
            {
                issues.Add(new DiagnosticIssue
                {
                    Severity = DiagnosticSeverity.Info,
                    Category = DiagnosticCategory.PathStartupConflict,
                    Title = $"Biến môi trường PATH ({label}) bị trùng lặp {duplicates.Count} mục",
                    Description = $"Các mục trùng: {string.Join("; ", duplicates.Take(5))}",
                    RootCause = "Nhiều trình cài đặt ghi lặp lại cùng một thư mục vào PATH.",
                    Recommendation = "Có thể dọn bớt các đường dẫn trùng trong Environment Variables."
                });
            }
        }

        CheckPathVar(EnvironmentVariableTarget.User, "User");
        CheckPathVar(EnvironmentVariableTarget.Machine, "System");

        // 2. Check Duplicate Startup Entries across HKCU and HKLM
        var startupApps = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void CollectRunKey(RegistryKey root, string hiveLabel, string subPath)
        {
            try
            {
                using var key = root.OpenSubKey(subPath);
                if (key == null) return;
                foreach (var name in key.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var val = key.GetValue(name)?.ToString() ?? string.Empty;
                    if (!startupApps.TryGetValue(name, out var list))
                    {
                        list = new List<string>();
                        startupApps[name] = list;
                    }
                    list.Add($"{hiveLabel}: {val}");
                }
            }
            catch { }
        }

        CollectRunKey(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");
        CollectRunKey(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");

        foreach (var (name, locations) in startupApps)
        {
            if (locations.Count >= 2)
            {
                issues.Add(new DiagnosticIssue
                {
                    Severity = DiagnosticSeverity.Warning,
                    Category = DiagnosticCategory.PathStartupConflict,
                    Title = $"Trùng mục khởi động cùng Windows: {name}",
                    Description = string.Join(" | ", locations),
                    RootCause = "Cùng một ứng dụng được đăng ký khởi động ở cả HKCU và HKLM, dễ gây chạy 2 tiến trình xung đột lúc mở máy.",
                    Recommendation = "1) Mở Task Manager -> tab Startup apps. 2) Tìm mục bị trùng và chọn Disable bớt 1 mục không cần thiết.",
                    FixCommand = "taskmgr.exe /0 /startup",
                    FixLabel = "Mở Startup Apps"
                });
            }
        }

        return issues;
    }

    private static string DescribeDeviceErrorCode(int code) => code switch
    {
        1 => "Thiết bị chưa được cấu hình đúng (Code 1).",
        10 => "Thiết bị không thể khởi động (Code 10 — thường do lỗi driver hoặc phần cứng).",
        12 => "Xung đột tài nguyên phần cứng (Code 12 — hai thiết bị tranh chấp IRQ/DMA).",
        18 => "Cần cài đặt lại driver cho thiết bị (Code 18).",
        22 => "Thiết bị đang bị vô hiệu hóa (Disabled - Code 22).",
        28 => "Chưa cài driver cho thiết bị (Code 28).",
        31 => "Thiết bị không hoạt động đúng vì Windows không nạp được driver (Code 31).",
        43 => "Windows đã dừng thiết bị vì thiết bị báo lỗi phần cứng/driver (Code 43).",
        _ => $"Windows báo mã lỗi thiết bị {code}."
    };

    private static string RunProcessCapture(string fileName, string arguments, int timeoutMs, CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            }
        };

        proc.Start();
        var outputTask = proc.StandardOutput.ReadToEndAsync(ct);
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(true); } catch { }
            return string.Empty;
        }
        return outputTask.GetAwaiter().GetResult();
    }

    private static string? TryGetExePathSafe(Process proc)
    {
        try { return proc.MainModule?.FileName; }
        catch { return null; }
    }

    private static (string RootCause, string Recommendation, string? FixCommand, string? FixLabel) DiagnoseEventRootCause(
        string appName,
        int eventId,
        string moduleName,
        string exceptionCode,
        string appPath)
    {
        if (eventId == 1002)
        {
            string hangExplain = appName.ToLowerInvariant() switch
            {
                "taskmgr.exe" => "Task Manager bị treo luồng giao diện khi truy vấn danh sách tiến trình hoặc đợi phản hồi từ một tiến trình/ổ đĩa đang bị kẹt I/O.",
                "winword.exe" or "excel.exe" or "powerpnt.exe" => "Ứng dụng Office bị treo luồng UI — nguyên nhân phổ biến là xung đột Add-in bên thứ 3, kẹt kết nối máy in mặc định hoặc mở tệp từ ổ mạng/ổ đĩa chậm.",
                var n when n.Contains("rufus") => "Công cụ ghi USB bị treo khi chờ phản hồi I/O cấp thấp từ cổng USB hoặc thiết bị lưu trữ ngoài.",
                _ => $"Luồng giao diện chính (UI Thread) của {appName} bị kẹt đồng bộ (Deadlock hoặc chờ I/O ổ đĩa/mạng quá lâu, Hang Type: {exceptionCode})."
            };

            return appName.ToLowerInvariant() switch
            {
                "winword.exe" or "excel.exe" => (
                    hangExplain,
                    "1) Nhấn Win+R gõ 'winword /safe' để kiểm tra xem có hết treo không. 2) Nếu hết, vào File -> Options -> Add-ins -> COM Add-ins -> tắt bớt Add-in bên thứ 3.",
                    null, null),
                "taskmgr.exe" => (
                    hangExplain,
                    "1) Kiểm tra ổ đĩa/USB rời có bị lỏng cáp hoặc lỗi đọc/ghi không. 2) Kiểm tra mục PATH trỏ tới ổ đĩa không tồn tại.",
                    "devmgmt.msc", "Mở Device Manager"),
                _ => (
                    hangExplain,
                    "1) Kiểm tra ổ đĩa/mạng nơi ứng dụng đang đọc dữ liệu. 2) Cập nhật ứng dụng hoặc tắt bớt plugin mở rộng.",
                    null, null)
            };
        }

        var codeNorm = exceptionCode.Trim().TrimStart('0', 'x', 'X').ToLowerInvariant();
        string codeMeaning = codeNorm switch
        {
            "c0000005" => "Access Violation (truy cập vùng nhớ trái phép — thường do xung đột DLL, con trỏ lỗi hoặc driver/plugin can thiệp vào tiến trình)",
            "c00000fd" => "Stack Overflow (tràn bộ nhớ ngăn xếp — thường do vòng lặp đệ quy vô hạn hoặc lỗi xử lý nội bộ của phần mềm)",
            "c0000374" => "Heap Corruption (hỏng cấu trúc bộ nhớ Heap — thường do DLL bên thứ 3 hoặc driver âm thanh/đồ họa ghi đè bộ nhớ)",
            "e0434352" => ".NET CLR Unhandled Exception (ứng dụng .NET gặp ngoại lệ chưa được xử lý, thường do thiếu tệp cấu hình, quyền truy cập hoặc lỗi dữ liệu)",
            "c0000409" => "Stack Buffer Overrun (tràn bộ đệm ngăn xếp — tiến trình tự ngắt để bảo vệ hệ thống)",
            "c0000135" => "DLL Not Found (thiếu thư viện .dll phụ thuộc khi khởi chạy)",
            "c000007b" => "Invalid Image Format (xung đột thư viện 32-bit và 64-bit)",
            "80000003" => "Breakpoint / Assertion Failure (lỗi kiểm tra điều kiện nội bộ của phần mềm)",
            _ => $"Mã lỗi hệ thống 0x{exceptionCode}"
        };

        if (appName.Equals("AUDIODG.EXE", StringComparison.OrdinalIgnoreCase))
        {
            return (
                $"Tiến trình âm thanh Windows (AUDIODG.EXE) bị lỗi tại '{moduleName}' với mã {codeMeaning}. Nguyên nhân gốc thường là xung đột Driver âm thanh (Realtek/USB/Bluetooth Audio) hoặc tính năng Windows Audio Enhancements.",
                "1) Mở Sound Settings -> chọn thiết bị phát đang dùng -> Properties -> tab Enhancements/Advanced -> tắt 'Enable audio enhancements' và 'Spatial sound'. 2) Nếu vẫn lỗi, cập nhật lại Driver âm thanh.",
                "mmsys.cpl",
                "Mở Sound Settings"
            );
        }

        if (appName.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) &&
            !IsSystemDll(moduleName))
        {
            return (
                $"Tiến trình hệ thống svchost.exe bị crash do DLL bên thứ 3 '{moduleName}' ({codeMeaning}). Đây là dấu hiệu rõ ràng của xung đột phần mềm/driver mạng hoặc proxy tiêm DLL vào dịch vụ Windows.",
                $"1) Tìm tệp '{moduleName}' trong System32 hoặc thư mục phần mềm VPN/Proxy đã cài. 2) Cập nhật hoặc gỡ bỏ phần mềm chứa '{moduleName}', sau đó chạy 'netsh winsock reset' bằng CMD Admin nếu lỗi mạng.",
                "services.msc",
                "Mở Services"
            );
        }

        if (appName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) &&
            !IsSystemDll(moduleName))
        {
            return (
                $"Windows Explorer bị crash do Shell Extension bên thứ 3 '{moduleName}' ({codeMeaning}).",
                $"1) Gỡ hoặc tắt tiện ích menu chuột phải / preview liên quan đến '{moduleName}'. 2) Chạy 'sfc /scannow' bằng CMD Admin để kiểm tra tệp hệ thống.",
                null,
                null
            );
        }

        if (IsSystemDll(moduleName))
        {
            return (
                $"Lỗi {codeMeaning} phát sinh qua thư viện nền Windows '{moduleName}'. Lưu ý: '{moduleName}' chỉ là nơi báo lỗi cuối cùng; nguyên nhân gốc nằm ở mã nguồn của {appName}, tệp dữ liệu/cấu hình bị hỏng hoặc plugin đi kèm.",
                $"1) Cập nhật {appName} lên bản mới nhất hoặc chạy Repair trong Settings -> Installed apps. 2) Nếu không dùng nữa (như trình báo lỗi nền), có thể tắt dịch vụ/tác vụ tự chạy của nó.",
                "ms-settings:appsfeatures",
                "Mở Installed Apps"
            );
        }

        return (
            $"Lỗi {codeMeaning} xảy ra trực tiếp trong module '{moduleName}'.",
            $"1) Kiểm tra cập nhật hoặc cài lại thành phần chứa '{moduleName}'. 2) Nếu cần, chạy 'sfc /scannow' để kiểm tra toàn vẹn hệ thống.",
            null,
            null
        );
    }

    private static bool IsSystemDll(string moduleName)
    {
        if (string.IsNullOrWhiteSpace(moduleName)) return true;
        return moduleName.Equals("ntdll.dll", StringComparison.OrdinalIgnoreCase) ||
               moduleName.Equals("KERNELBASE.dll", StringComparison.OrdinalIgnoreCase) ||
               moduleName.Equals("kernel32.dll", StringComparison.OrdinalIgnoreCase) ||
               moduleName.Equals("ucrtbase.dll", StringComparison.OrdinalIgnoreCase) ||
               moduleName.Equals("msvcrt.dll", StringComparison.OrdinalIgnoreCase) ||
               moduleName.Equals("combase.dll", StringComparison.OrdinalIgnoreCase) ||
               moduleName.Equals("user32.dll", StringComparison.OrdinalIgnoreCase);
    }
}
