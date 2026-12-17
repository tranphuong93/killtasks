using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace KillTask.Core.Services;

public sealed class ErrorLookupResult
{
    public string Source { get; init; } = string.Empty;
    public string OriginalTitle { get; init; } = string.Empty;
    public string OriginalDescription { get; init; } = string.Empty;
    public string TranslatedTitle { get; set; } = string.Empty;
    public string TranslatedDescription { get; set; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public bool IsTranslated { get; set; }
}

public sealed class ErrorLookupResponse
{
    public string Query { get; init; } = string.Empty;
    public List<ErrorLookupResult> Results { get; init; } = new();
    public string? NetworkWarning { get; set; }
}

public sealed class ErrorLookupService
{
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly TranslationService _translator = new();

    static ErrorLookupService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("KillTask/1.0 (Windows Diagnostic Tool)");
    }

    public async Task<ErrorLookupResponse> SearchAsync(
        string query,
        bool autoTranslateToVietnamese = true,
        CancellationToken ct = default)
    {
        var results = new List<ErrorLookupResult>();
        var trimmed = query.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return new ErrorLookupResponse { Query = trimmed, Results = results };

        // 1. Offline instant Windows knowledge base
        results.AddRange(LookupBuiltInKnowledge(trimmed));

        string? netWarning = null;

        // 2. Query Microsoft Learn Official Docs & Q&A + StackExchange SuperUser in parallel
        var msTask = QueryMicrosoftLearnAsync(trimmed, ct);
        var suTask = QuerySuperUserAsync(trimmed, ct);

        try
        {
            await Task.WhenAll(msTask, suTask);
            results.AddRange(msTask.Result);
            results.AddRange(suTask.Result);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            netWarning = $"Không thể kết nối một số nguồn trực tuyến ({ex.Message}). Đang hiển thị kết quả có sẵn.";
        }

        // 3. Auto-translate English online results into Vietnamese
        if (autoTranslateToVietnamese)
        {
            var onlineResults = results.Where(r => r.Source != "Từ điển Windows nội bộ").ToList();
            var transTasks = onlineResults.Select(async item =>
            {
                var (tTitle, ok1) = await _translator.TranslateToVietnameseAsync(item.OriginalTitle, ct);
                item.TranslatedTitle = string.IsNullOrWhiteSpace(tTitle) ? item.OriginalTitle : tTitle;

                if (!string.IsNullOrWhiteSpace(item.OriginalDescription))
                {
                    var snippet = item.OriginalDescription.Length > 360
                        ? item.OriginalDescription[..360] + "..."
                        : item.OriginalDescription;
                    var (tDesc, ok2) = await _translator.TranslateToVietnameseAsync(snippet, ct);
                    item.TranslatedDescription = string.IsNullOrWhiteSpace(tDesc) ? snippet : tDesc;
                    item.IsTranslated = ok1 || ok2;
                }
                else
                {
                    item.IsTranslated = ok1;
                }
            });

            await Task.WhenAll(transTasks);
        }
        else
        {
            foreach (var r in results.Where(r => string.IsNullOrEmpty(r.TranslatedTitle)))
            {
                r.TranslatedTitle = r.OriginalTitle;
                r.TranslatedDescription = r.OriginalDescription;
            }
        }

        return new ErrorLookupResponse
        {
            Query = trimmed,
            Results = results,
            NetworkWarning = netWarning
        };
    }

