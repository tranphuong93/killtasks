namespace KillTask.Core.Models;

public enum ImportanceLevel
{
    Normal = 0,
    ShouldNotKill = 1,
    MustNotKill = 2
}

public sealed class ProcessItem
{
    public int Pid { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public bool HasWindow { get; init; }
    public ImportanceLevel Importance { get; init; }
    public string ImportanceBadge { get; init; } = string.Empty;
    public string ImportanceReason { get; init; } = string.Empty;
}

public sealed class ProcessSnapshotGroup
{
    public string GroupKey { get; init; } = string.Empty;
    public string AppName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string DirectoryPath { get; init; } = string.Empty;
    public string CompanyName { get; init; } = string.Empty;
    public bool HasVisibleWindow { get; init; }
    public ImportanceLevel Importance { get; init; }
    public string ImportanceBadge { get; init; } = string.Empty;
    public string ImportanceReason { get; init; } = string.Empty;
    public List<ProcessItem> Processes { get; init; } = new();
}
