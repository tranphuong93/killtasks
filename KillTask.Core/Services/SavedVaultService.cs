using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using KillTask.Core.Models;

namespace KillTask.Core.Services;

public sealed class SavedVaultService
{
    private static readonly object FileLock = new();
    private static readonly string VaultFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "KillTask",
        "vault.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static SavedVaultService Shared { get; } = new();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        StringBuilder? ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public List<SavedVaultEntry> GetAll()
    {
        lock (FileLock)
        {
            if (!File.Exists(VaultFilePath))
                return new List<SavedVaultEntry>();

            try
            {
                var json = File.ReadAllText(VaultFilePath, Encoding.UTF8);
                return JsonSerializer.Deserialize<List<SavedVaultEntry>>(json, JsonOptions)
                       ?? new List<SavedVaultEntry>();
            }
            catch
            {
                return new List<SavedVaultEntry>();
            }
        }
    }

    public List<SavedVaultEntry> Search(string? query, SavedEntryCategory? category = null)
    {
        var all = GetAll();
        return all.Where(e =>
        {
            if (category.HasValue && e.Category != category.Value)
                return false;

            if (!string.IsNullOrWhiteSpace(query))
            {
                return e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       e.Target.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       e.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       e.CategoryLabel.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        })
        .OrderByDescending(e => e.UpdatedAt)
        .ToList();
    }

    public SavedVaultEntry? FindByCategoryAndName(SavedEntryCategory category, string name)
    {
        return GetAll().FirstOrDefault(e =>
            e.Category == category &&
            e.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public void SaveOrUpdate(
        SavedEntryCategory category,
        string name,
        string target,
        string? username = null,
        string? plainSecret = null,
        string? extraJson = null,
        bool preserveExistingSecretIfNull = true)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;

        lock (FileLock)
        {
            var list = GetAll();
            var existing = list.FirstOrDefault(e =>
                e.Category == category &&
                e.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

            if (existing == null)
            {
                existing = new SavedVaultEntry
                {
                    Category = category,
                    Name = name.Trim()
                };
                list.Add(existing);
            }

            existing.Target = target.Trim();
            if (username != null)
                existing.Username = username.Trim();

            if (plainSecret != null)
                existing.EncryptedSecret = string.IsNullOrEmpty(plainSecret) ? string.Empty : ProtectString(plainSecret);
            else if (!preserveExistingSecretIfNull)
                existing.EncryptedSecret = string.Empty;

            if (extraJson != null)
                existing.ExtraJson = extraJson;

            existing.UpdatedAt = DateTime.Now;
            WriteAll(list);
        }
    }

    public bool DeleteById(string id)
    {
        lock (FileLock)
        {
            var list = GetAll();
            int removed = list.RemoveAll(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                WriteAll(list);
                return true;
            }
            return false;
        }
    }

    public int DeleteWhere(Func<SavedVaultEntry, bool> predicate)
    {
        lock (FileLock)
        {
            var list = GetAll();
            int removed = list.RemoveAll(e => predicate(e));
            if (removed > 0)
                WriteAll(list);
            return removed;
        }
    }

    public string UnprotectSecret(SavedVaultEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.EncryptedSecret))
            return string.Empty;
        return UnprotectString(entry.EncryptedSecret);
    }

    private static void WriteAll(List<SavedVaultEntry> list)
    {
        var dir = Path.GetDirectoryName(VaultFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(list, JsonOptions);
        File.WriteAllText(VaultFilePath, json, Encoding.UTF8);
    }

    private static string ProtectString(string plainText)
    {
        var bytes = Encoding.UTF8.GetBytes(plainText);
        var inBlob = new DATA_BLOB();
        var outBlob = new DATA_BLOB();

        try
        {
            inBlob.cbData = bytes.Length;
            inBlob.pbData = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, inBlob.pbData, bytes.Length);

            if (CryptProtectData(ref inBlob, "KillTaskVault", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
            {
                var protectedBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
                return Convert.ToBase64String(protectedBytes);
            }
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }

        return string.Empty;
    }

    private static string UnprotectString(string base64Cipher)
    {
        try
        {
            var cipherBytes = Convert.FromBase64String(base64Cipher);
            var inBlob = new DATA_BLOB();
            var outBlob = new DATA_BLOB();

            try
            {
                inBlob.cbData = cipherBytes.Length;
                inBlob.pbData = Marshal.AllocHGlobal(cipherBytes.Length);
                Marshal.Copy(cipherBytes, 0, inBlob.pbData, cipherBytes.Length);

                if (CryptUnprotectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outBlob))
                {
                    var plainBytes = new byte[outBlob.cbData];
                    Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
                    return Encoding.UTF8.GetString(plainBytes);
                }
            }
            finally
            {
                if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            }
        }
        catch { }

        return string.Empty;
    }
}
