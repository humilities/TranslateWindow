using System.Net.Http;
using System.Text;
using System.Text.Json;
using TranslateWindow.Models;

namespace TranslateWindow.Services;

/// <summary>
/// Zero-config free translation fallback using the public Google Translate GTX endpoint.
/// Batches items by newline to minimize HTTP round-trips and falls back per-item if line count drifts.
/// </summary>
public sealed class FreeTranslationProvider : ITranslationProvider
{
    private const int MaxCharsPerBatch = 1400;
    private readonly HttpClient _httpClient;

    public string Name => "免费在线翻译";

    public FreeTranslationProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<Dictionary<int, string>> TranslateBatchAsync(
        IReadOnlyDictionary<int, string> indexedTexts,
        string targetLanguage,
        string contextWindowTitle,
        AppSettings settings,
        CancellationToken ct)
    {
        var results = new Dictionary<int, string>();
        if (indexedTexts.Count == 0)
            return results;

        var batches = BuildBatches(indexedTexts);
        var tasks = batches.Select(batch => TranslateOneBatchAsync(batch, targetLanguage, ct));
        var batchResults = await Task.WhenAll(tasks);

        foreach (var dict in batchResults)
        {
            foreach (var kv in dict)
            {
                results[kv.Key] = kv.Value;
            }
        }

        return results;
    }

    private static List<List<KeyValuePair<int, string>>> BuildBatches(IReadOnlyDictionary<int, string> items)
    {
        var batches = new List<List<KeyValuePair<int, string>>>();
        var current = new List<KeyValuePair<int, string>>();
        int currentLen = 0;

        foreach (var kv in items)
        {
            string clean = kv.Value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (current.Count > 0 && currentLen + clean.Length + 1 > MaxCharsPerBatch)
            {
                batches.Add(current);
                current = new List<KeyValuePair<int, string>>();
                currentLen = 0;
            }

            current.Add(new KeyValuePair<int, string>(kv.Key, clean));
            currentLen += clean.Length + 1;
        }

        if (current.Count > 0)
            batches.Add(current);

        return batches;
    }

    private async Task<Dictionary<int, string>> TranslateOneBatchAsync(
        List<KeyValuePair<int, string>> batch,
        string targetLanguage,
        CancellationToken ct)
    {
        var results = new Dictionary<int, string>();
        string joined = string.Join("\n", batch.Select(x => x.Value));

        string translatedBlock = await CallGoogleGtxAsync(joined, targetLanguage, ct);
        string[] lines = translatedBlock.Split('\n');

        if (lines.Length == batch.Count)
        {
            for (int i = 0; i < batch.Count; i++)
            {
                string t = lines[i].Trim();
                if (!string.IsNullOrEmpty(t))
                    results[batch[i].Key] = t;
            }
            return results;
        }

        // Fallback: translate individually with bounded concurrency if Google merged/split lines
        using var sem = new SemaphoreSlim(4);
        var individualTasks = batch.Select(async item =>
        {
            await sem.WaitAsync(ct);
            try
            {
                string t = await CallGoogleGtxAsync(item.Value, targetLanguage, ct);
                return (item.Key, Value: t.Trim());
            }
            finally
            {
                sem.Release();
            }
        });

        foreach (var (key, val) in await Task.WhenAll(individualTasks))
        {
            if (!string.IsNullOrEmpty(val))
                results[key] = val;
        }

        return results;
    }

    private async Task<string> CallGoogleGtxAsync(string text, string targetLanguage, CancellationToken ct)
    {
        string url =
            $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={Uri.EscapeDataString(targetLanguage)}&dt=t&q={Uri.EscapeDataString(text)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));

        using HttpResponseMessage resp = await _httpClient.SendAsync(req, timeoutCts.Token);
        resp.EnsureSuccessStatusCode();
        string json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);

        return ParseGoogleGtxResponse(json);
    }

    public static string ParseGoogleGtxResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return string.Empty;

        var sentences = root[0];
        if (sentences.ValueKind != JsonValueKind.Array)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var sentence in sentences.EnumerateArray())
        {
            if (sentence.ValueKind == JsonValueKind.Array && sentence.GetArrayLength() > 0)
            {
                string? piece = sentence[0].GetString();
                if (piece is not null)
                    sb.Append(piece);
            }
        }
        return sb.ToString();
    }
}
