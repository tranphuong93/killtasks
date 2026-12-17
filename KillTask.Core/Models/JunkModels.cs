namespace KillTask.Core.Models;

public enum JunkCategory
{
    TempFiles = 0,
    OrphanFolder = 1,
    EmptyFolder = 2,
    OrphanRegistry = 3
}

public sealed class JunkItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public JunkCategory Category { get; init; }
    public string CategoryLabel { get; init; } = string.Empty;
    public string AppGroup { get; init; } = "Không xác định";
    public string AppGroupHint { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string TargetPath { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public bool IsSelected { get; set; } = true;

    // Registry-specific metadata when Category == OrphanRegistry
    public string? RegistryHive { get; init; }
    public string? RegistrySubKey { get; init; }
    public string? RegistryValueName { get; init; }
    public bool DeleteWholeKey { get; init; }

    public string SizeFormatted => FormatBytes(SizeBytes);

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.##} {units[unit]}";
    }
}

public sealed class JunkAppGroupSummary
{
    public string AppName { get; init; } = string.Empty;
    public string Hint { get; init; } = string.Empty;
    public List<JunkItem> Items { get; init; } = new();
    public long TotalSizeBytes => Items.Sum(i => i.SizeBytes);
    public int FileFolderCount => Items.Count(i => i.Category != JunkCategory.OrphanRegistry);
    public int RegistryCount => Items.Count(i => i.Category == JunkCategory.OrphanRegistry);
}

public sealed class JunkScanResult
{
    public List<JunkItem> Items { get; init; } = new();
    public long TotalSizeBytes => Items.Sum(i => i.SizeBytes);
    public int FileFolderCount => Items.Count(i => i.Category != JunkCategory.OrphanRegistry);
    public int RegistryCount => Items.Count(i => i.Category == JunkCategory.OrphanRegistry);

    public List<JunkAppGroupSummary> GroupByApp()
    {
        return Items
            .GroupBy(i => i.AppGroup, StringComparer.OrdinalIgnoreCase)
            .Select(g => new JunkAppGroupSummary
            {
                AppName = g.First().AppGroup,
                Hint = g.Select(x => x.AppGroupHint).FirstOrDefault(h => !string.IsNullOrEmpty(h)) ?? string.Empty,
                Items = g.ToList()
            })
            .OrderByDescending(g => g.TotalSizeBytes)
            .ThenByDescending(g => g.Items.Count)
            .ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}

public sealed class JunkCleanResult
{
    public int CleanedCount { get; set; }
    public int FailedCount { get; set; }
    public long FreedBytes { get; set; }
    public bool NeedsAdmin { get; set; }
    public HashSet<string> CleanedItemIds { get; } = new(StringComparer.Ordinal);
    public List<string> Errors { get; } = new();
}
