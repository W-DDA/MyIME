using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ImeApp;

/// <summary>DeepSeek cloud whole-sentence suggestion: given a pinyin string plus the preceding context, return the most likely Chinese whole-sentence candidates (local N-gram fallback, cloud boosts quality).
/// The key is read from DeepSeekKey under HKCU\Software\MyIME; on network failure or missing key it silently degrades and never blocks input.</summary>
public static class AiCloud
{
    private static string? _key;
    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(6) };

    public static void SetKey(string? k) => _key = string.IsNullOrWhiteSpace(k) ? null : k.Trim();
    public static bool Enabled => !string.IsNullOrEmpty(_key);

    /// <summary>Whole-sentence suggestion: given a pinyin string and the preceding context, return the most likely 1-3 Chinese whole-sentence candidates in priority order. On failure / missing key / timeout returns empty.</summary>
    public static async Task<string[]> SuggestSentenceAsync(string pinyin, string context)
    {
        if (!Enabled) return Array.Empty<string>();
        try
        {
            var prompt =
                "用户输入的拼音串：" + pinyin +
                (string.IsNullOrEmpty(context) ? "" : "，上文：" + context) +
                "。请给出最可能的1-3个中文整句候选，每个一行，只输出候选文本，不要解释、不要编号。";
            var body = new
            {
                model = "deepseek-chat",
                messages = new[]
                {
                    new { role = "system", content = "你是一个中文输入法整句转换引擎，根据拼音串和上文输出最合理的中文整句。只输出候选，每行一条，不要任何解释。" },
                    new { role = "user", content = prompt }
                },
                temperature = 0.3,
                max_tokens = 160
            };
            var req = new HttpRequestMessage(HttpMethod.Post, "https://api.deepseek.com/chat/completions");
            req.Headers.Add("Authorization", "Bearer " + _key);
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return Array.Empty<string>();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrEmpty(content)) return Array.Empty<string>();

            var lines = new List<string>();
            foreach (var ln in content.Replace("\r", "").Split('\n'))
            {
                var s = ln.Trim().Trim(' ', '-', '\t', '.', '。', ',', '，', '1', '2', '3', '4', '5');
                if (s.Length > 0 && !lines.Contains(s)) lines.Add(s);
                if (lines.Count >= 3) break;
            }
            return lines.ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
