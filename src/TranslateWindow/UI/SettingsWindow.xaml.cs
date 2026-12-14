using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TranslateWindow.Models;
using TranslateWindow.Native;
using TranslateWindow.Services;
using WpfColor = System.Windows.Media.Color;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace TranslateWindow.UI;

public partial class SettingsWindow : Window
{
    private sealed record ComboOption<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }

    private readonly SettingsService _settingsService;
    private readonly WinRtOcrService _ocrService;
    private readonly LlmTranslationProvider _llmProvider;

    public SettingsWindow(
        SettingsService settingsService,
        WinRtOcrService ocrService,
        LlmTranslationProvider llmProvider)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _ocrService = ocrService;
        _llmProvider = llmProvider;

        PopulateDropdowns();
        LoadFromSettings(_settingsService.Current);
        ConfigPathHint.Text = $"配置: {_settingsService.SettingsFilePath}";
    }

    private void PopulateDropdowns()
    {
        EngineModeCombo.ItemsSource = new[]
        {
            new ComboOption<TranslationEngineMode>("自动（优先 LLM，未配置/失败时降级免费翻译）", TranslationEngineMode.Auto),
            new ComboOption<TranslationEngineMode>("仅使用 LLM API（OpenAI 兼容）", TranslationEngineMode.LlmOnly),
            new ComboOption<TranslationEngineMode>("仅使用免费在线翻译（免 API Key）", TranslationEngineMode.FreeOnly)
        };

        TargetLangCombo.ItemsSource = new[]
        {
            new ComboOption<(string Code, string Name)>("简体中文 (zh-CN)", ("zh-CN", "简体中文")),
            new ComboOption<(string Code, string Name)>("繁體中文 (zh-TW)", ("zh-TW", "繁體中文")),
            new ComboOption<(string Code, string Name)>("English (en)", ("en", "English")),
            new ComboOption<(string Code, string Name)>("日本語 (ja)", ("ja", "日本語")),
            new ComboOption<(string Code, string Name)>("한국어 (ko)", ("ko", "한국어"))
        };

        var ocrOptions = new List<ComboOption<string>>
        {
            new("自动（优先英文 en-US，否则系统默认）", "auto")
        };
        foreach (var lang in _ocrService.GetInstalledLanguages())
        {
            ocrOptions.Add(new ComboOption<string>($"{lang.DisplayName} ({lang.Tag})", lang.Tag));
        }
        OcrLangCombo.ItemsSource = ocrOptions;
        EnglishOcrHintPanel.Visibility = _ocrService.HasEnglishLanguagePack()
            ? Visibility.Collapsed
            : Visibility.Visible;

        var modifierOptions = new[]
        {
            new ComboOption<uint>("Alt", NativeMethods.MOD_ALT),
            new ComboOption<uint>("Ctrl + Alt", NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT),
            new ComboOption<uint>("Ctrl + Shift", NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT),
            new ComboOption<uint>("Alt + Shift", NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT)
        };
        TranslateModCombo.ItemsSource = modifierOptions;
        RefreshModCombo.ItemsSource = modifierOptions;

        var keyOptions = new List<ComboOption<uint>>();
        for (char c = 'A'; c <= 'Z'; c++)
        {
            keyOptions.Add(new ComboOption<uint>(c.ToString(), c));
        }
        for (int f = 1; f <= 12; f++)
        {
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(Key.F1 + (f - 1));
            keyOptions.Add(new ComboOption<uint>($"F{f}", vk));
        }
        TranslateKeyCombo.ItemsSource = keyOptions;
        RefreshKeyCombo.ItemsSource = keyOptions;
    }

    private void LoadFromSettings(AppSettings s)
    {
        SelectComboValue(EngineModeCombo, s.EngineMode);
        BaseUrlBox.Text = s.LlmBaseUrl;
        ApiKeyBox.Password = s.LlmApiKey;
        ModelBox.Text = s.LlmModel;

        SelectComboItem(TargetLangCombo, item =>
            item is ComboOption<(string Code, string Name)> opt &&
            opt.Value.Code.Equals(s.TargetLanguage, StringComparison.OrdinalIgnoreCase));

        SelectComboValue(OcrLangCombo, s.PreferredOcrLanguage);
        SkipTargetLangCheck.IsChecked = s.SkipAlreadyTargetLanguage;
        EnableCacheCheck.IsChecked = s.EnableTranslationCache;

        SelectComboValue(TranslateModCombo, s.TranslateHotkeyModifiers);
        SelectComboValue(TranslateKeyCombo, s.TranslateHotkeyKey);
        SelectComboValue(RefreshModCombo, s.RefreshHotkeyModifiers);
        SelectComboValue(RefreshKeyCombo, s.RefreshHotkeyKey);

        OpacitySlider.Value = Math.Clamp(s.OverlayOpacity, 0.60, 1.00);
        OpacityValueText.Text = $"{(int)Math.Round(OpacitySlider.Value * 100)}%";
        HideOnBlurCheck.IsChecked = s.HideWhenWindowLosFocus;
    }

    private AppSettings BuildSettingsFromForm()
    {
        var s = _settingsService.Current.Clone();

        if (EngineModeCombo.SelectedItem is ComboOption<TranslationEngineMode> modeOpt)
            s.EngineMode = modeOpt.Value;

        s.LlmBaseUrl = BaseUrlBox.Text.Trim();
        s.LlmApiKey = ApiKeyBox.Password.Trim();
        s.LlmModel = ModelBox.Text.Trim();

        if (TargetLangCombo.SelectedItem is ComboOption<(string Code, string Name)> langOpt)
        {
            s.TargetLanguage = langOpt.Value.Code;
            s.TargetLanguageDisplayName = langOpt.Value.Name;
        }

        if (OcrLangCombo.SelectedItem is ComboOption<string> ocrOpt)
            s.PreferredOcrLanguage = ocrOpt.Value;

        s.SkipAlreadyTargetLanguage = SkipTargetLangCheck.IsChecked == true;
        s.EnableTranslationCache = EnableCacheCheck.IsChecked == true;

        if (TranslateModCombo.SelectedItem is ComboOption<uint> tMod)
            s.TranslateHotkeyModifiers = tMod.Value;
        if (TranslateKeyCombo.SelectedItem is ComboOption<uint> tKey)
            s.TranslateHotkeyKey = tKey.Value;

        if (RefreshModCombo.SelectedItem is ComboOption<uint> rMod)
            s.RefreshHotkeyModifiers = rMod.Value;
        if (RefreshKeyCombo.SelectedItem is ComboOption<uint> rKey)
            s.RefreshHotkeyKey = rKey.Value;

        s.OverlayOpacity = Math.Round(OpacitySlider.Value, 2);
        s.HideWhenWindowLosFocus = HideOnBlurCheck.IsChecked == true;

        return s;
    }

    private void PresetDeepSeek_Click(object sender, RoutedEventArgs e)
    {
        BaseUrlBox.Text = "https://api.deepseek.com/v1";
        ModelBox.Text = "deepseek-chat";
    }

    private void PresetGemini_Click(object sender, RoutedEventArgs e)
    {
        BaseUrlBox.Text = "https://generativelanguage.googleapis.com/v1beta/openai";
        ModelBox.Text = "gemini-2.5-flash";
    }

    private void PresetOpenAi_Click(object sender, RoutedEventArgs e)
    {
        BaseUrlBox.Text = "https://api.openai.com/v1";
        ModelBox.Text = "gpt-4o-mini";
    }

    private void PresetOllama_Click(object sender, RoutedEventArgs e)
    {
        BaseUrlBox.Text = "http://localhost:11434/v1";
        ModelBox.Text = "qwen2.5:7b";
    }

    private async void TestLlmButton_Click(object sender, RoutedEventArgs e)
    {
        var candidate = BuildSettingsFromForm();
        if (!candidate.HasUsableLlmConfig())
        {
            TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(251, 191, 36));
            TestStatusText.Text = "请先填写 Base URL、模型名与 API Key（本地 Ollama 除外）。";
            return;
        }

        TestLlmButton.IsEnabled = false;
        TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(147, 197, 253));
        TestStatusText.Text = "正在测试连接...";

        try
        {
            string translated = await _llmProvider.TestConnectionAsync(candidate, CancellationToken.None);
            TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(52, 211, 153));
            TestStatusText.Text = $"连接成功！\"Settings\" → \"{translated}\"";
        }
        catch (Exception ex)
        {
            TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(248, 113, 113));
            TestStatusText.Text = $"失败: {ex.Message}";
        }
        finally
        {
            TestLlmButton.IsEnabled = true;
        }
    }

    private void OpenWindowsLanguageSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open failure
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityValueText is not null)
        {
            OpacityValueText.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var updated = BuildSettingsFromForm();
        if (updated.TranslateHotkeyModifiers == updated.RefreshHotkeyModifiers &&
            updated.TranslateHotkeyKey == updated.RefreshHotkeyKey)
        {
            System.Windows.MessageBox.Show(
                "「翻译/隐藏」和「强制刷新」不能使用相同的快捷键。",
                "快捷键冲突",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _settingsService.Save(updated);
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static void SelectComboValue<T>(System.Windows.Controls.ComboBox combo, T target)
    {
        SelectComboItem(combo, item =>
            item is ComboOption<T> opt && EqualityComparer<T>.Default.Equals(opt.Value, target));
    }

    private static void SelectComboItem(System.Windows.Controls.ComboBox combo, Func<object, bool> predicate)
    {
        if (combo.ItemsSource is null) return;
        foreach (var item in combo.ItemsSource)
        {
            if (predicate(item))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }
}
