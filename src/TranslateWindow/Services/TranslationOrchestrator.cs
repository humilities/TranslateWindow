using System.Diagnostics;
using System.Drawing;
using TranslateWindow.Models;

namespace TranslateWindow.Services;

public sealed class TranslationOrchestrator
{
    private readonly WindowCaptureService _captureService;
    private readonly WinRtOcrService _ocrService;
    private readonly LlmTranslationProvider _llmProvider;
    private readonly FreeTranslationProvider _freeProvider;
    private readonly TranslationCache _cache;
    private readonly TranslationHistoryService _history;

    public TranslationOrchestrator(
        WindowCaptureService captureService,
        WinRtOcrService ocrService,
        LlmTranslationProvider llmProvider,
        FreeTranslationProvider freeProvider,
        TranslationCache cache,
        TranslationHistoryService history)
    {
        _captureService = captureService;
        _ocrService = ocrService;
        _llmProvider = llmProvider;
        _freeProvider = freeProvider;
        _cache = cache;
        _history = history;
    }

    public async Task<OverlayTranslationResult?> TranslateWindowAsync(
        nint targetHwnd,
        AppSettings settings,
        CancellationToken ct,
        bool bypassCache = false)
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
            ct,
            settings.HorizontalSplitRatio);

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

        var (items, engineUsed, warning) = await TranslateSegmentsCoreAsync(
            captured.Bitmap,
            segments,
            captured.WindowTitle,
            settings,
            bypassCache,
            ct);

        sw.Stop();

        if (items.Count > 0)
        {
            _history.Add(new TranslationHistoryEntry
            {
                Timestamp = DateTime.Now,
                ModeLabel = "窗口原位",
                ContextTitle = string.IsNullOrWhiteSpace(captured.WindowTitle) ? "未命名窗口" : captured.WindowTitle,
                EngineUsed = engineUsed,
                ElapsedMs = sw.ElapsedMilliseconds,
                Pairs = items.Select(i => (i.OriginalText, i.TranslatedText)).ToList()
            });
        }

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

    public async Task<RegionTranslationResult> TranslateRegionAsync(
        Bitmap regionBitmap,
        PixelRect screenRect,
        AppSettings settings,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        var (segments, _) = await _ocrService.RecognizeAsync(
            regionBitmap,
            settings.PreferredOcrLanguage,
            settings.TargetLanguage,
            skipAlreadyTarget: false, // Region snipping is explicit user intent: always recognize & translate
            ct,
            settings.HorizontalSplitRatio);

        if (segments.Count == 0)
        {
            sw.Stop();
            return new RegionTranslationResult
            {
                ScreenRect = screenRect,
                SourceText = string.Empty,
                TranslatedText = string.Empty,
                Items = Array.Empty<TranslatedOverlayItem>(),
                EngineUsed = "None",
                ElapsedMs = sw.ElapsedMilliseconds,
                WarningMessage = "框选区域内未识别到文字"
            };
        }

        var (items, engineUsed, warning) = await TranslateSegmentsCoreAsync(
            regionBitmap,
            segments,
            contextTitle: "Screen Region",
            settings,
            bypassCache: false,
            ct);

        sw.Stop();

        string sourceJoined = string.Join(Environment.NewLine, segments.Select(s => s.Text));
        string translatedJoined = items.Count > 0
            ? string.Join(Environment.NewLine, items.Select(i => i.TranslatedText))
            : sourceJoined;

        if (items.Count > 0)
        {
            _history.Add(new TranslationHistoryEntry
            {
                Timestamp = DateTime.Now,
                ModeLabel = "区域框选",
                ContextTitle = $"{screenRect.Width}×{screenRect.Height} 区域",
                EngineUsed = engineUsed,
                ElapsedMs = sw.ElapsedMilliseconds,
                Pairs = items.Select(i => (i.OriginalText, i.TranslatedText)).ToList()
            });
        }

        return new RegionTranslationResult
        {
            ScreenRect = screenRect,
            SourceText = sourceJoined,
            TranslatedText = translatedJoined,
            Items = items,
            EngineUsed = engineUsed,
            ElapsedMs = sw.ElapsedMilliseconds,
            WarningMessage = warning
        };
    }

    private async Task<(List<TranslatedOverlayItem> Items, string EngineUsed, string? Warning)>
        TranslateSegmentsCoreAsync(
            Bitmap sourceBitmap,
            List<OcrSegment> segments,
            string contextTitle,
            AppSettings settings,
            bool bypassCache,
            CancellationToken ct)
    {
        var glossary = settings.ParseGlossary();
        var translationsBySegmentIndex = new Dictionary<int, string>();
        var uncachedUniqueTexts = new Dictionary<string, int>(StringComparer.Ordinal);
        var uncachedBatch = new Dictionary<int, string>();
        bool usedGlossary = false;

        for (int i = 0; i < segments.Count; i++)
        {
            string text = segments[i].Text;

            // 1. Exact glossary override takes highest priority (0ms)
            if (glossary.TryGetValue(text, out string? glossaryHit))
            {
                translationsBySegmentIndex[i] = glossaryHit;
                usedGlossary = true;
                continue;
            }

            // 2. Local memory cache
            if (!bypassCache &&
                settings.EnableTranslationCache &&
                _cache.TryGet(settings.TargetLanguage, text, out string cached))
            {
                translationsBySegmentIndex[i] = cached;
                continue;
            }

            // 3. Queue unique text for batch translation
            if (!uncachedUniqueTexts.ContainsKey(text))
            {
                int batchId = uncachedUniqueTexts.Count;
                uncachedUniqueTexts[text] = batchId;
                uncachedBatch[batchId] = text;
            }
        }

        string engineUsed = usedGlossary ? "术语表/缓存" : "缓存命中";
        string? warning = null;

        if (uncachedBatch.Count > 0)
        {
            var (translatedUnique, usedEngine, fallbackWarning) = await TranslateWithFallbackAsync(
                uncachedBatch,
                contextTitle,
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

            if (string.Equals(translated.Trim(), seg.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var (bg, fg, border) = WindowCaptureService.ResolveOverlayColors(
                settings.OverlayTheme,
                sourceBitmap,
                seg.Bounds);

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

        return (items, engineUsed, warning);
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
