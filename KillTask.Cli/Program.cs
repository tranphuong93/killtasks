using System.Text;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask.Cli;

internal static class Program
{
    private static readonly CoreProcessMonitorService Monitor = new();
    private static readonly JunkCleanerService Cleaner = new();
    private static readonly SystemDiagnosticsService Diagnostics = new();
    private static readonly ErrorLookupService ErrorLookup = new();
    private static readonly TranslationService Translator = new();
    private static readonly NetworkAdminService NetAdmin = new();

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;

        if (args.Length == 0)
        {
            RunInteractiveLoop();
            return 0;
        }

        return ExecuteCommand(args);
    }

    private static void RunInteractiveLoop()
    {
        PrintBanner();
        PrintHelp();

        while (true)
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write("\nkilltask> ");
            Console.ResetColor();

            var line = Console.ReadLine();
            if (line == null)
                break;

            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed))
                continue;

            if (trimmed.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("quit", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (trimmed.Equals("cls", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                Console.Clear();
                PrintBanner();
                continue;
            }

            var tokens = SplitArgs(trimmed);
            ExecuteCommand(tokens);
        }
    }

    private static int ExecuteCommand(string[] args)
    {
        var cmd = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();

        switch (cmd)
        {
            case "help":
            case "-h":
            case "--help":
                PrintHelp();
                return 0;

            case "list":
            case "ls":
                HandleList(rest);
                return 0;

            case "windowed":
            case "apps":
                HandleList(["--windowed"]);
                return 0;

            case "important":
            case "critical":
                HandleList(["--important"]);
                return 0;

            case "search":
            case "find":
                if (rest.Length == 0)
                {
                    Console.WriteLine("Cách dùng: search <từ_khóa>");
                    return 1;
                }
                HandleSearch(string.Join(' ', rest));
                return 0;

            case "info":
                if (rest.Length == 0)
                {
                    Console.WriteLine("Cách dùng: info <pid_hoặc_tên_ứng_dụng>");
                    return 1;
                }
                HandleInfo(string.Join(' ', rest));
                return 0;

            case "kill":
                if (rest.Length == 0)
                {
                    Console.WriteLine("Cách dùng: kill <pid_hoặc_tên_ứng_dụng>");
                    return 1;
                }
                return HandleKill(string.Join(' ', rest));

            case "run":
                if (rest.Length == 0)
                {
                    Console.WriteLine("Cách dùng: run [--admin] <lệnh_hoặc_đường_dẫn>");
                    return 1;
                }
                return HandleRun(rest);

            case "watch":
                HandleWatch();
                return 0;

            case "clean":
                return HandleClean(rest);

            case "diagnose":
            case "diag":
                return HandleDiagnose(rest);

            case "lookup":
            case "search-err":
                return HandleLookup(rest);

            case "translate":
            case "tr":
                return HandleTranslate(rest);

            case "net":
                return HandleNet(rest);

            case "vault":
                return HandleVault(rest);

            default:
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"Không nhận diện được lệnh '{args[0]}'. Gõ 'help' để xem hướng dẫn.");
                Console.ResetColor();
                return 1;
        }
    }

    private static void HandleList(string[] options)
    {
        bool onlyWindowed = options.Contains("--windowed", StringComparer.OrdinalIgnoreCase);
        bool onlyImportant = options.Contains("--important", StringComparer.OrdinalIgnoreCase);
        bool onlyNormal = options.Contains("--normal", StringComparer.OrdinalIgnoreCase);

        var snapshot = Monitor.CaptureSnapshot();
        var filtered = snapshot.Where(g =>
        {
            if (onlyWindowed && !g.HasVisibleWindow) return false;
            if (onlyImportant && g.Importance == ImportanceLevel.Normal) return false;
            if (onlyNormal && g.Importance != ImportanceLevel.Normal) return false;
            return true;
        }).ToList();

        PrintGroupsTable(filtered, snapshot.Count, snapshot.Sum(g => g.Processes.Count));
    }

    private static void HandleSearch(string query)
    {
        var snapshot = Monitor.CaptureSnapshot();
        var filtered = snapshot.Where(g =>
            g.AppName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            g.ExecutablePath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            g.Processes.Any(p =>
                p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.WindowTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        PrintGroupsTable(filtered, snapshot.Count, snapshot.Sum(g => g.Processes.Count));
    }

    private static void HandleInfo(string target)
    {
        var snapshot = Monitor.CaptureSnapshot();
        List<ProcessSnapshotGroup> matches;

        if (int.TryParse(target, out int pid))
        {
            matches = snapshot.Where(g => g.Processes.Any(p => p.Pid == pid)).ToList();
        }
        else
        {
            matches = snapshot.Where(g =>
                g.AppName.Contains(target, StringComparison.OrdinalIgnoreCase) ||
                g.Processes.Any(p => p.ProcessName.Contains(target, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (matches.Count == 0)
        {
            Console.WriteLine($"Không tìm thấy ứng dụng hoặc PID '{target}'.");
            return;
        }

        foreach (var g in matches)
        {
            Console.WriteLine(new string('─', 78));
            Console.Write("Ứng dụng : ");
            Console.ForegroundColor = ConsoleColor.White;
            Console.WriteLine($"{g.AppName} ({g.Processes.Count} tiến trình)");
            Console.ResetColor();

            Console.Write("Mức độ   : ");
            WriteImportanceBadge(g.Importance, g.ImportanceBadge);
            Console.WriteLine();

            Console.WriteLine($"Giải thích: {g.ImportanceReason}");
            Console.WriteLine($"Vị trí    : {g.ExecutablePath}");
            if (!string.IsNullOrWhiteSpace(g.CompanyName))
                Console.WriteLine($"Nhà PT    : {g.CompanyName}");

            Console.WriteLine("Tiến trình con:");
            foreach (var p in g.Processes)
            {
                var win = string.IsNullOrWhiteSpace(p.WindowTitle) ? string.Empty : $" — \"{p.WindowTitle}\"";
                Console.WriteLine($"  • PID {p.Pid,-7} | {p.ProcessName}{win}");
            }
        }
        Console.WriteLine(new string('─', 78));
    }

    private static int HandleKill(string target)
    {
        var snapshot = Monitor.CaptureSnapshot();

        if (int.TryParse(target, out int pid))
        {
            var group = snapshot.FirstOrDefault(g => g.Processes.Any(p => p.Pid == pid));
            var proc = group?.Processes.FirstOrDefault(p => p.Pid == pid);
            if (proc == null)
            {
                Console.WriteLine($"Không tìm thấy tiến trình có PID {pid}.");
                return 1;
            }

            if (!ConfirmKill($"{proc.ProcessName} (PID: {pid})", 1, proc.Importance, proc.ImportanceReason))
                return 0;

            var (ok, err) = Monitor.KillProcess(pid);
            if (ok)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"Đã tắt tiến trình PID {pid}.");
                Console.ResetColor();
                return 0;
            }

            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Không thể tắt PID {pid}: {err}");
            Console.ResetColor();
            return 1;
        }

        var matchedGroups = snapshot.Where(g =>
            g.AppName.Equals(target, StringComparison.OrdinalIgnoreCase) ||
            g.Processes.Any(p => p.ProcessName.Equals(target, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (matchedGroups.Count == 0)
        {
            matchedGroups = snapshot.Where(g =>
                g.AppName.Contains(target, StringComparison.OrdinalIgnoreCase) ||
                g.Processes.Any(p => p.ProcessName.Contains(target, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (matchedGroups.Count == 0)
        {
            Console.WriteLine($"Không tìm thấy ứng dụng khớp với '{target}'.");
            return 1;
        }

        if (matchedGroups.Count > 1)
        {
            Console.WriteLine($"Tìm thấy {matchedGroups.Count} ứng dụng khớp '{target}'. Hãy nhập chính xác hơn hoặc dùng PID:");
            foreach (var g in matchedGroups.Take(10))
                Console.WriteLine($"  - {g.AppName} ({g.Processes.Count} tiến trình, PID đầu: {g.Processes[0].Pid})");
            return 1;
        }

        var targetGroup = matchedGroups[0];
        if (!ConfirmKill(targetGroup.AppName, targetGroup.Processes.Count, targetGroup.Importance, targetGroup.ImportanceReason))
            return 0;

        var (killed, failed, lastError) = Monitor.KillGroup(targetGroup.Processes.Select(p => p.Pid));
        Console.WriteLine($"Kết quả: đã tắt {killed} tiến trình, thất bại {failed}.");
        if (failed > 0 && !string.IsNullOrEmpty(lastError))
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Lỗi: {lastError}");
            Console.ResetColor();
            return 1;
        }

        return 0;
    }

    private static int HandleRun(string[] args)
    {
        bool runAsAdmin = false;
        var cmdParts = new List<string>();

        foreach (var arg in args)
        {
            if (arg.Equals("--admin", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-a", StringComparison.OrdinalIgnoreCase))
            {
                runAsAdmin = true;
            }
            else
            {
                cmdParts.Add(arg);
            }
        }

        var cmdLine = string.Join(' ', cmdParts);
        var (ok, err) = CoreProcessMonitorService.RunApplication(cmdLine, runAsAdmin);
        if (ok)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"Đã khởi chạy: {cmdLine}");
            Console.ResetColor();
            return 0;
        }

        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Không thể chạy '{cmdLine}': {err}");
        Console.ResetColor();
        return 1;
    }

    private static void HandleWatch()
    {
        Console.WriteLine("Đang theo dõi thời gian thực (ứng dụng đang mở cửa sổ). Nhấn phím bất kỳ để dừng...");
        while (!Console.KeyAvailable)
        {
            Console.Clear();
            var snapshot = Monitor.CaptureSnapshot();
            var windowed = snapshot.Where(g => g.HasVisibleWindow).ToList();
            Console.WriteLine($"[KillTask Live - {DateTime.Now:HH:mm:ss}] Nhấn phím bất kỳ để thoát chế độ theo dõi\n");
            PrintGroupsTable(windowed, snapshot.Count, snapshot.Sum(g => g.Processes.Count));
            Thread.Sleep(2000);
        }
        Console.ReadKey(true);
    }

    private static int HandleClean(string[] args)
    {
        var sub = args.Length > 0 ? args[0].ToLowerInvariant() : "scan";
        bool onlyFiles = args.Contains("--files", StringComparer.OrdinalIgnoreCase);
        bool onlyRegistry = args.Contains("--registry", StringComparer.OrdinalIgnoreCase);

        if (sub is not ("scan" or "run" or "detail"))
        {
            Console.WriteLine("Cách dùng: clean <scan|run|detail <tên_ứng_dụng>> [--files|--registry]");
            return 1;
        }

        Console.WriteLine("Đang quét file/folder thừa và khóa Registry không còn thuộc ứng dụng nào...");
        var scanResult = Cleaner.ScanAsync().GetAwaiter().GetResult();

        var filtered = scanResult.Items.Where(i =>
        {
            if (onlyFiles) return i.Category != JunkCategory.OrphanRegistry;
            if (onlyRegistry) return i.Category == JunkCategory.OrphanRegistry;
            return true;
        }).ToList();

        if (sub == "detail")
        {
            var query = string.Join(' ', args.Skip(1).Where(a => !a.StartsWith("--")));
            if (string.IsNullOrWhiteSpace(query))
            {
                Console.WriteLine("Cách dùng: clean detail <tên_ứng_dụng>");
                return 1;
            }

            var appItems = filtered.Where(i => i.AppGroup.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            Console.WriteLine($"Tìm thấy {appItems.Count} mục rác khớp '{query}' ({JunkItem.FormatBytes(appItems.Sum(i => i.SizeBytes))}):");
            Console.WriteLine(new string('─', 108));
            foreach (var item in appItems.Take(80))
            {
                Console.WriteLine($"[{item.AppGroup}] {item.CategoryLabel,-13} | {item.SizeFormatted,9} | {Truncate(item.TargetPath, 55)}");
            }
            if (appItems.Count > 80)
                Console.WriteLine($"... và {appItems.Count - 80} mục khác.");
            return 0;
        }

        var groups = new JunkScanResult { Items = filtered }.GroupByApp();
        long totalBytes = filtered.Sum(i => i.SizeBytes);
        int fileCount = filtered.Count(i => i.Category != JunkCategory.OrphanRegistry);
        int regCount = filtered.Count(i => i.Category == JunkCategory.OrphanRegistry);

        Console.WriteLine($"Tìm thấy {groups.Count} nhóm ứng dụng ({filtered.Count} mục: {fileCount} file/folder, {regCount} Registry thừa) • Dung lượng: {JunkItem.FormatBytes(totalBytes)}");
        Console.WriteLine(new string('─', 108));
        Console.WriteLine($"{"Ứng dụng / Nhóm",-34} {"File/Thư mục",12}  {"Registry",8}  {"Dung lượng",10}  {"Nguồn nhận diện"}");
        Console.WriteLine(new string('─', 108));

        foreach (var g in groups.Take(50))
        {
            Console.WriteLine($"{Truncate(g.AppName, 34),-34} {g.FileFolderCount,12}  {g.RegistryCount,8}  {JunkItem.FormatBytes(g.TotalSizeBytes),10}  {Truncate(g.Hint, 34)}");
        }

        if (groups.Count > 50)
            Console.WriteLine($"... và {groups.Count - 50} nhóm khác. Dùng 'clean detail <tên>' để xem chi tiết từng ứng dụng.");

        if (sub == "scan" || filtered.Count == 0)
            return 0;

        Console.Write($"\nBạn có chắc chắn muốn dọn {filtered.Count} mục rác thuộc {groups.Count} nhóm này không? (y/N): ");
        var ans = Console.ReadLine()?.Trim();
        if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Đã hủy thao tác dọn rác.");
            return 0;
        }

        var cleanResult = Cleaner.Clean(filtered);
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"Đã dọn thành công {cleanResult.CleanedCount} mục, giải phóng {JunkItem.FormatBytes(cleanResult.FreedBytes)} (bỏ qua/lỗi: {cleanResult.FailedCount}).");
        Console.ResetColor();
        return 0;
    }

    private static int HandleDiagnose(string[] args)
    {
        bool onlyHang = args.Contains("--hang", StringComparer.OrdinalIgnoreCase);
        bool onlyConflict = args.Contains("--conflict", StringComparer.OrdinalIgnoreCase);
        bool onlyDriver = args.Contains("--driver", StringComparer.OrdinalIgnoreCase);
        bool onlyPath = args.Contains("--path", StringComparer.OrdinalIgnoreCase);

        Console.WriteLine("Đang rà soát tiến trình treo, Event Log, xung đột phần mềm/cổng mạng, Driver và PATH...");
        var report = Diagnostics.ScanAllAsync().GetAwaiter().GetResult();

        var filtered = report.Issues.Where(i =>
        {
            if (onlyHang) return i.Category is DiagnosticCategory.HungProcess or DiagnosticCategory.EventLogHangCrash;
            if (onlyConflict) return i.Category is DiagnosticCategory.SoftwareConflict or DiagnosticCategory.PortConflict;
            if (onlyDriver) return i.Category is DiagnosticCategory.DriverDeviceConflict or DiagnosticCategory.ServiceFailure;
            if (onlyPath) return i.Category == DiagnosticCategory.PathStartupConflict;
            return true;
        }).ToList();

        Console.WriteLine($"Kết quả: {filtered.Count} vấn đề (Nghiêm trọng: {filtered.Count(i => i.Severity == DiagnosticSeverity.Critical)}, Cảnh báo: {filtered.Count(i => i.Severity == DiagnosticSeverity.Warning)}, Thông tin: {filtered.Count(i => i.Severity == DiagnosticSeverity.Info)})");
        Console.WriteLine(new string('─', 108));

        if (filtered.Count == 0)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("Hệ thống ổn định — Không phát hiện ứng dụng treo hoặc xung đột.");
            Console.ResetColor();
            return 0;
        }

        foreach (var issue in filtered)
        {
            Console.ForegroundColor = issue.Severity switch
            {
                DiagnosticSeverity.Critical => ConsoleColor.Red,
                DiagnosticSeverity.Warning => ConsoleColor.Yellow,
                _ => ConsoleColor.Cyan
            };
            Console.Write($"[{issue.SeverityLabel}] ");
            Console.ResetColor();
            Console.WriteLine($"[{issue.CategoryLabel}] {issue.Title}");
            Console.WriteLine($"  Chi tiết   : {issue.Description}");
            Console.WriteLine($"  Nguyên nhân: {issue.RootCause}");
            Console.WriteLine($"  Khuyến nghị: {issue.Recommendation}");
            Console.WriteLine();
        }

        return 0;
    }

    private static int HandleLookup(string[] args)
    {
        bool noTranslate = args.Contains("--no-translate", StringComparer.OrdinalIgnoreCase);
        var query = string.Join(' ', args.Where(a => !a.Equals("--no-translate", StringComparison.OrdinalIgnoreCase)));
        if (string.IsNullOrWhiteSpace(query))
        {
            Console.WriteLine("Cách dùng: lookup <mã_lỗi_hoặc_từ_khóa> [--no-translate]");
            return 1;
        }

        Console.WriteLine($"Đang tra cứu '{query}'{(noTranslate ? "" : " và dịch sang Tiếng Việt")}...");
        var resp = ErrorLookup.SearchAsync(query, !noTranslate).GetAwaiter().GetResult();

        if (!string.IsNullOrWhiteSpace(resp.NetworkWarning))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine(resp.NetworkWarning);
            Console.ResetColor();
        }

        Console.WriteLine($"Tìm thấy {resp.Results.Count} kết quả:");
        Console.WriteLine(new string('─', 108));

        foreach (var r in resp.Results)
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write($"[{r.Source}] ");
            Console.ResetColor();
            Console.WriteLine(r.TranslatedTitle);
            if (!string.Equals(r.TranslatedTitle, r.OriginalTitle, StringComparison.Ordinal))
                Console.WriteLine($"  Gốc : {r.OriginalTitle}");
            if (!string.IsNullOrWhiteSpace(r.TranslatedDescription))
                Console.WriteLine($"  Mô tả: {r.TranslatedDescription}");
            if (!string.IsNullOrWhiteSpace(r.Url))
                Console.WriteLine($"  Link : {r.Url}");
            Console.WriteLine();
        }

        return 0;
    }

    private static int HandleTranslate(string[] args)
    {
        var text = string.Join(' ', args);
        if (string.IsNullOrWhiteSpace(text))
        {
            Console.WriteLine("Cách dùng: translate <đoạn_văn_bản_tiếng_Anh>");
            return 1;
        }

        var (translated, online) = Translator.TranslateToVietnameseAsync(text).GetAwaiter().GetResult();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine(online ? "[Bản dịch trực tuyến]" : "[Bản dịch ngoại tuyến]");
        Console.ResetColor();
        Console.WriteLine(translated);
        return 0;
    }

    private static int HandleNet(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("Cách dùng: net <ports [--listen] [từ_khóa] | ip | ping <host> [số_lần] | testport <host> <port> | firewall [từ_khóa] | vpn>");
            return 1;
        }

        var sub = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();

        switch (sub)
        {
            case "ports":
            {
                bool onlyListen = rest.Contains("--listen", StringComparer.OrdinalIgnoreCase);
                var query = string.Join(' ', rest.Where(a => !a.Equals("--listen", StringComparison.OrdinalIgnoreCase)));
                var ports = NetAdmin.GetActivePorts().Where(p =>
                {
                    if (onlyListen && p.State != "LISTEN") return false;
                    if (!string.IsNullOrWhiteSpace(query))
                        return p.LocalPort.ToString().Contains(query) ||
                               p.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               p.Pid.ToString().Contains(query);
                    return true;
                }).ToList();

                Console.WriteLine($"Tìm thấy {ports.Count} kết nối/port:");
                Console.WriteLine($"{"Proto",-5} {"Local",-21} {"State",-12} {"PID",7}  {"Ứng dụng"}");
                Console.WriteLine(new string('─', 78));
                foreach (var p in ports.Take(60))
                    Console.WriteLine($"{p.Protocol,-5} {$"{p.LocalAddress}:{p.LocalPort}",-21} {p.State,-12} {p.Pid,7}  {p.ProcessName}");
                return 0;
            }
            case "ip":
            {
                foreach (var a in NetAdmin.GetNetworkAdapters().Where(x => x.Status == "Đang kết nối"))
                    Console.WriteLine($"[{a.InterfaceType}] {a.Name} | IP: {a.IpAddresses} | GW: {a.Gateway} | DNS: {a.DnsServers}");

                var pub = NetAdmin.GetPublicIpInfoAsync().GetAwaiter().GetResult();
                Console.WriteLine(pub.Success
                    ? $"\nIP Public: {pub.Ip} ({pub.City}, {pub.Country}) — {pub.Isp}"
                    : $"\nKhông lấy được IP Public: {pub.Error}");
                return 0;
            }
            case "ping":
            {
                if (rest.Length == 0) { Console.WriteLine("Cách dùng: net ping <host> [số_lần]"); return 1; }
                string host = rest[0];
                int count = rest.Length > 1 && int.TryParse(rest[1], out var c) ? Math.Clamp(c, 1, 20) : 4;
                for (int i = 1; i <= count; i++)
                {
                    var res = NetAdmin.PingOnceAsync(host, i).GetAwaiter().GetResult();
                    Console.WriteLine($"#{res.Sequence} {res.Host} -> {res.ReplyAddress}: {res.RoundtripMs} ms (TTL={res.Ttl}) [{res.Status}]");
                    if (i < count) Thread.Sleep(500);
                }
                return 0;
            }
            case "testport":
            {
                if (rest.Length < 2 || !int.TryParse(rest[1], out int port))
                {
                    Console.WriteLine("Cách dùng: net testport <host> <port>");
                    return 1;
                }
                var (_, _, msg) = NetAdmin.TestTcpPortAsync(rest[0], port).GetAwaiter().GetResult();
                Console.WriteLine(msg);
                return 0;
            }
            case "firewall":
            {
                Console.WriteLine(NetAdmin.GetFirewallProfilesSummaryAsync().GetAwaiter().GetResult());
                var q = string.Join(' ', rest);
                var rules = NetAdmin.GetFirewallRulesAsync().GetAwaiter().GetResult()
                    .Where(r => string.IsNullOrWhiteSpace(q) || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .Take(25);
                foreach (var r in rules)
                    Console.WriteLine($"{r.Action,-18} | {r.Direction,-15} | {r.LocalPort,-8} | {r.Enabled,-9} | {Truncate(r.Name, 40)}");
                return 0;
            }
            case "vpn":
            {
                if (rest.Length == 0)
                {
                    Console.WriteLine(NetAdmin.GetRasVpnAndRunningVpnSummaryAsync().GetAwaiter().GetResult());
                    var profiles = NetAdmin.GetVpnProfilesAsync().GetAwaiter().GetResult();
                    Console.WriteLine($"\nCấu hình VPN Windows đã lưu ({profiles.Count}):");
                    foreach (var p in profiles)
                        Console.WriteLine($"  • {p.Name} | {p.ServerAddress} | {p.TunnelType} | {p.StatusLabel}");
                    foreach (var a in NetAdmin.GetNetworkAdapters().Where(x => x.IsVpnOrVirtual))
                        Console.WriteLine($"  • [Adapter] {a.Name} ({a.Status}) — IP: {a.IpAddresses}");
                    return 0;
                }

                var vpnCmd = rest[0].ToLowerInvariant();
                if (vpnCmd == "add" && rest.Length >= 3)
                {
                    var tunnel = rest.Length >= 4 ? rest[3] : "Automatic";
                    var (ok, msg) = NetAdmin.CreateVpnProfileAsync(rest[1], rest[2], tunnel, null, false).GetAwaiter().GetResult();
                    Console.WriteLine(msg);
                    return ok ? 0 : 1;
                }
                if (vpnCmd == "connect" && rest.Length >= 2)
                {
                    var user = rest.Length >= 3 ? rest[2] : null;
                    var pass = rest.Length >= 4 ? rest[3] : null;
                    var (ok, msg) = NetAdmin.ConnectVpnAsync(rest[1], user, pass).GetAwaiter().GetResult();
                    Console.WriteLine(msg);
                    return ok ? 0 : 1;
                }
                if (vpnCmd == "disconnect" && rest.Length >= 2)
                {
                    var (ok, msg) = NetAdmin.DisconnectVpnAsync(rest[1]).GetAwaiter().GetResult();
                    Console.WriteLine(msg);
                    return ok ? 0 : 1;
                }
                if (vpnCmd == "remove" && rest.Length >= 2)
                {
                    var (ok, msg) = NetAdmin.DeleteVpnProfileAsync(rest[1]).GetAwaiter().GetResult();
                    Console.WriteLine(msg);
                    return ok ? 0 : 1;
                }

                Console.WriteLine("Cách dùng: net vpn [add <tên> <server> [Automatic|L2TP|IKEv2|SSTP|PPTP] | connect <tên> [user] [pass] | disconnect <tên> | remove <tên>]");
                return 1;
            }
            default:
                Console.WriteLine("Lệnh con không hợp lệ. Hỗ trợ: ports, ip, ping, testport, firewall, vpn");
                return 1;
        }
    }

    private static int HandleVault(string[] args)
    {
        var sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        var query = string.Join(' ', args.Skip(1));

        if (sub == "list")
        {
            var items = SavedVaultService.Shared.Search(query);
            Console.WriteLine($"Kho ghi nhớ ({items.Count} mục):");
            Console.WriteLine($"{"Phân loại",-18} {"Tên",-22} {"Đích / Giá trị",-28} {"Tài khoản"}");
            Console.WriteLine(new string('─', 90));
            foreach (var e in items)
                Console.WriteLine($"{e.CategoryLabel,-18} {Truncate(e.Name, 22),-22} {Truncate(e.Target, 28),-28} {(string.IsNullOrWhiteSpace(e.Username) ? "-" : e.Username)}");
            return 0;
        }

        if (sub is "delete" or "del" or "rm" && !string.IsNullOrWhiteSpace(query))
        {
            int count = SavedVaultService.Shared.DeleteWhere(e =>
                e.Id.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                e.Name.Equals(query, StringComparison.OrdinalIgnoreCase));
            Console.WriteLine($"Đã xóa {count} mục khớp '{query}'.");
            return 0;
        }

        Console.WriteLine("Cách dùng: vault <list [từ_khóa] | delete <tên_hoặc_id>>");
        return 1;
    }

    private static void PrintGroupsTable(List<ProcessSnapshotGroup> groups, int totalApps, int totalProcs)
    {
        Console.WriteLine($"Hiển thị {groups.Count}/{totalApps} ứng dụng | Tổng {totalProcs} tiến trình");
        Console.WriteLine(new string('─', 108));
        Console.WriteLine($"{"Ứng dụng",-28} {"SL",4}  {"Mức độ",-16} {"PID mẫu",8}  {"Vị trí tệp thực thi"}");
        Console.WriteLine(new string('─', 108));

        foreach (var g in groups)
        {
            var appTitle = Truncate(g.AppName, 27);
            var samplePid = g.Processes.Count > 0 ? g.Processes[0].Pid.ToString() : "-";
            var path = Truncate(g.ExecutablePath, 44);

            Console.Write($"{appTitle,-28} {g.Processes.Count,4}  ");
            WriteImportanceBadge(g.Importance, $"{g.ImportanceBadge,-16}");
            Console.WriteLine($" {samplePid,8}  {path}");
        }
    }

    private static void WriteImportanceBadge(ImportanceLevel level, string text)
    {
        Console.ForegroundColor = level switch
        {
            ImportanceLevel.MustNotKill => ConsoleColor.Red,
            ImportanceLevel.ShouldNotKill => ConsoleColor.Yellow,
            _ => ConsoleColor.Green
        };
        Console.Write(text);
        Console.ResetColor();
    }

    private static bool ConfirmKill(string targetName, int count, ImportanceLevel level, string reason)
    {
        if (level == ImportanceLevel.MustNotKill)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n[CẢNH BÁO NGHIÊM TRỌNG - KHÔNG ĐƯỢC TẮT] {targetName} ({count} tiến trình)");
            Console.ResetColor();
            Console.WriteLine($"Lý do: {reason}");
            Console.Write("Gõ 'TOI HIEU' để xác nhận vẫn tắt, hoặc nhấn Enter để hủy: ");
            var ans = Console.ReadLine()?.Trim();
            return string.Equals(ans, "TOI HIEU", StringComparison.OrdinalIgnoreCase);
        }

        if (level == ImportanceLevel.ShouldNotKill)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"\n[LƯU Ý - KHÔNG NÊN TẮT] {targetName} ({count} tiến trình)");
            Console.ResetColor();
            Console.WriteLine($"Lý do: {reason}");
            Console.Write("Bạn có chắc muốn tắt không? (y/N): ");
            var ans = Console.ReadLine()?.Trim();
            return string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase);
        }

        Console.Write($"Xác nhận tắt {targetName} ({count} tiến trình)? (y/N): ");
        var normalAns = Console.ReadLine()?.Trim();
        return string.Equals(normalAns, "y", StringComparison.OrdinalIgnoreCase);
    }

    private static void PrintBanner()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("=== KillTask CLI — Quản lý tiến trình & Chạy ứng dụng trên CMD ===");
        Console.ResetColor();
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
Các lệnh hỗ trợ:
  list [--windowed|--important|--normal]   Liệt kê ứng dụng gom theo nhóm
  windowed                                 Chỉ hiện các ứng dụng đang mở cửa sổ
  important                                Chỉ hiện các tiến trình quan trọng (Windows)
  search <từ_khóa>                         Tìm theo tên ứng dụng, PID hoặc đường dẫn
  info <pid_hoặc_tên>                      Xem chi tiết PID con, vị trí & lý do quan trọng
  kill <pid_hoặc_tên>                      Tắt 1 PID hoặc cả nhóm ứng dụng
  run [--admin] <lệnh_hoặc_đường_dẫn>      Chạy ứng dụng giống Windows Run (vd: run notepad)
  clean scan [--files|--registry]          Quét file/folder thừa & Registry mồ côi
  clean run [--files|--registry]           Dọn file/folder thừa & Registry mồ côi
  diagnose [--hang|--conflict|--driver|--path]  Rà nguyên nhân treo & xung đột hệ thống
  lookup <từ_khóa> [--no-translate]             Tra cứu lỗi từ Microsoft Learn/Q&A & dịch Tiếng Việt
  translate <văn_bản_tiếng_Anh>                 Dịch thông báo lỗi sang Tiếng Việt
  net <ports|ip|ping|testport|firewall|vpn>     Quản trị mạng (Port, IP, Ping, Firewall, VPN)
  vault <list|delete> [từ_khóa]                 Tra cứu / xóa cấu hình & tài khoản đã ghi nhớ
  watch                                    Theo dõi thời gian thực (làm mới mỗi 2 giây)
  clear / exit                             Xóa màn hình / Thoát
""");
    }

    private static string Truncate(string value, int maxLen)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLen)
            return value;
        return value[..(maxLen - 1)] + "…";
    }

    private static string[] SplitArgs(string input)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        foreach (char c in input)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                current.Append(c);
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
            result.Add(current.ToString());

        return result.ToArray();
    }
}
