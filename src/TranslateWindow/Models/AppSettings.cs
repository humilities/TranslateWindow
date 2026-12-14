using System.Text.Json.Serialization;

namespace TranslateWindow.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TranslationEngineMode
{
    Auto,
    LlmOnly,
    FreeOnly
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OverlayThemeMode
{
    /// <summary>Samples background pixels around each text box.</summary>
    Adaptive,
    /// <summary>Uniform dark frosted slate badges.</summary>
    DarkGlass,
    /// <summary>Uniform clean light badges.</summary>
    LightCard,
    /// <summary>High-contrast amber/indigo badges for busy game/video UIs.</summary>
    HighContrast
}

public sealed class AppSettings
{
    public TranslationEngineMode EngineMode { get; set; } = TranslationEngineMode.Auto;

    // OpenAI-compatible LLM settings
    public string LlmBaseUrl { get; set; } = "https://api.deepseek.com/v1";
    public string LlmApiKey { get; set; } = string.Empty;
    public string LlmModel { get; set; } = "deepseek-chat";
    public int LlmTimeoutSeconds { get; set; } = 25;
    public string CustomSystemPromptExtra { get; set; } = string.Empty;

    // Language & OCR settings
    public string TargetLanguage { get; set; } = "zh-CN";
    public string TargetLanguageDisplayName { get; set; } = "简体中文";
    public string PreferredOcrLanguage { get; set; } = "auto";
    public double HorizontalSplitRatio { get; set; } = 1.65;
    public bool SkipAlreadyTargetLanguage { get; set; } = true;
    public bool EnableTranslationCache { get; set; } = true;

    // Custom glossary: one "Source=Target" per line
    public string GlossaryText { get; set; } = string.Empty;

    // Hotkey settings (Win32 modifier flags: Alt=1, Ctrl=2, Shift=4, Win=8)
    public uint TranslateHotkeyModifiers { get; set; } = 0x0001; // Alt
    public uint TranslateHotkeyKey { get; set; } = 0x54;         // T

    public uint RegionHotkeyModifiers { get; set; } = 0x0001;    // Alt
    public uint RegionHotkeyKey { get; set; } = 0x53;            // S

    public uint RefreshHotkeyModifiers { get; set; } = 0x0001;   // Alt
    public uint RefreshHotkeyKey { get; set; } = 0x52;           // R

    // Overlay appearance & behavior
    public OverlayThemeMode OverlayTheme { get; set; } = OverlayThemeMode.Adaptive;
    public double OverlayOpacity { get; set; } = 0.94;
    public double FontScale { get; set; } = 1.0;
    public double BadgeCornerRadius { get; set; } = 4.0;
    public bool ShowStatusBanner { get; set; } = true;
    public bool HideWhenWindowLosFocus { get; set; } = true;

    // General
    public bool LaunchAtStartup { get; set; } = false;

    public bool HasUsableLlmConfig()
    {
        if (string.IsNullOrWhiteSpace(LlmBaseUrl) || string.IsNullOrWhiteSpace(LlmModel))
            return false;

        if (LlmBaseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
            LlmBaseUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(LlmApiKey);
    }

    public Dictionary<string, string> ParseGlossary()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(GlossaryText))
            return map;

        string[] lines = GlossaryText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            int sep = line.IndexOf('=');
            if (sep <= 0) sep = line.IndexOf("->");
            if (sep <= 0) continue;

            int valueStart = line[sep] == '=' ? sep + 1 : sep + 2;
            string key = line[..sep].Trim();
            string val = line[valueStart..].Trim();
            if (key.Length > 0 && val.Length > 0)
            {
                map[key] = val;
            }
        }
        return map;
    }

    public AppSettings Clone() => new()
    {
        EngineMode = EngineMode,
        LlmBaseUrl = LlmBaseUrl,
        LlmApiKey = LlmApiKey,
        LlmModel = LlmModel,
        LlmTimeoutSeconds = LlmTimeoutSeconds,
        CustomSystemPromptExtra = CustomSystemPromptExtra,
        TargetLanguage = TargetLanguage,
        TargetLanguageDisplayName = TargetLanguageDisplayName,
        PreferredOcrLanguage = PreferredOcrLanguage,
        HorizontalSplitRatio = HorizontalSplitRatio,
        SkipAlreadyTargetLanguage = SkipAlreadyTargetLanguage,
        EnableTranslationCache = EnableTranslationCache,
        GlossaryText = GlossaryText,
        TranslateHotkeyModifiers = TranslateHotkeyModifiers,
        TranslateHotkeyKey = TranslateHotkeyKey,
        RegionHotkeyModifiers = RegionHotkeyModifiers,
        RegionHotkeyKey = RegionHotkeyKey,
        RefreshHotkeyModifiers = RefreshHotkeyModifiers,
        RefreshHotkeyKey = RefreshHotkeyKey,
        OverlayTheme = OverlayTheme,
        OverlayOpacity = OverlayOpacity,
        FontScale = FontScale,
        BadgeCornerRadius = BadgeCornerRadius,
        ShowStatusBanner = ShowStatusBanner,
        HideWhenWindowLosFocus = HideWhenWindowLosFocus,
        LaunchAtStartup = LaunchAtStartup
    };
}