    private static async Task<List<ErrorLookupResult>> QueryMicrosoftLearnAsync(string query, CancellationToken ct)
    {
        var list = new List<ErrorLookupResult>();
        try
        {
            var url = $"https://learn.microsoft.com/api/search?search={Uri.EscapeDataString(query)}&locale=en-us&%24top=5";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return list;

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var item in arr.EnumerateArray())
            {
                var title = WebUtility.HtmlDecode(item.GetProperty("title").GetString() ?? string.Empty);
                var link = item.GetProperty("url").GetString() ?? string.Empty;
                var desc = item.TryGetProperty("description", out var d)
                    ? WebUtility.HtmlDecode(d.GetString() ?? string.Empty)
                    : string.Empty;

                if (string.IsNullOrWhiteSpace(title)) continue;

                var source = link.Contains("/answers/", StringComparison.OrdinalIgnoreCase)
                    ? "Microsoft Q&A"
                    : "Microsoft Learn";

                list.Add(new ErrorLookupResult
                {
                    Source = source,
                    OriginalTitle = title,
                    OriginalDescription = desc,
                    Url = link
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        return list;
    }

    private static async Task<List<ErrorLookupResult>> QuerySuperUserAsync(string query, CancellationToken ct)
    {
        var list = new List<ErrorLookupResult>();
        try
        {
            var url = $"https://api.stackexchange.com/2.3/search/advanced?order=desc&sort=relevance&q={Uri.EscapeDataString(query)}&site=superuser&pagesize=4";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return list;

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var item in arr.EnumerateArray())
            {
                var title = WebUtility.HtmlDecode(item.GetProperty("title").GetString() ?? string.Empty);
                var link = item.GetProperty("link").GetString() ?? string.Empty;
                bool isAnswered = item.TryGetProperty("is_answered", out var ans) && ans.GetBoolean();
                int score = item.TryGetProperty("score", out var sc) ? sc.GetInt32() : 0;

                if (string.IsNullOrWhiteSpace(title)) continue;

                list.Add(new ErrorLookupResult
                {
                    Source = "SuperUser",
                    OriginalTitle = title,
                    OriginalDescription = isAnswered
                        ? $"Community thread with accepted/helpful answers (Score: {score})."
                        : $"Community discussion thread (Score: {score}).",
                    Url = link
                });
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        return list;
    }

    private static List<ErrorLookupResult> LookupBuiltInKnowledge(string query)
    {
        var entries = new (string[] Keywords, string Title, string Desc, string Url)[]
        {
            (["c0000005", "0xc0000005", "access violation"],
             "Mã lỗi 0xC0000005 (Access Violation)",
             "Tiến trình cố gắng đọc/ghi vào vùng nhớ không hợp lệ. Nguyên nhân phổ biến: xung đột DLL bên thứ 3 tiêm vào tiến trình, driver lỗi, tệp chương trình hỏng hoặc lỗi RAM.",
             "https://learn.microsoft.com/en-us/search/?terms=0xc0000005"),

            (["c00000fd", "0xc00000fd", "stack overflow"],
             "Mã lỗi 0xC00000FD (Stack Overflow)",
             "Tràn bộ nhớ ngăn xếp do gọi hàm đệ quy quá sâu hoặc vòng lặp vô hạn. Thường gặp khi cấu hình/plugin của ứng dụng bị hỏng.",
             "https://learn.microsoft.com/en-us/search/?terms=0xc00000fd"),

            (["c0000374", "0xc0000374", "heap corruption"],
             "Mã lỗi 0xC0000374 (Heap Corruption)",
             "Hỏng cấu trúc bộ nhớ Heap. Rất hay gặp ở AUDIODG.EXE (do driver âm thanh / Audio Enhancements) hoặc ứng dụng bị plugin/codec ghi đè bộ nhớ.",
             "https://learn.microsoft.com/en-us/search/?terms=0xc0000374"),

            (["e0434352", "0xe0434352"],
             "Mã lỗi 0xE0434352 (.NET CLR Exception)",
             "Ứng dụng viết bằng .NET gặp ngoại lệ chưa được xử lý (thiếu tệp phụ thuộc, sai cấu hình, hoặc thiếu quyền truy cập).",
             "https://learn.microsoft.com/en-us/search/?terms=0xe0434352"),

            (["1000", "appcrash"],
             "Event ID 1000 (Application Error / AppCrash)",
             "Windows ghi nhận một ứng dụng bị sập đột ngột. Cần xem 'Faulting module name' và 'Exception code' để xác định lỗi do app hay do DLL bên thứ 3.",
             "https://learn.microsoft.com/en-us/search/?terms=Event+ID+1000+Application+Error"),

            (["1002", "apphang"],
             "Event ID 1002 (Application Hang)",
             "Ứng dụng ngừng phản hồi (Not Responding) với Windows trong thời gian dài, thường do kẹt I/O ổ đĩa, mạng chậm, deadlock hoặc xung đột Add-in.",
             "https://learn.microsoft.com/en-us/search/?terms=Event+ID+1002+Application+Hang"),

            (["audiodg"],
             "Lỗi tiến trình AUDIODG.EXE (Windows Audio Device Graph)",
             "Thường do driver âm thanh Realtek/USB/Bluetooth hoặc tính năng Audio Enhancements / Spatial Sound. Cách xử lý nhanh: vào mmsys.cpl tắt Audio Enhancements.",
             "https://learn.microsoft.com/en-us/search/?terms=audiodg.exe+crash"),

            (["ntdll", "kernelbase"],
             "Lỗi tại ntdll.dll / KERNELBASE.dll",
             "Đây là thư viện lõi của Windows. Khi app báo lỗi tại đây, nguyên nhân gốc thường nằm ở chính ứng dụng gọi sai hàm, tệp cấu hình hỏng hoặc DLL tiêm vào.",
             "https://learn.microsoft.com/en-us/search/?terms=faulting+module+ntdll.dll")
        };

        var matched = new List<ErrorLookupResult>();
        foreach (var (keywords, title, desc, url) in entries)
        {
            if (keywords.Any(k => query.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                matched.Add(new ErrorLookupResult
                {
                    Source = "Từ điển Windows nội bộ",
                    OriginalTitle = title,
                    OriginalDescription = desc,
                    TranslatedTitle = title,
                    TranslatedDescription = desc,
                    Url = url,
                    IsTranslated = true
                });
            }
        }

        return matched;
    }
}
