using System.Diagnostics;
using TranslateWindow.Models;

namespace TranslateWindow.Services;

public sealed class TranslationOrchestrator
{
    private readonly WindowCaptureService _captureService;
    private readonly WinRtOcrService _ocrService;
    private readonly LlmTranslationProvider _llmProvider;
    private readonly FreeTranslationProvider _freeProvider;
    private readonly TranslationCache _cache;

    public TranslationOrchestrator(
        WindowCaptureService captureService,
        WinRtOcrService ocrService,
        LlmTranslationProvider llmProvider,
        FreeTranslationProvider freeProvider,
        TranslationCache cache)
    {
        _captureService = captureService;
        _ocrService = ocrService;
        _llmProvider = llmProvider;
        _freeProvider = freeProvider;
        _cache = cache;
    }

    public async Task<OverlayTranslationResult?> TranslateWindowAsync(
        nint targetHwnd,
        AppSettings settings,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        using CapturedWindow? captured = _captureService.CaptureWindow(targetHwnd);
        if (captured is null)
            return null;

        var (segments, _) = await _ocrService.RecognizeAsync(
            captured.Bitmap,
            settings.PreferredOcrLanguage,
            settings.TargetLanguage,
            settings.SkipAlreadyTargetLanguage,
            ct);

        if (segments.Count == 0)
        {
            sw.Stop();
            return new OverlayTranslationResult
            {
                TargetWindowHandle = captured.WindowHandle,
                TargetWindowTitle = captured.WindowTitle,
                TargetWindowRect = captured.Bounds,
                Items = Array.Empty<TranslatedOverlayItem>(),
                EngineUsed = "None",
                ElapsedMs = sw.ElapsedMilliseconds,
                WarningMessage = "当前窗口未识别到需要翻译的文本"
            };
        }

        // Deduplicate identical UI strings within the same frame + check cache
        var translationsBySegmentIndex = new Dictionary<int, string>();
        var uncachedUniqueTexts = new Dictionary<string, int>(StringComparer.Ordinal);
        var uncachedBatch = new Dictionary<int, string>();

        for (int i = 0; i < segments.Count; i++)
        {
            string text = segments[i].Text;
            if (settings.EnableTranslationCache &&
                _cache.TryGet(settings.TargetLanguage, text, out string cached))
            {
                translationsBySegmentIndex[i] = cached;
                continue;
            }

            if (!uncachedUniqueTexts.TryGetValue(text, out _))
            {
                int batchId = uncachedUniqueTexts.Count;
                uncachedUniqueTexts[text] = batchId;
                uncachedBatch[batchId] = text;
            }
        }

        string engineUsed = "缓存命中";
        string? warning = null;

        if (uncachedBatch.Count > 0)
        {
            var (translatedUnique, usedEngine, fallbackWarning) = await TranslateWithFallbackAsync(
                uncachedBatch,
                captured.WindowTitle,
                settings,
                ct);

            engineUsed = usedEngine;
            warning = fallbackWarning;

            for (int i = 0; i < segments.Count; i++)
            {
                if (translationsBySegmentIndex.ContainsKey(i))
                    continue;

                string text = segments[i].Text;
                if (uncachedUniqueTexts.TryGetValue(text, out int batchId) &&
                    translatedUnique.TryGetValue(batchId, out string? translated) &&
                    !string.IsNullOrWhiteSpace(translated))
                {
                    translationsBySegmentIndex[i] = translated;
                    if (settings.EnableTranslationCache)
                    {
                        _cache.Set(settings.TargetLanguage, text, translated);
                    }
                }
            }
        }

        var items = new List<TranslatedOverlayItem>(segments.Count);
        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (!translationsBySegmentIndex.TryGetValue(i, out string? translated))
                continue;

            // Skip if translation is identical to original
            if (string.Equals(translated.Trim(), seg.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var (bg, fg, border) = WindowCaptureService.SampleAdaptiveColors(captured.Bitmap, seg.Bounds);
            items.Add(new TranslatedOverlayItem
            {
                OriginalText = seg.Text,
                TranslatedText = translated,
                PixelBounds = seg.Bounds,
                BackgroundColor = bg,
                ForegroundColor = fg,
                BorderColor = border
            });
        }

        sw.Stop();
        return new OverlayTranslationResult
        {
            TargetWindowHandle = captured.WindowHandle,
            TargetWindowTitle = captured.WindowTitle,
            TargetWindowRect = captured.Bounds,
            Items = items,
            EngineUsed = engineUsed,
            ElapsedMs = sw.ElapsedMilliseconds,
            WarningMessage = warning
        };
    }

    private async Task<(Dictionary<int, string> Translations, string EngineUsed, string? Warning)>
        TranslateWithFallbackAsync(
            Dictionary<int, string> batch,
            string windowTitle,
            AppSettings settings,
            CancellationToken ct)
    {
        bool useLlm = settings.EngineMode switch
        {
            TranslationEngineMode.LlmOnly => true,
            TranslationEngineMode.FreeOnly => false,
            _ => settings.HasUsableLlmConfig()
        };

        if (useLlm)
        {
            try
            {
                var res = await _llmProvider.TranslateBatchAsync(
                    batch,
                    settings.TargetLanguage,
                    windowTitle,
                    settings,
                    ct);
                return (res, $"LLM ({settings.LlmModel})", null);
            }
            catch (Exception ex) when (settings.EngineMode == TranslationEngineMode.Auto && !ct.IsCancellationRequested)
            {
                // Graceful fallback to Free translation when Auto mode is enabled
                var fallback = await _freeProvider.TranslateBatchAsync(
                    batch,
                    settings.TargetLanguage,
                    windowTitle,
                    settings,
                    ct);
                return (fallback, $"{_freeProvider.Name} (LLM 降级)", $"LLM 调用失败已自动降级: {ex.Message}");
            }
        }

        var freeRes = await _freeProvider.TranslateBatchAsync(
            batch,
            settings.TargetLanguage,
            windowTitle,
            settings,
            ct);
        return (freeRes, _freeProvider.Name, null);
    }
}
