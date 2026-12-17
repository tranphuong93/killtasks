using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace KillTask.Core.Services;

public sealed class TranslationService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.Ordinal);

    static TranslationService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("KillTask/1.0 (Windows Diagnostic Tool)");
    }

    public async Task<(string TranslatedText, bool FromOnlineApi)> TranslateToVietnameseAsync(
        string text,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (string.Empty, false);

        var cleaned = text.Trim();
        if (_cache.TryGetValue(cleaned, out var cached))
            return (cached, true);

        try
        {
            var chunks = SplitIntoChunks(cleaned, 420);
            var sb = new StringBuilder();

            foreach (var chunk in chunks)
            {
                ct.ThrowIfCancellationRequested();
                var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(chunk)}&langpair=en|vi";
                using var resp = await Http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode)
                    return (ApplyOfflineGlossary(cleaned), false);

                var json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("responseData", out var data) &&
                    data.TryGetProperty("translatedText", out var transProp))
                {
                    var part = transProp.GetString();
                    if (!string.IsNullOrWhiteSpace(part))
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(part.Trim());
                        continue;
                    }
                }

                return (ApplyOfflineGlossary(cleaned), false);
            }

            var result = sb.ToString();
            if (!string.IsNullOrWhiteSpace(result))
            {
                _cache[cleaned] = result;
                return (result, true);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            // Fallback to offline glossary
        }

        return (ApplyOfflineGlossary(cleaned), false);
    }

    private static List<string> SplitIntoChunks(string text, int maxLen)
    {
        if (text.Length <= maxLen)
            return [text];

        var chunks = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int len = Math.Min(maxLen, text.Length - start);
            if (start + len < text.Length)
            {
                int lastBreak = text.LastIndexOfAny(['.', ';', ',', ' '], start + len - 1, len);
                if (lastBreak > start + 50)
                    len = lastBreak - start + 1;
            }
            chunks.Add(text.Substring(start, len).Trim());
            start += len;
        }
        return chunks;
    }

    private static string ApplyOfflineGlossary(string text)
    {
        var replacements = new (string En, string Vi)[]
        {
            ("The system cannot find the file specified", "Hệ thống không tìm thấy tệp được chỉ định"),
            ("The system cannot find the path specified", "Hệ thống không tìm thấy đường dẫn được chỉ định"),
            ("The operation completed successfully", "Thao tác đã hoàn tất thành công"),
            ("The requested operation requires elevation", "Thao tác này yêu cầu quyền Administrator"),
            ("Access Violation", "Vi phạm truy cập bộ nhớ (Access Violation)"),
            ("Stack Overflow", "Tràn bộ nhớ ngăn xếp (Stack Overflow)"),
            ("Heap Corruption", "Hỏng cấu trúc bộ nhớ Heap"),
            ("Not Responding", "Không phản hồi (bị treo)"),
            ("Faulting module", "Module/DLL gây lỗi"),
            ("Faulting application", "Ứng dụng gặp lỗi"),
            ("Exception code", "Mã ngoại lệ"),
            ("Permission denied", "Từ chối quyền truy cập"),
            ("Access is denied", "Không đủ quyền truy cập"),
            ("File not found", "Không tìm thấy tệp"),
            ("Address already in use", "Cổng mạng đã có tiến trình khác sử dụng"),
            ("Request timed out", "Hết thời gian chờ phản hồi (Timeout)"),
            ("TimedOut", "Hết thời gian chờ (Timeout)"),
            ("Destination host unreachable", "Không thể kết nối tới máy chủ đích"),
            ("No such host is known", "Không tìm thấy tên miền/máy chủ này"),
            ("Successfully flushed the DNS Resolver Cache", "Đã xóa sạch bộ nhớ đệm DNS thành công"),
            ("Blue Screen", "Màn hình xanh (BSOD)")
        };

        var result = text;
        foreach (var (en, vi) in replacements)
            result = result.Replace(en, vi, StringComparison.OrdinalIgnoreCase);
        return result;
    }
}
