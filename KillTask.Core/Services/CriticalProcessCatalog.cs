using System.IO;
using KillTask.Core.Models;

namespace KillTask.Core.Services;

public sealed record ProcessClassification(
    ImportanceLevel Level,
    string BadgeText,
    string Reason);

public static class CriticalProcessCatalog
{
    private static readonly Dictionary<string, ProcessClassification> KnownProcesses =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Tuyệt đối không được tắt (MustNotKill)
            ["system"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Nhân hệ điều hành Windows (Kernel). Tắt tiến trình này sẽ gây lỗi màn hình xanh (BSOD) ngay lập tức."),
            ["idle"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Tiến trình nhàn rỗi của hệ thống, quản lý thời gian rảnh của CPU."),
            ["registry"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Quản lý cơ sở dữ liệu Registry của Windows trong bộ nhớ."),
            ["memory compression"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Quản lý nén bộ nhớ RAM của Windows để tối ưu hiệu năng."),
            ["smss"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Session Manager Subsystem — khởi tạo phiên làm việc Windows. Tắt sẽ làm treo hoặc sập hệ thống."),
            ["csrss"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Client Server Runtime Process — tiến trình cốt lõi điều khiển đồ họa và hệ thống con Win32. Tắt sẽ gây BSOD."),
            ["wininit"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Windows Start-Up Application — khởi chạy các dịch vụ nền quan trọng. Tắt sẽ gây BSOD."),
            ["services"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Service Control Manager — quản lý toàn bộ Windows Services. Tắt sẽ làm sập hệ thống."),
            ["lsass"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Local Security Authority Subsystem — xác thực đăng nhập và bảo mật Windows. Tắt sẽ buộc khởi động lại máy."),
            ["lsaiso"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Credential Guard / LSA Isolated — bảo vệ thông tin xác thực hệ thống."),
            ["winlogon"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Quản lý đăng nhập, khóa màn hình và tổ hợp Ctrl+Alt+Del. Tắt sẽ đăng xuất hoặc sập phiên làm việc."),
            ["dwm"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Desktop Window Manager — hiển thị toàn bộ giao diện cửa sổ Windows. Tắt sẽ làm đen/lỗi màn hình."),
            ["svchost"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Service Host — chạy nhiều dịch vụ hệ thống (mạng, âm thanh, Windows Update). Tắt có thể mất mạng hoặc sập máy."),
            ["fontdrvhost"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Usermode Font Driver Host — xử lý phông chữ hệ thống an toàn."),
            ["sihost"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Shell Infrastructure Host — điều khiển các thành phần giao diện nền của Windows."),
            ["taskhostw"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Host Process for Windows Tasks — chạy các tác vụ nền theo lịch của hệ thống."),
            ["ctfmon"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "CTF Loader — quản lý bộ gõ tiếng Việt/ngôn ngữ và nhập liệu văn bản."),
            ["audiodg"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Windows Audio Device Graph Isolation — xử lý âm thanh hệ thống. Tắt sẽ mất tiếng."),
            ["spoolsv"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Print Spooler — dịch vụ quản lý máy in và hàng đợi in."),
            ["securityhealthservice"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Windows Security Health Service — bảo vệ thời gian thực của Windows Defender."),
            ["msmpeng"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Microsoft Defender Antivirus — tiến trình diệt virus mặc định bảo vệ máy tính."),
            ["nissrv"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Microsoft Defender Network Inspection — giám sát an toàn kết nối mạng."),
            ["dashost"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Device Association Framework Provider Host — kết nối thiết bị ngoại vi, Bluetooth."),
            ["sppsvc"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Software Protection Platform Service — quản lý bản quyền Windows và Office."),
            ["wudfhost"] = new(ImportanceLevel.MustNotKill, "Không được tắt",
                "Windows Driver Foundation — chạy các driver thiết bị ở chế độ người dùng."),

            // Không nên tắt (ShouldNotKill)
            ["explorer"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Windows Explorer — quản lý màn hình Desktop, thanh Taskbar và trình duyệt tệp. Tắt sẽ làm mất thanh Taskbar."),
            ["searchhost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Windows Search — cung cấp chức năng tìm kiếm trên thanh Taskbar và Start Menu."),
            ["searchindexer"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Windows Search Indexer — lập chỉ mục tệp tin để tìm kiếm nhanh."),
            ["startmenuexperiencehost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Quản lý giao diện Start Menu của Windows."),
            ["shellexperiencehost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Quản lý thông báo (Action Center), lịch, âm lượng trên thanh Taskbar."),
            ["textinputhost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Windows Input Experience — quản lý bàn phím ảo, bảng emoji và bộ gõ hiện đại."),
            ["runtimebroker"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Quản lý quyền truy cập (camera, micro, vị trí) cho các ứng dụng Windows Store/UWP."),
            ["applicationframehost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Khung cửa sổ cho các ứng dụng Windows hiện đại (UWP như Settings, Calculator)."),
            ["conhost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Console Window Host — hỗ trợ cửa sổ dòng lệnh CMD/PowerShell đang chạy."),
            ["dllhost"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "COM Surrogate — tiến trình trung gian cho các thành phần hệ thống và trình xem ảnh."),
            ["wmiprvse"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "WMI Provider Host — cung cấp thông tin phần cứng và hệ thống cho các ứng dụng quản trị."),
            ["smartscreen"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Windows Defender SmartScreen — cảnh báo tệp tải về hoặc ứng dụng không an toàn."),
            ["lockapp"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Quản lý giao diện màn hình khóa Windows."),
            ["nvcontainer"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "NVIDIA Container — dịch vụ điều khiển card đồ họa NVIDIA."),
            ["nvdisplay.container"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "NVIDIA Display Container — quản lý hiển thị và driver màn hình NVIDIA."),
            ["rtkauduservice64"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Realtek Audio Universal Service — dịch vụ âm thanh Realtek."),
            ["taskmgr"] = new(ImportanceLevel.ShouldNotKill, "Không nên tắt",
                "Windows Task Manager — trình quản lý tác vụ mặc định của Windows."),
        };

    public static ProcessClassification Classify(string processName, string? executablePath)
    {
        var normalized = NormalizeName(processName);
        if (KnownProcesses.TryGetValue(normalized, out var known))
            return known;

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(windowsDir))
            {
                var system32 = Path.Combine(windowsDir, "System32");
                var sysWow64 = Path.Combine(windowsDir, "SysWOW64");
                var systemApps = Path.Combine(windowsDir, "SystemApps");
                var immersive = Path.Combine(windowsDir, "ImmersiveControlPanel");

                if (IsUnderDirectory(executablePath, system32) ||
                    IsUnderDirectory(executablePath, sysWow64) ||
                    IsUnderDirectory(executablePath, systemApps) ||
                    IsUnderDirectory(executablePath, immersive))
                {
                    return new ProcessClassification(
                        ImportanceLevel.ShouldNotKill,
                        "Không nên tắt",
                        "Thành phần hệ thống nằm trong thư mục Windows. Tắt có thể làm gián đoạn chức năng hệ điều hành.");
                }
            }
        }

        return new ProcessClassification(
            ImportanceLevel.Normal,
            "Bình thường",
            "Ứng dụng hoặc tiến trình thông thường của người dùng, có thể tắt an toàn khi không sử dụng.");
    }

    private static string NormalizeName(string processName)
    {
        var trimmed = processName.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    private static bool IsUnderDirectory(string filePath, string directoryPath)
    {
        var fullFile = filePath.TrimEnd(Path.DirectorySeparatorChar);
        var fullDir = directoryPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return fullFile.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
    }
}
