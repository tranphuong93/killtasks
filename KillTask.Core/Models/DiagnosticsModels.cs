namespace KillTask.Core.Models;

public enum DiagnosticSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}

public enum DiagnosticCategory
{
    HungProcess = 0,
    EventLogHangCrash = 1,
    SoftwareConflict = 2,
    PortConflict = 3,
    DriverDeviceConflict = 4,
    ServiceFailure = 5,
    PathStartupConflict = 6
}

public sealed class DiagnosticIssue
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public DiagnosticSeverity Severity { get; init; }
    public string SeverityLabel => Severity switch
    {
        DiagnosticSeverity.Critical => "Nghiêm trọng",
        DiagnosticSeverity.Warning => "Cảnh báo",
        _ => "Thông tin"
    };

    public DiagnosticCategory Category { get; init; }
    public string CategoryLabel => Category switch
    {
        DiagnosticCategory.HungProcess => "Đang bị treo",
        DiagnosticCategory.EventLogHangCrash => "Lịch sử treo/lỗi",
        DiagnosticCategory.SoftwareConflict => "Xung đột phần mềm",
        DiagnosticCategory.PortConflict => "Cổng mạng / Port",
        DiagnosticCategory.DriverDeviceConflict => "Driver / Thiết bị",
        DiagnosticCategory.ServiceFailure => "Dịch vụ Windows",
        DiagnosticCategory.PathStartupConflict => "PATH / Khởi động",
        _ => "Khác"
    };

    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string RootCause { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
    public int? TargetPid { get; init; }
    public string? ExecutablePath { get; init; }
    public string? FixCommand { get; init; }
    public string? FixLabel { get; init; }
    public DateTime? Timestamp { get; init; }
    public bool CanKillProcess => TargetPid.HasValue && TargetPid.Value > 4;
    public bool HasFixAction => !string.IsNullOrWhiteSpace(FixCommand);
}

public sealed class DiagnosticsReport
{
    public DateTime ScannedAt { get; init; } = DateTime.Now;
    public List<DiagnosticIssue> Issues { get; init; } = new();
    public int CriticalCount => Issues.Count(i => i.Severity == DiagnosticSeverity.Critical);
    public int WarningCount => Issues.Count(i => i.Severity == DiagnosticSeverity.Warning);
    public int InfoCount => Issues.Count(i => i.Severity == DiagnosticSeverity.Info);
}
