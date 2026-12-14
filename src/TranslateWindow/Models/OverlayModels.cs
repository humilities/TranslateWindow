using WpfColor = System.Windows.Media.Color;

namespace TranslateWindow.Models;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public sealed class OcrSegment
{
    public required string Text { get; init; }
    public required PixelRect Bounds { get; init; }
}

public sealed class TranslatedOverlayItem
{
    public required string OriginalText { get; init; }
    public required string TranslatedText { get; init; }
    public required PixelRect PixelBounds { get; init; }
    public required WpfColor BackgroundColor { get; init; }
    public required WpfColor ForegroundColor { get; init; }
    public required WpfColor BorderColor { get; init; }
}

public sealed class OverlayTranslationResult
{
    public required nint TargetWindowHandle { get; init; }
    public required string TargetWindowTitle { get; init; }
    public required PixelRect TargetWindowRect { get; init; }
    public required IReadOnlyList<TranslatedOverlayItem> Items { get; init; }
    public required string EngineUsed { get; init; }
    public required long ElapsedMs { get; init; }
    public string? WarningMessage { get; init; }
}

public sealed class RegionTranslationResult
{
    public required PixelRect ScreenRect { get; init; }
    public required string SourceText { get; init; }
    public required string TranslatedText { get; init; }
    public required IReadOnlyList<TranslatedOverlayItem> Items { get; init; }
    public required string EngineUsed { get; init; }
    public required long ElapsedMs { get; init; }
    public string? WarningMessage { get; init; }
}

public sealed class TranslationHistoryEntry
{
    public required DateTime Timestamp { get; init; }
    public required string ModeLabel { get; init; }
    public required string ContextTitle { get; init; }
    public required string EngineUsed { get; init; }
    public required long ElapsedMs { get; init; }
    public required IReadOnlyList<(string Source, string Translated)> Pairs { get; init; }

    public string SummaryLine =>
        $"[{Timestamp:HH:mm:ss}] {ModeLabel} · {ContextTitle} ({Pairs.Count} 处 · {EngineUsed} · {ElapsedMs}ms)";
}
