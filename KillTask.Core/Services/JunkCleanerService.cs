using System.Diagnostics;
using System.IO;
using KillTask.Core.Models;
using Microsoft.Win32;

namespace KillTask.Core.Services;

public sealed class JunkCleanerService
{
    private static readonly HashSet<string> SystemRunners = new(StringComparer.OrdinalIgnoreCase)
    {
        "msiexec", "msiexec.exe", "rundll32", "rundll32.exe", "cmd", "cmd.exe",
        "powershell", "powershell.exe", "pwsh", "pwsh.exe", "explorer", "explorer.exe",
        "regsvr32", "regsvr32.exe", "wscript", "wscript.exe", "cscript", "cscript.exe",
        "schtasks", "schtasks.exe"
    };

    private static readonly HashSet<string> ProtectedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "WindowsApps", "Packages", "Temp", "Tmp", "CrashDumps",
        "D3DSCache", "ConnectedDevicesPlatform", "Programs", "Common Files", "System32",
        "SysWOW64", "Windows Defender", "Windows Mail", "Windows Media Player",
        "Windows NT", "Windows Photo Viewer", "Windows Sidebar", "WindowsPowerShell",
        "PowerShell", "Reference Assemblies", "MSBuild", "ModifiableWindowsApps",
        "Uninstall Information", "Package Cache", "Microsoft.NET", "dotnet", "NuGet",
        "pip", "npm", "npm-cache", "Yarn", "Google", "Mozilla", "Adobe", "NVIDIA",
        "NVIDIA Corporation", "Intel", "AMD", "Realtek", "Comms", "Diagnostics",
        "ElevatedDiagnostics", "FontCache", "History", "IconCache", "Low", "Publishers",
        "VirtualStore", "SquirrelTemp", "CEF", "Cache", "Application Data", "Local Settings"
    };

    public async Task<JunkScanResult> ScanAsync(CancellationToken ct = default)
    {
        return await Task.Run(() => ScanInternal(ct), ct);
    }

    public JunkCleanResult Clean(
        IEnumerable<JunkItem> selectedItems,
        IProgress<(int Done, int Total, string Current)>? progress = null)
    {
        var items = selectedItems.ToList();
        var result = new JunkCleanResult();
        int total = items.Count;

        for (int i = 0; i < total; i++)
        {
            var item = items[i];
            progress?.Report((i + 1, total, item.Name));

            if (item.Category == JunkCategory.OrphanRegistry)
            {
                if (TryDeleteRegistryItem(item, out var regErr, out var needsAdmin))
                {
                    result.CleanedCount++;
                    result.CleanedItemIds.Add(item.Id);
                }
                else
                {
                    result.FailedCount++;
                    if (needsAdmin) result.NeedsAdmin = true;
                    if (!string.IsNullOrEmpty(regErr))
                        result.Errors.Add($"{item.Name}: {regErr}");
                }
            }
            else
            {
                if (TryDeleteFileOrFolder(item.TargetPath, out var fsErr, out var needsAdmin, out var partialFreed))
                {
                    result.CleanedCount++;
                    result.CleanedItemIds.Add(item.Id);
                    result.FreedBytes += item.SizeBytes > 0 ? item.SizeBytes : partialFreed;
                }
                else
                {
                    result.FailedCount++;
                    result.FreedBytes += partialFreed;
                    if (needsAdmin) result.NeedsAdmin = true;
                    if (!string.IsNullOrEmpty(fsErr))
                        result.Errors.Add($"{item.Name}: {fsErr}");
                }
            }
        }

        return result;
    }

    private JunkScanResult ScanInternal(CancellationToken ct)
    {
        var items = new List<JunkItem>();
        var activeTokens = CollectActiveAppTokens();
        var orphanedAppNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Scan orphaned Registry entries
        ScanUninstallKeys(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", items, orphanedAppNames, ct);
        ScanUninstallKeys(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", items, orphanedAppNames, ct);
        ScanUninstallKeys(Registry.LocalMachine, "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", items, orphanedAppNames, ct);

        ScanAppPaths(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", items, ct);
        ScanAppPaths(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", items, ct);

        ScanStartupRunKeys(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", items, ct);
        ScanStartupRunKeys(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", items, ct);

        ScanPathNamedValues(
            Registry.CurrentUser,
            "HKCU",
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache",
            "MuiCache (lịch sử ứng dụng cũ)",
            [".FriendlyAppName", ".ApplicationCompany"],
            items,
            ct);

        ScanPathNamedValues(
            Registry.CurrentUser,
            "HKCU",
            @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store",
            "AppCompat Store (lịch sử tương thích)",
            [],
            items,
            ct);

        ScanUserApplications(items, ct);

        // 2. Scan Temp files
        ScanTempDirectory(Path.GetTempPath(), "Tệp tạm người dùng (%TEMP%)", items, ct);

        var winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
        ScanTempDirectory(winTemp, "Tệp tạm hệ thống (Windows\\Temp)", items, ct);

        // 3. Scan empty & orphaned app folders in AppData / ProgramData
        var appDataLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appDataRoaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        ScanAppFolders(appDataLocal, activeTokens, orphanedAppNames, items, ct);
        ScanAppFolders(appDataRoaming, activeTokens, orphanedAppNames, items, ct);
        ScanAppFolders(programData, activeTokens, orphanedAppNames, items, ct);

        return new JunkScanResult { Items = items };
    }

    private static HashSet<string> CollectActiveAppTokens()
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                    tokens.Add(proc.ProcessName);
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        void CollectFromUninstall(RegistryKey root, string subPath)
        {
            try
            {
                using var key = root.OpenSubKey(subPath);
                if (key == null) return;
                foreach (var name in key.GetSubKeyNames())
                {
                    using var sub = key.OpenSubKey(name);
                    if (sub == null) continue;

                    var installLoc = sub.GetValue("InstallLocation")?.ToString();
                    var iconPath = ExtractExecutablePath(sub.GetValue("DisplayIcon")?.ToString());
                    var uninstallPath = ExtractExecutablePath(sub.GetValue("UninstallString")?.ToString());

                    bool exists = (!string.IsNullOrEmpty(installLoc) && Directory.Exists(installLoc)) ||
                                  (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath)) ||
                                  (!string.IsNullOrEmpty(uninstallPath) && File.Exists(uninstallPath));

                    if (exists)
                    {
                        var disp = sub.GetValue("DisplayName")?.ToString();
                        var pub = sub.GetValue("Publisher")?.ToString();
                        if (!string.IsNullOrWhiteSpace(disp)) tokens.Add(disp.Trim());
                        if (!string.IsNullOrWhiteSpace(pub)) tokens.Add(pub.Trim());
                        if (!string.IsNullOrWhiteSpace(installLoc))
                        {
                            var dirName = Path.GetFileName(installLoc.TrimEnd(Path.DirectorySeparatorChar));
                            if (!string.IsNullOrWhiteSpace(dirName)) tokens.Add(dirName);
                        }
                    }
                }
            }
            catch { }
        }

        CollectFromUninstall(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        CollectFromUninstall(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        CollectFromUninstall(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");

        return tokens;
    }

    private static void ScanUninstallKeys(
        RegistryKey root,
        string hiveName,
        string basePath,
        List<JunkItem> items,
        HashSet<string> orphanedAppNames,
        CancellationToken ct)
    {
        try
        {
            using var baseKey = root.OpenSubKey(basePath);
            if (baseKey == null) return;

            foreach (var subName in baseKey.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                using var sub = baseKey.OpenSubKey(subName);
                if (sub == null) continue;

                if (sub.GetValue("SystemComponent") is int sysComp && sysComp == 1)
                    continue;
                if (sub.GetValue("ParentKeyName") != null || sub.GetValue("ReleaseType") != null)
                    continue;

                var displayName = sub.GetValue("DisplayName")?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                    continue;

                var installLoc = NormalizeDirPath(sub.GetValue("InstallLocation")?.ToString());
                var displayIcon = ExtractExecutablePath(sub.GetValue("DisplayIcon")?.ToString());
                var uninstallExe = ExtractExecutablePath(sub.GetValue("UninstallString")?.ToString());

                // Only evaluate if at least one explicit local path is recorded
                var checkedPaths = new List<string>();
                if (!string.IsNullOrEmpty(installLoc)) checkedPaths.Add(installLoc);
                if (!string.IsNullOrEmpty(displayIcon)) checkedPaths.Add(displayIcon);
                if (!string.IsNullOrEmpty(uninstallExe)) checkedPaths.Add(uninstallExe);

                if (checkedPaths.Count == 0)
                    continue;

                bool anyExists = (!string.IsNullOrEmpty(installLoc) && Directory.Exists(installLoc)) ||
                                 (!string.IsNullOrEmpty(displayIcon) && File.Exists(displayIcon)) ||
                                 (!string.IsNullOrEmpty(uninstallExe) && File.Exists(uninstallExe));

                if (!anyExists)
                {
                    orphanedAppNames.Add(displayName);
                    var subKeyPath = $@"{basePath}\{subName}";
                    items.Add(new JunkItem
                    {
                        Category = JunkCategory.OrphanRegistry,
                        CategoryLabel = "Registry thừa",
                        AppGroup = displayName,
                        AppGroupHint = "Ứng dụng đã gỡ cài đặt (còn khóa Uninstall)",
                        Name = $"Mục gỡ cài đặt: {displayName}",
                        TargetPath = $@"{hiveName}\{subKeyPath}",
                        Reason = $"Ứng dụng đã bị xóa nhưng khóa Uninstall vẫn trỏ tới đường dẫn không còn tồn tại ({checkedPaths[0]}).",
                        RegistryHive = hiveName,
                        RegistrySubKey = subKeyPath,
                        DeleteWholeKey = true
                    });
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static void ScanAppPaths(
        RegistryKey root,
        string hiveName,
        string basePath,
        List<JunkItem> items,
        CancellationToken ct)
    {
        try
        {
            using var baseKey = root.OpenSubKey(basePath);
            if (baseKey == null) return;

            foreach (var subName in baseKey.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                using var sub = baseKey.OpenSubKey(subName);
                if (sub == null) continue;

                var exePath = ExtractExecutablePath(sub.GetValue(null)?.ToString());
                if (string.IsNullOrEmpty(exePath) || File.Exists(exePath))
                    continue;

                var subKeyPath = $@"{basePath}\{subName}";
                var appGroup = ResolveAppGroupFromPath(exePath, Path.GetFileNameWithoutExtension(subName));
                items.Add(new JunkItem
                {
                    Category = JunkCategory.OrphanRegistry,
                    CategoryLabel = "Registry thừa",
                    AppGroup = appGroup,
                    AppGroupHint = "Xác định từ đường dẫn tệp thực thi",
                    Name = $"App Path: {subName}",
                    TargetPath = $@"{hiveName}\{subKeyPath}",
                    Reason = $"Đường dẫn chạy nhanh trỏ tới tệp không còn tồn tại: {exePath}",
                    RegistryHive = hiveName,
                    RegistrySubKey = subKeyPath,
                    DeleteWholeKey = true
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static void ScanStartupRunKeys(
        RegistryKey root,
        string hiveName,
        string subPath,
        List<JunkItem> items,
        CancellationToken ct)
    {
        try
        {
            using var key = root.OpenSubKey(subPath);
            if (key == null) return;

            foreach (var valueName in key.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(valueName)) continue;

                var raw = key.GetValue(valueName)?.ToString();
                var exePath = ExtractExecutablePath(raw);
                if (string.IsNullOrEmpty(exePath) || File.Exists(exePath))
                    continue;

                var appGroup = ResolveAppGroupFromPath(exePath, valueName);
                items.Add(new JunkItem
                {
                    Category = JunkCategory.OrphanRegistry,
                    CategoryLabel = "Registry thừa",
                    AppGroup = appGroup,
                    AppGroupHint = "Xác định từ mục khởi động cùng Windows",
                    Name = $"Khởi động cùng Windows: {valueName}",
                    TargetPath = $@"{hiveName}\{subPath} -> {valueName}",
                    Reason = $"Mục khởi động trỏ tới tệp đã bị xóa: {exePath}",
                    RegistryHive = hiveName,
                    RegistrySubKey = subPath,
                    RegistryValueName = valueName,
                    DeleteWholeKey = false
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static void ScanPathNamedValues(
        RegistryKey root,
        string hiveName,
        string subPath,
        string labelPrefix,
        string[] suffixesToStrip,
        List<JunkItem> items,
        CancellationToken ct)
    {
        try
        {
            using var key = root.OpenSubKey(subPath);
            if (key == null) return;

            foreach (var valueName in key.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(valueName)) continue;

                var candidate = valueName;
                foreach (var suffix in suffixesToStrip)
                {
                    if (candidate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        candidate = candidate[..^suffix.Length];
                        break;
                    }
                }

                if (!IsAbsoluteLocalFilePath(candidate))
                    continue;

                if (File.Exists(candidate))
                    continue;

                var fileName = Path.GetFileName(candidate);
                var appGroup = ResolveAppGroupFromPath(candidate, Path.GetFileNameWithoutExtension(candidate));
                items.Add(new JunkItem
                {
                    Category = JunkCategory.OrphanRegistry,
                    CategoryLabel = "Registry thừa",
                    AppGroup = appGroup,
                    AppGroupHint = "Xác định từ đường dẫn ứng dụng cũ",
                    Name = $"{labelPrefix}: {fileName}",
                    TargetPath = $@"{hiveName}\{subPath} -> {valueName}",
                    Reason = $"Dấu vết ứng dụng cũ không còn trên ổ đĩa: {candidate}",
                    RegistryHive = hiveName,
                    RegistrySubKey = subPath,
                    RegistryValueName = valueName,
                    DeleteWholeKey = false
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static void ScanUserApplications(List<JunkItem> items, CancellationToken ct)
    {
        const string basePath = @"Software\Classes\Applications";
        try
        {
            using var baseKey = Registry.CurrentUser.OpenSubKey(basePath);
            if (baseKey == null) return;

            foreach (var appKeyName in baseKey.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                var cmdSubPath = $@"{basePath}\{appKeyName}\shell\open\command";
                using var cmdKey = Registry.CurrentUser.OpenSubKey(cmdSubPath);
                if (cmdKey == null) continue;

                var exePath = ExtractExecutablePath(cmdKey.GetValue(null)?.ToString());
                if (string.IsNullOrEmpty(exePath) || File.Exists(exePath))
                    continue;

                var fullSubKey = $@"{basePath}\{appKeyName}";
                var appGroup = ResolveAppGroupFromPath(exePath, Path.GetFileNameWithoutExtension(appKeyName));
                items.Add(new JunkItem
                {
                    Category = JunkCategory.OrphanRegistry,
                    CategoryLabel = "Registry thừa",
                    AppGroup = appGroup,
                    AppGroupHint = "Xác định từ liên kết mở tệp",
                    Name = $"Liên kết ứng dụng: {appKeyName}",
                    TargetPath = $@"HKCU\{fullSubKey}",
                    Reason = $"Đăng ký mở tệp trỏ tới chương trình đã bị xóa: {exePath}",
                    RegistryHive = "HKCU",
                    RegistrySubKey = fullSubKey,
                    DeleteWholeKey = true
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static void ScanTempDirectory(string dirPath, string label, List<JunkItem> items, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath))
            return;

        var cutoff = DateTime.UtcNow.AddHours(-1);

        try
        {
            foreach (var file in Directory.EnumerateFiles(dirPath))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.LastWriteTimeUtc > cutoff)
                        continue;

                    var (tempGroup, tempHint) = ResolveTempAppGroup(fi.Name, label);
                    items.Add(new JunkItem
                    {
                        Category = JunkCategory.TempFiles,
                        CategoryLabel = "Tệp tạm",
                        AppGroup = tempGroup,
                        AppGroupHint = tempHint,
                        Name = fi.Name,
                        TargetPath = fi.FullName,
                        Reason = $"{label} — tệp tạm cũ có thể xóa an toàn.",
                        SizeBytes = fi.Length
                    });
                }
                catch { }
            }

            foreach (var dir in Directory.EnumerateDirectories(dirPath))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var di = new DirectoryInfo(dir);
                    if (di.LastWriteTimeUtc > cutoff)
                        continue;

                    long size = CalculateDirectorySizeSafe(di.FullName, ct);
                    var (tempGroup, tempHint) = ResolveTempAppGroup(di.Name, label);
                    items.Add(new JunkItem
                    {
                        Category = JunkCategory.TempFiles,
                        CategoryLabel = "Tệp tạm",
                        AppGroup = tempGroup,
                        AppGroupHint = tempHint,
                        Name = di.Name,
                        TargetPath = di.FullName,
                        Reason = $"{label} — thư mục tạm cũ có thể xóa an toàn.",
                        SizeBytes = size
                    });
                }
                catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static void ScanAppFolders(
        string rootDir,
        HashSet<string> activeTokens,
        HashSet<string> orphanedAppNames,
        List<JunkItem> items,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            return;

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(rootDir))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var di = new DirectoryInfo(dir);
                    if ((di.Attributes & FileAttributes.Hidden) != 0 ||
                        (di.Attributes & FileAttributes.System) != 0)
                        continue;

                    if (ProtectedFolderNames.Contains(di.Name))
                        continue;

                    if (IsDirectoryEmptyRecursive(di.FullName))
                    {
                        items.Add(new JunkItem
                        {
                            Category = JunkCategory.EmptyFolder,
                            CategoryLabel = "Thư mục rỗng",
                            AppGroup = di.Name,
                            AppGroupHint = $"Thư mục rỗng trong {Path.GetFileName(rootDir)}",
                            Name = di.Name,
                            TargetPath = di.FullName,
                            Reason = $"Thư mục rỗng không chứa dữ liệu trong {Path.GetFileName(rootDir)}.",
                            SizeBytes = 0
                        });
                        continue;
                    }

                    bool isActive = activeTokens.Any(t =>
                        t.Equals(di.Name, StringComparison.OrdinalIgnoreCase) ||
                        t.Contains(di.Name, StringComparison.OrdinalIgnoreCase) ||
                        di.Name.Contains(t, StringComparison.OrdinalIgnoreCase));

                    if (isActive)
                        continue;

                    var matchedOrphan = orphanedAppNames.FirstOrDefault(o =>
                        o.Equals(di.Name, StringComparison.OrdinalIgnoreCase) ||
                        o.Contains(di.Name, StringComparison.OrdinalIgnoreCase));

                    if (matchedOrphan != null)
                    {
                        long size = CalculateDirectorySizeSafe(di.FullName, ct);
                        items.Add(new JunkItem
                        {
                            Category = JunkCategory.OrphanFolder,
                            CategoryLabel = "Thư mục thừa",
                            AppGroup = matchedOrphan,
                            AppGroupHint = $"Thư mục dữ liệu còn sót trong {Path.GetFileName(rootDir)}",
                            Name = di.Name,
                            TargetPath = di.FullName,
                            Reason = $"Thư mục còn sót lại của ứng dụng đã gỡ bỏ trong {Path.GetFileName(rootDir)}.",
                            SizeBytes = size
                        });
                    }
                }
                catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static bool TryDeleteRegistryItem(JunkItem item, out string error, out bool needsAdmin)
    {
        error = string.Empty;
        needsAdmin = false;
        if (string.IsNullOrEmpty(item.RegistryHive) || string.IsNullOrEmpty(item.RegistrySubKey))
        {
            error = "Thiếu thông tin khóa Registry.";
            return false;
        }

        try
        {
            var root = item.RegistryHive.Equals("HKLM", StringComparison.OrdinalIgnoreCase)
                ? Registry.LocalMachine
                : Registry.CurrentUser;

            if (item.DeleteWholeKey)
            {
                root.DeleteSubKeyTree(item.RegistrySubKey, throwOnMissingSubKey: false);
                return true;
            }

            if (!string.IsNullOrEmpty(item.RegistryValueName))
            {
                using var key = root.OpenSubKey(item.RegistrySubKey, writable: true);
                key?.DeleteValue(item.RegistryValueName, throwOnMissingValue: false);
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            needsAdmin = true;
            error = "Cần quyền Administrator để xóa khóa hệ thống (HKLM).";
            return false;
        }
        catch (System.Security.SecurityException)
        {
            needsAdmin = true;
            error = "Cần quyền Administrator để xóa khóa hệ thống (HKLM).";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryDeleteFileOrFolder(string path, out string error, out bool needsAdmin, out long freedBytes)
    {
        error = string.Empty;
        needsAdmin = false;
        freedBytes = 0;

        try
        {
            if (File.Exists(path))
            {
                var len = new FileInfo(path).Length;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                freedBytes = len;
                return true;
            }

            if (Directory.Exists(path))
            {
                return TryDeleteDirectoryBestEffort(path, out error, out needsAdmin, out freedBytes);
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            needsAdmin = true;
            error = "Không đủ quyền hoặc tệp đang được sử dụng.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryDeleteDirectoryBestEffort(string dirPath, out string error, out bool needsAdmin, out long freedBytes)
    {
        error = string.Empty;
        needsAdmin = false;
        freedBytes = 0;
        bool allDeleted = true;

        try
        {
            foreach (var file in Directory.EnumerateFiles(dirPath))
            {
                try
                {
                    var len = new FileInfo(file).Length;
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                    freedBytes += len;
                }
                catch (UnauthorizedAccessException)
                {
                    allDeleted = false;
                    needsAdmin = true;
                    error = "Một số tệp bên trong cần quyền Administrator hoặc đang bị khóa.";
                }
                catch (Exception ex)
                {
                    allDeleted = false;
                    error = ex.Message;
                }
            }

            foreach (var sub in Directory.EnumerateDirectories(dirPath))
            {
                if (!TryDeleteDirectoryBestEffort(sub, out var subErr, out var subAdmin, out var subFreed))
                {
                    allDeleted = false;
                    if (subAdmin) needsAdmin = true;
                    if (string.IsNullOrEmpty(error)) error = subErr;
                }
                freedBytes += subFreed;
            }

            if (allDeleted)
            {
                Directory.Delete(dirPath, recursive: false);
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            needsAdmin = true;
            error = "Cần quyền Administrator hoặc thư mục đang được sử dụng.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        return false;
    }

    private static bool IsDirectoryEmptyRecursive(string path)
    {
        try
        {
            if (Directory.EnumerateFiles(path).Any())
                return false;

            foreach (var sub in Directory.EnumerateDirectories(path))
            {
                if (!IsDirectoryEmptyRecursive(sub))
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static long CalculateDirectorySizeSafe(string path, CancellationToken ct)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return total;
    }

    private static string? NormalizeDirPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
        return IsAbsoluteLocalFilePath(expanded) ? expanded.TrimEnd(Path.DirectorySeparatorChar) : null;
    }

    private static string? ExtractExecutablePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = Environment.ExpandEnvironmentVariables(raw.Trim());

        string candidate;
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote <= 1) return null;
            candidate = trimmed[1..endQuote];
        }
        else
        {
            var commaIdx = trimmed.IndexOf(',');
            if (commaIdx > 0 && trimmed[(commaIdx + 1)..].All(c => char.IsDigit(c) || c == '-' || c == ' '))
                trimmed = trimmed[..commaIdx];

            var exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                candidate = trimmed[..(exeIdx + 4)];
            }
            else
            {
                var spaceIdx = trimmed.IndexOf(' ');
                candidate = spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
            }
        }

        candidate = candidate.Trim().Trim('"');
        var fileName = Path.GetFileName(candidate);
        if (SystemRunners.Contains(fileName))
            return null;

        return IsAbsoluteLocalFilePath(candidate) ? candidate : null;
    }

    private static bool IsAbsoluteLocalFilePath(string path)
    {
        return path.Length >= 3 &&
               char.IsLetter(path[0]) &&
               path[1] == ':' &&
               (path[2] == '\\' || path[2] == '/');
    }

    private static string ResolveAppGroupFromPath(string? filePath, string fallback)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return string.IsNullOrWhiteSpace(fallback) ? "Không xác định" : fallback;

        var parts = filePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        string[] anchors = ["Program Files", "Program Files (x86)", "Programs", "Local", "Roaming", "ProgramData"];

        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (anchors.Contains(parts[i], StringComparer.OrdinalIgnoreCase))
            {
                if (i + 1 < parts.Length - 1)
                {
                    var candidate = parts[i + 1];
                    if (!candidate.Equals("Temp", StringComparison.OrdinalIgnoreCase))
                        return candidate;
                }
            }
        }

        var exeName = Path.GetFileNameWithoutExtension(filePath);
        if (!string.IsNullOrWhiteSpace(exeName))
            return exeName;

        return string.IsNullOrWhiteSpace(fallback) ? "Không xác định" : fallback;
    }

    private static (string GroupName, string Hint) ResolveTempAppGroup(string entryName, string defaultLabel)
    {
        if (entryName.StartsWith("scoped_dir", StringComparison.OrdinalIgnoreCase) ||
            entryName.Contains("chrome", StringComparison.OrdinalIgnoreCase))
            return ("Google Chrome / Chromium (Tệp tạm)", "Tệp tạm trình duyệt Chromium");

        if (entryName.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
            entryName.Contains("edge_", StringComparison.OrdinalIgnoreCase))
            return ("Microsoft Edge (Tệp tạm)", "Tệp tạm trình duyệt Edge");

        if (entryName.Contains("vscode", StringComparison.OrdinalIgnoreCase))
            return ("Visual Studio Code (Tệp tạm)", "Tệp tạm VS Code");

        if (entryName.Contains("nuget", StringComparison.OrdinalIgnoreCase) ||
            entryName.Contains("dotnet", StringComparison.OrdinalIgnoreCase) ||
            entryName.Contains("msbuild", StringComparison.OrdinalIgnoreCase))
            return (".NET / NuGet (Tệp tạm)", "Tệp tạm biên dịch .NET");

        if (entryName.StartsWith("npm-", StringComparison.OrdinalIgnoreCase))
            return ("Node.js / npm (Tệp tạm)", "Tệp tạm gói npm");

        if (entryName.StartsWith("pip-", StringComparison.OrdinalIgnoreCase))
            return ("Python / pip (Tệp tạm)", "Tệp tạm gói Python");

        if (entryName.Contains("zalo", StringComparison.OrdinalIgnoreCase))
            return ("Zalo (Tệp tạm)", "Tệp tạm ứng dụng Zalo");

        if (entryName.Contains("jetbrains", StringComparison.OrdinalIgnoreCase))
            return ("JetBrains (Tệp tạm)", "Tệp tạm JetBrains IDE");

        if (entryName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
            entryName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            return (defaultLabel, "Tệp tạm & nhật ký cũ");

        return (defaultLabel, "Tệp/thư mục tạm hệ thống");
    }
}
