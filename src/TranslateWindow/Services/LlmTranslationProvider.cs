using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using TranslateWindow.Models;

namespace TranslateWindow.Services;

public sealed class LlmTranslationProvider : ITranslationProvider
{
    private const int BatchSize = 50;
    private readonly HttpClient _httpClient;

    public string Name => "LLM";

    public LlmTranslationProvider(HttpClient httpClient)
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

        var chunks = indexedTexts
            .Chunk(BatchSize)
            .Select(chunk => chunk.ToDictionary(kv => kv.Key, kv => kv.Value))
            .ToList();

        var tasks = chunks.Select(chunk =>
            TranslateChunkAsync(chunk, targetLanguage, contextWindowTitle, settings, ct));

        var chunkResults = await Task.WhenAll(tasks);
        foreach (var dict in chunkResults)
        {
            foreach (var kv in dict)
            {
                results[kv.Key] = kv.Value;
            }
        }

        return results;
    }

    public async Task<string> TestConnectionAsync(AppSettings settings, CancellationToken ct)
    {
        var sample = new Dictionary<int, string> { [0] = "Settings" };
        var res = await TranslateChunkAsync(sample, settings.TargetLanguage, "Test Window", settings, ct);
        return res.TryGetValue(0, out string? translated) ? translated : "(empty response)";
    }

    private async Task<Dictionary<int, string>> TranslateChunkAsync(
        Dictionary<int, string> chunk,
        string targetLanguage,
        string contextWindowTitle,
        AppSettings settings,
        CancellationToken ct)
    {
        string endpoint = NormalizeChatCompletionsUrl(settings.LlmBaseUrl);
        var stringKeyPayload = chunk.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
        string inputJson = JsonSerializer.Serialize(stringKeyPayload);

        string targetLabel = string.IsNullOrWhiteSpace(settings.TargetLanguageDisplayName)
            ? targetLanguage
            : $"{settings.TargetLanguageDisplayName} ({targetLanguage})";

        var glossary = settings.ParseGlossary();
        string glossaryHint = glossary.Count > 0
            ? "\nPreferred terminology glossary (follow strictly when applicable):\n" +
              string.Join("\n", glossary.Take(40).Select(kv => $"- {kv.Key} => {kv.Value}"))
            : string.Empty;

        string extraHint = string.IsNullOrWhiteSpace(settings.CustomSystemPromptExtra)
            ? string.Empty
            : $"\nAdditional user instructions:\n{settings.CustomSystemPromptExtra.Trim()}";

        string systemPrompt =
            $"You are an expert desktop software UI translator. Translate every value in the input JSON object into {targetLabel}. " +
            "Rules:\n" +
            "1. Keep translations concise, idiomatic, and natural for desktop UI elements (menus, buttons, labels, tooltips, dialogs).\n" +
            "2. Preserve keyboard shortcuts (e.g. Ctrl+S), variables/placeholders, file extensions, and well-known brand names.\n" +
            "3. Input text comes from screen OCR and may contain minor character confusions (e.g. I/l or 0/O); infer the intended UI term naturally.\n" +
            "4. Return ONLY a raw JSON object with the exact same numeric string keys and translated string values. No markdown, no explanations." +
            glossaryHint +
            extraHint;

        string userPrompt = string.IsNullOrWhiteSpace(contextWindowTitle)
            ? inputJson
            : $"Application Window Title: {contextWindowTitle}\nUI Texts JSON:\n{inputJson}";

        var requestBody = new
        {
            model = settings.LlmModel,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (!string.IsNullOrWhiteSpace(settings.LlmApiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.LlmApiKey.Trim());
        }
        req.Content = new StringContent(
            JsonSerializer.Serialize(requestBody),
            Encoding.UTF8,
            "application/json");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.LlmTimeoutSeconds, 5, 120)));

        using HttpResponseMessage resp = await _httpClient.SendAsync(req, timeoutCts.Token);
        string body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);

        if (!resp.IsSuccessStatusCode)
        {
            string snippet = body.Length > 280 ? body[..280] : body;
            throw new HttpRequestException($"LLM API returned {(int)resp.StatusCode}: {snippet}");
        }

        string content = ExtractAssistantContent(body);
        return ParseTranslatedJsonMap(content);
    }

    public static string NormalizeChatCompletionsUrl(string baseUrl)
    {
        string trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return trimmed;

        return $"{trimmed}/chat/completions";
    }

    public static string ExtractAssistantContent(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        var root = doc.RootElement;
        if (root.TryGetProperty("choices", out var choices) &&
            choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var contentEl))
            {
                return contentEl.GetString() ?? string.Empty;
            }
        }

        throw new InvalidOperationException("Unexpected LLM response format: missing choices[0].message.content");
    }

    public static Dictionary<int, string> ParseTranslatedJsonMap(string rawContent)
    {
        string cleaned = rawContent.Trim();

        // Strip markdown ```json ... ``` fences if present
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNewline = cleaned.IndexOf('\n');
            if (firstNewline >= 0)
                cleaned = cleaned[(firstNewline + 1)..];
            int lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
                cleaned = cleaned[..lastFence];
            cleaned = cleaned.Trim();
        }

        // Locate outermost JSON object braces
        int startBrace = cleaned.IndexOf('{');
        int endBrace = cleaned.LastIndexOf('}');
        if (startBrace >= 0 && endBrace > startBrace)
        {
            cleaned = cleaned[startBrace..(endBrace + 1)];
        }

        using var doc = JsonDocument.Parse(cleaned);
        var result = new Dictionary<int, string>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return result;

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (int.TryParse(prop.Name, out int id) && prop.Value.ValueKind == JsonValueKind.String)
            {
                string? val = prop.Value.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    result[id] = val.Trim();
                }
            }
        }

        return result;
    }
}
