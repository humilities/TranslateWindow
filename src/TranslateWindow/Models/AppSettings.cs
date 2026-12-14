using System.Text.Json.Serialization;

namespace TranslateWindow.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TranslationEngineMode
{
    /// <summary>
    /// Use LLM API when API Key (or local endpoint) is configured, otherwise fall back to Free translation.
    /// </summary>
    Auto,
    LlmOnly,
    FreeOnly
}

public sealed class AppSettings
{
    public TranslationEngineMode EngineMode { get; set; } = TranslationEngineMode.Auto;

    // OpenAI-compatible LLM settings
    public string LlmBaseUrl { get; set; } = "https://api.deepseek.com/v1";
    public string LlmApiKey { get; set; } = string.Empty;
    public string LlmModel { get; set; } = "deepseek-chat";
    public int LlmTimeoutSeconds { get; set; } = 25;

    // Language settings
    public string TargetLanguage { get; set; } = "zh-CN";
    public string TargetLanguageDisplayName { get; set; } = "简体中文";
    public string PreferredOcrLanguage { get; set; } = "auto"; // "auto" prefers en-US, falls back to installed

    // Hotkey settings (virtual key codes + Win32 modifier flags)
    // Modifiers: Alt=1, Ctrl=2, Shift=4, Win=8
    public uint TranslateHotkeyModifiers { get; set; } = 0x0001; // Alt
    public uint TranslateHotkeyKey { get; set; } = 0x54;         // T

    public uint RefreshHotkeyModifiers { get; set; } = 0x0001;   // Alt
    public uint RefreshHotkeyKey { get; set; } = 0x52;           // R

    // Overlay appearance & behavior
    public double OverlayOpacity { get; set; } = 0.94;
    public bool HideWhenWindowLosFocus { get; set; } = true;
    public bool SkipAlreadyTargetLanguage { get; set; } = true;
    public bool EnableTranslationCache { get; set; } = true;

    public bool HasUsableLlmConfig()
    {
        if (string.IsNullOrWhiteSpace(LlmBaseUrl) || string.IsNullOrWhiteSpace(LlmModel))
            return false;

        // Local endpoints (Ollama / LM Studio / vLLM) may not require an API key
        if (LlmBaseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
            LlmBaseUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(LlmApiKey);
    }

    public AppSettings Clone() => new()
    {
        EngineMode = EngineMode,
        LlmBaseUrl = LlmBaseUrl,
        LlmApiKey = LlmApiKey,
        LlmModel = LlmModel,
        LlmTimeoutSeconds = LlmTimeoutSeconds,
        TargetLanguage = TargetLanguage,
        TargetLanguageDisplayName = TargetLanguageDisplayName,
        PreferredOcrLanguage = PreferredOcrLanguage,
        TranslateHotkeyModifiers = TranslateHotkeyModifiers,
        TranslateHotkeyKey = TranslateHotkeyKey,
        RefreshHotkeyModifiers = RefreshHotkeyModifiers,
        RefreshHotkeyKey = RefreshHotkeyKey,
        OverlayOpacity = OverlayOpacity,
        HideWhenWindowLosFocus = HideWhenWindowLosFocus,
        SkipAlreadyTargetLanguage = SkipAlreadyTargetLanguage,
        EnableTranslationCache = EnableTranslationCache
    };
}
