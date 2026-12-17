namespace KillTask.Core.Models;

public enum SavedEntryCategory
{
    Vpn = 0,
    RunCommand = 1,
    FirewallRule = 2,
    NetworkTarget = 3,
    AppPreference = 4
}

public sealed class SavedVaultEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public SavedEntryCategory Category { get; set; }
    public string CategoryLabel => Category switch
    {
        SavedEntryCategory.Vpn => "VPN & Tài khoản",
        SavedEntryCategory.RunCommand => "Chạy ứng dụng",
        SavedEntryCategory.FirewallRule => "Tường lửa",
        SavedEntryCategory.NetworkTarget => "Mạng / Ping / DNS",
        SavedEntryCategory.AppPreference => "Cài đặt ứng dụng",
        _ => "Khác"
    };

    public string Name { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string EncryptedSecret { get; set; } = string.Empty;
    public string ExtraJson { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
