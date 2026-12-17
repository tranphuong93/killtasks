using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KillTask.Core.Models;
using KillTask.Core.Services;

namespace KillTask.Services;

public sealed class ProcessMonitorService
{
    private readonly CoreProcessMonitorService _core = new();
    private readonly ConcurrentDictionary<string, ImageSource?> _iconCache =
        new(StringComparer.OrdinalIgnoreCase);

    public List<ProcessSnapshotGroup> CaptureSnapshot() => _core.CaptureSnapshot();

    public (bool Success, string ErrorMessage) KillProcess(int pid) => _core.KillProcess(pid);

    public (int KilledCount, int FailedCount, string? LastError) KillGroup(IEnumerable<int> pids) =>
        _core.KillGroup(pids);

    public ImageSource? GetIcon(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return null;

        return _iconCache.GetOrAdd(executablePath, LoadIcon);
    }

    private static ImageSource? LoadIcon(string exePath)
    {
        if (!File.Exists(exePath))
            return null;

        try
        {
            using var sysIcon = Icon.ExtractAssociatedIcon(exePath);
            if (sysIcon != null)
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                    sysIcon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(24, 24));
                bmp.Freeze();
                return bmp;
            }
        }
        catch
        {
            // Ignore icon extraction errors
        }

        return null;
    }
}
