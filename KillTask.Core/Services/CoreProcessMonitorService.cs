using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using KillTask.Core.Models;

namespace KillTask.Core.Services;

public sealed class CoreProcessMonitorService
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private readonly ConcurrentDictionary<string, FileMetadata> _metadataCache =
        new(StringComparer.OrdinalIgnoreCase);

    private sealed record FileMetadata(string AppName, string CompanyName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(
        IntPtr hProcess,
        int dwFlags,
        StringBuilder lpExeName,
        ref int lpdwSize);

    public List<ProcessSnapshotGroup> CaptureSnapshot()
    {
        var processes = Process.GetProcesses();
        var grouped = new Dictionary<string, List<(Process Proc, string? ExePath, ProcessClassification Classif)>>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var proc in processes)
        {
            try
            {
                var exePath = TryGetExecutablePath(proc);
                var classification = CriticalProcessCatalog.Classify(proc.ProcessName, exePath);
                var groupKey = !string.IsNullOrWhiteSpace(exePath)
                    ? exePath
                    : $"name:{proc.ProcessName}";

                if (!grouped.TryGetValue(groupKey, out var list))
                {
                    list = new List<(Process, string?, ProcessClassification)>();
                    grouped[groupKey] = list;
                }

                list.Add((proc, exePath, classification));
            }
            catch
            {
                proc.Dispose();
            }
        }

        var result = new List<ProcessSnapshotGroup>(grouped.Count);

        foreach (var (groupKey, items) in grouped)
        {
            var first = items[0];
            var exePath = first.ExePath ?? string.Empty;
            var meta = GetOrLoadMetadata(first.Proc.ProcessName, exePath);

            var maxImportance = ImportanceLevel.Normal;
            var bestClassif = first.Classif;
            var hasVisibleWindow = false;
            var processItems = new List<ProcessItem>(items.Count);

            foreach (var (proc, itemExePath, classif) in items)
            {
                try
                {
                    var windowTitle = string.Empty;
                    var hasWindow = false;
                    try
                    {
                        hasWindow = proc.MainWindowHandle != IntPtr.Zero;
                        windowTitle = proc.MainWindowTitle ?? string.Empty;
                    }
                    catch
                    {
                        // Ignore inaccessible window handles
                    }

                    if (hasWindow || !string.IsNullOrWhiteSpace(windowTitle))
                        hasVisibleWindow = true;

                    if (classif.Level > maxImportance)
                    {
                        maxImportance = classif.Level;
                        bestClassif = classif;
                    }

                    processItems.Add(new ProcessItem
                    {
                        Pid = proc.Id,
                        ProcessName = proc.ProcessName,
                        WindowTitle = windowTitle,
                        ExecutablePath = itemExePath ?? string.Empty,
                        HasWindow = hasWindow,
                        Importance = classif.Level,
                        ImportanceBadge = classif.BadgeText,
                        ImportanceReason = classif.Reason
                    });
                }
                finally
                {
                    proc.Dispose();
                }
            }

            processItems.Sort((a, b) =>
            {
                var winCmp = b.HasWindow.CompareTo(a.HasWindow);
                return winCmp != 0 ? winCmp : a.Pid.CompareTo(b.Pid);
            });

            var directoryPath = !string.IsNullOrWhiteSpace(exePath)
                ? Path.GetDirectoryName(exePath) ?? string.Empty
                : string.Empty;

            result.Add(new ProcessSnapshotGroup
            {
                GroupKey = groupKey,
                AppName = meta.AppName,
                ExecutablePath = string.IsNullOrWhiteSpace(exePath)
                    ? "Tiến trình hệ thống / Không truy cập được đường dẫn"
                    : exePath,
                DirectoryPath = directoryPath,
                CompanyName = meta.CompanyName,
                HasVisibleWindow = hasVisibleWindow,
                Importance = bestClassif.Level,
                ImportanceBadge = bestClassif.BadgeText,
                ImportanceReason = bestClassif.Reason,
                Processes = processItems
            });
        }

        result.Sort((a, b) =>
        {
            var winCmp = b.HasVisibleWindow.CompareTo(a.HasVisibleWindow);
            if (winCmp != 0) return winCmp;
            return string.Compare(a.AppName, b.AppName, StringComparison.CurrentCultureIgnoreCase);
        });

        return result;
    }

    public (bool Success, string ErrorMessage) KillProcess(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.Kill(entireProcessTree: false);
            return (true, string.Empty);
        }
        catch (ArgumentException)
        {
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (int KilledCount, int FailedCount, string? LastError) KillGroup(IEnumerable<int> pids)
    {
        int killed = 0;
        int failed = 0;
        string? lastError = null;

        foreach (var pid in pids.ToList())
        {
            var (ok, err) = KillProcess(pid);
            if (ok)
                killed++;
            else
            {
                failed++;
                lastError = err;
            }
        }

        return (killed, failed, lastError);
    }

    public static (bool Success, string ErrorMessage) RunApplication(string commandLine, bool runAsAdmin = false)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return (false, "Vui lòng nhập tên ứng dụng, lệnh hoặc đường dẫn.");

        var trimmed = commandLine.Trim();
        var (fileName, arguments) = ParseCommandLine(trimmed);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true
            };

            if (runAsAdmin)
                psi.Verb = "runas";

            Process.Start(psi);
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static (string FileName, string Arguments) ParseCommandLine(string trimmed)
    {
        // Quoted executable path: "C:\Path With Spaces\app.exe" --arg1
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                var file = trimmed[1..endQuote];
                var args = trimmed[(endQuote + 1)..].TrimStart();
                return (file, args);
            }
        }

        // Direct existing file, directory, or URI scheme (e.g. https://..., ms-settings:...)
        if (File.Exists(trimmed) || Directory.Exists(trimmed) || trimmed.Contains("://", StringComparison.Ordinal))
            return (trimmed, string.Empty);

        var firstSpace = trimmed.IndexOf(' ');
        if (firstSpace > 0)
        {
            var file = trimmed[..firstSpace];
            var args = trimmed[(firstSpace + 1)..].TrimStart();
            return (file, args);
        }

        return (trimmed, string.Empty);
    }

    private FileMetadata GetOrLoadMetadata(string processName, string exePath)
    {
        var cacheKey = !string.IsNullOrWhiteSpace(exePath) ? exePath : $"name:{processName}";
        return _metadataCache.GetOrAdd(cacheKey, _ => LoadMetadata(processName, exePath));
    }

    private static FileMetadata LoadMetadata(string processName, string exePath)
    {
        string appName = processName;
        string company = string.Empty;

        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(info.FileDescription))
                    appName = info.FileDescription.Trim();
                else if (!string.IsNullOrWhiteSpace(info.ProductName))
                    appName = info.ProductName.Trim();

                company = info.CompanyName?.Trim() ?? string.Empty;
            }
            catch
            {
                // Fallback to processName
            }
        }

        if (string.IsNullOrWhiteSpace(appName))
            appName = processName;

        return new FileMetadata(appName, company);
    }

    private static string? TryGetExecutablePath(Process proc)
    {
        if (proc.Id is 0 or 4)
            return null;

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, proc.Id);
            if (handle != IntPtr.Zero)
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(handle, 0, sb, ref size))
                    return sb.ToString();
            }
        }
        catch
        {
            // Ignore
        }
        finally
        {
            if (handle != IntPtr.Zero)
                CloseHandle(handle);
        }

        try
        {
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }
}
