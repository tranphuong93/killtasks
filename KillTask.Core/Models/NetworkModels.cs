namespace KillTask.Core.Models;

public sealed class PortConnectionItem
{
    public string Protocol { get; init; } = "TCP";
    public string LocalAddress { get; init; } = string.Empty;
    public int LocalPort { get; init; }
    public string RemoteAddress { get; init; } = string.Empty;
    public int RemotePort { get; init; }
    public string State { get; init; } = string.Empty;
    public int Pid { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public ImportanceLevel Importance { get; init; }
    public string ImportanceBadge { get; init; } = string.Empty;
}

public sealed class FirewallRuleItem
{
    public string Name { get; init; } = string.Empty;
    public string Direction { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string Enabled { get; init; } = string.Empty;
    public string Profile { get; init; } = string.Empty;
    public string Protocol { get; init; } = string.Empty;
    public string LocalPort { get; init; } = string.Empty;
    public string Program { get; init; } = string.Empty;
}

public sealed class NetworkAdapterItem
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string InterfaceType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string IpAddresses { get; init; } = string.Empty;
    public string Gateway { get; init; } = string.Empty;
    public string DnsServers { get; init; } = string.Empty;
    public string MacAddress { get; init; } = string.Empty;
    public string SpeedText { get; init; } = string.Empty;
    public bool IsVpnOrVirtual { get; init; }
}

public sealed class PublicIpInfo
{
    public bool Success { get; init; }
    public string Ip { get; init; } = string.Empty;
    public string City { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public string Isp { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
}

public sealed class PingStepResult
{
    public int Sequence { get; init; }
    public string Host { get; init; } = string.Empty;
    public string ReplyAddress { get; init; } = string.Empty;
    public long RoundtripMs { get; init; }
    public int Ttl { get; init; }
    public string Status { get; init; } = string.Empty;
    public bool Success { get; init; }
}

public sealed class VpnProfileItem
{
    public string Name { get; init; } = string.Empty;
    public string ServerAddress { get; init; } = string.Empty;
    public string TunnelType { get; init; } = string.Empty;
    public string ConnectionStatus { get; init; } = string.Empty;
    public bool IsConnected => ConnectionStatus.Equals("Connected", StringComparison.OrdinalIgnoreCase);
    public string StatusLabel => IsConnected ? "Đã kết nối" : "Chưa kết nối";
}
