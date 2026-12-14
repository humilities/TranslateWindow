using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
    private readonly TranslationCache _cache;
    private readonly TranslationHistoryService _historyService;

    private bool _isInitializing = true;
    private bool _apiKeyVisible;

    // Hotkey capture state
    private uint _translateMod;
    private uint _translateVk;
    private uint _regionMod;
    private uint _regionVk;
    private uint _refreshMod;
    private uint _refreshVk;
    private System.Windows.Controls.Button? _capturingButton;

    public SettingsWindow(
        SettingsService settingsService,
        WinRtOcrService ocrService,
        LlmTranslationProvider llmProvider,
        TranslationCache cache,
        TranslationHistoryService historyService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _ocrService = ocrService;
        _llmProvider = llmProvider;
        _cache = cache;
        _historyService = historyService;

        PopulateDropdowns();
        LoadFromSettings(_settingsService.Current);
        RefreshHistoryList();
        RefreshSidebarSummary();
        _isInitializing = false;
        UpdateLivePreview();

        _historyService.HistoryUpdated += OnHistoryUpdated;
        Closed += (_, _) => _historyService.HistoryUpdated -= OnHistoryUpdated;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeMethods.ApplyDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    private void PopulateDropdowns()
    {
        EngineModeCombo.ItemsSource = new[]
        {
            new ComboOption<TranslationEngineMode>("自动（优先 LLM，未配置/失败时自动降级免费翻译）", TranslationEngineMode.Auto),
            new ComboOption<TranslationEngineMode>("仅使用 LLM API（OpenAI 兼容接口）", TranslationEngineMode.LlmOnly),
            new ComboOption<TranslationEngineMode>("仅使用免费在线翻译（无需 API Key）", TranslationEngineMode.FreeOnly)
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

        OverlayThemeCombo.ItemsSource = new[]
        {
            new ComboOption<OverlayThemeMode>("自动取色（融合原软件深/浅界面背景）", OverlayThemeMode.Adaptive),
            new ComboOption<OverlayThemeMode>("深色磨砂（统一深蓝灰底 + 亮白字）", OverlayThemeMode.DarkGlass),
            new ComboOption<OverlayThemeMode>("浅色卡片（统一浅白底 + 深墨字）", OverlayThemeMode.LightCard),
            new ComboOption<OverlayThemeMode>("高对比醒目（深靛底 + 明黄字，适合游戏/视频）", OverlayThemeMode.HighContrast)
        };
    }

    private void LoadFromSettings(AppSettings s)
    {
        SelectComboValue(EngineModeCombo, s.EngineMode);
        BaseUrlBox.Text = s.LlmBaseUrl;
        ApiKeyBox.Password = s.LlmApiKey;
        ApiKeyPlainBox.Text = s.LlmApiKey;
        ModelBox.Text = s.LlmModel;
        TimeoutBox.Text = s.LlmTimeoutSeconds.ToString();
        CustomPromptBox.Text = s.CustomSystemPromptExtra;

        SelectComboItem(TargetLangCombo, item =>
            item is ComboOption<(string Code, string Name)> opt &&
            opt.Value.Code.Equals(s.TargetLanguage, StringComparison.OrdinalIgnoreCase));

        SelectComboValue(OcrLangCombo, s.PreferredOcrLanguage);
        SplitRatioSlider.Value = Math.Clamp(s.HorizontalSplitRatio, 1.0, 3.0);
        SplitRatioValueText.Text = $"{SplitRatioSlider.Value:0.00}x";
        SkipTargetLangCheck.IsChecked = s.SkipAlreadyTargetLanguage;
        EnableCacheCheck.IsChecked = s.EnableTranslationCache;
        GlossaryBox.Text = s.GlossaryText;

        SelectComboValue(OverlayThemeCombo, s.OverlayTheme);
        OpacitySlider.Value = Math.Clamp(s.OverlayOpacity, 0.60, 1.00);
        FontScaleSlider.Value = Math.Clamp(s.FontScale, 0.80, 1.30);
        CornerRadiusSlider.Value = Math.Clamp(s.BadgeCornerRadius, 0, 9);
        HideOnBlurCheck.IsChecked = s.HideWhenWindowLosFocus;
        ShowStatusBannerCheck.IsChecked = s.ShowStatusBanner;

        _translateMod = s.TranslateHotkeyModifiers;
        _translateVk = s.TranslateHotkeyKey;
        _regionMod = s.RegionHotkeyModifiers;
        _regionVk = s.RegionHotkeyKey;
        _refreshMod = s.RefreshHotkeyModifiers;
        _refreshVk = s.RefreshHotkeyKey;
        RefreshHotkeyButtonLabels();

        LaunchAtStartupCheck.IsChecked = StartupService.IsEnabled();
        FooterHintText.Text = $"配置文件: {_settingsService.SettingsFilePath}";
    }

    private AppSettings BuildSettingsFromForm()
    {
        var s = _settingsService.Current.Clone();

        if (EngineModeCombo.SelectedItem is ComboOption<TranslationEngineMode> modeOpt)
            s.EngineMode = modeOpt.Value;

        s.LlmBaseUrl = BaseUrlBox.Text.Trim();
        s.LlmApiKey = (_apiKeyVisible ? ApiKeyPlainBox.Text : ApiKeyBox.Password).Trim();
        s.LlmModel = ModelBox.Text.Trim();
        s.LlmTimeoutSeconds = int.TryParse(TimeoutBox.Text.Trim(), out int sec) ? Math.Clamp(sec, 5, 120) : 25;
        s.CustomSystemPromptExtra = CustomPromptBox.Text.Trim();

        if (TargetLangCombo.SelectedItem is ComboOption<(string Code, string Name)> langOpt)
        {
            s.TargetLanguage = langOpt.Value.Code;
            s.TargetLanguageDisplayName = langOpt.Value.Name;
        }

        if (OcrLangCombo.SelectedItem is ComboOption<string> ocrOpt)
            s.PreferredOcrLanguage = ocrOpt.Value;

        s.HorizontalSplitRatio = Math.Round(SplitRatioSlider.Value, 2);
        s.SkipAlreadyTargetLanguage = SkipTargetLangCheck.IsChecked == true;
        s.EnableTranslationCache = EnableCacheCheck.IsChecked == true;
        s.GlossaryText = GlossaryBox.Text.Trim();

        if (OverlayThemeCombo.SelectedItem is ComboOption<OverlayThemeMode> themeOpt)
            s.OverlayTheme = themeOpt.Value;

        s.OverlayOpacity = Math.Round(OpacitySlider.Value, 2);
        s.FontScale = Math.Round(FontScaleSlider.Value, 2);
        s.BadgeCornerRadius = Math.Round(CornerRadiusSlider.Value, 1);
        s.HideWhenWindowLosFocus = HideOnBlurCheck.IsChecked == true;
        s.ShowStatusBanner = ShowStatusBannerCheck.IsChecked == true;

        s.TranslateHotkeyModifiers = _translateMod;
        s.TranslateHotkeyKey = _translateVk;
        s.RegionHotkeyModifiers = _regionMod;
        s.RegionHotkeyKey = _regionVk;
        s.RefreshHotkeyModifiers = _refreshMod;
        s.RefreshHotkeyKey = _refreshVk;

        s.LaunchAtStartup = LaunchAtStartupCheck.IsChecked == true;

        return s;
    }

    // ==================== Navigation ====================
    private void NavChanged(object sender, RoutedEventArgs e)
    {
        if (PageEngine is null) return;
        PageEngine.Visibility = NavEngine.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageOcr.Visibility = NavOcr.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = NavAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageHotkeys.Visibility = NavHotkeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavGeneral.IsChecked == true)
        {
            RefreshHistoryList();
            RefreshSidebarSummary();
        }
    }

    private void RefreshSidebarSummary()
    {
        var cur = _settingsService.Current;
        string engineLabel = cur.EngineMode == TranslationEngineMode.FreeOnly
            ? "引擎: 免费在线翻译"
            : (cur.HasUsableLlmConfig() ? $"引擎: {cur.LlmModel}" : "引擎: 自动 (免费兜底)");
        SidebarEngineStatus.Text = engineLabel;
        SidebarCacheStatus.Text = $"已缓存 {_cache.Count} 条短语";
    }

    // ==================== LLM Presets & Test ====================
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

    private void PresetSiliconFlow_Click(object sender, RoutedEventArgs e)
    {
        BaseUrlBox.Text = "https://api.siliconflow.cn/v1";
        ModelBox.Text = "Qwen/Qwen2.5-7B-Instruct";
    }

    private void PresetOllama_Click(object sender, RoutedEventArgs e)
    {
        BaseUrlBox.Text = "http://localhost:11434/v1";
        ModelBox.Text = "qwen2.5:7b";
    }

    private void ToggleApiKeyVisibility_Click(object sender, RoutedEventArgs e)
    {
        _apiKeyVisible = !_apiKeyVisible;
        if (_apiKeyVisible)
        {
            ApiKeyPlainBox.Text = ApiKeyBox.Password;
            ApiKeyBox.Visibility = Visibility.Collapsed;
            ApiKeyPlainBox.Visibility = Visibility.Visible;
            ToggleApiKeyVisibilityBtn.Content = "隐藏";
        }
        else
        {
            ApiKeyBox.Password = ApiKeyPlainBox.Text;
            ApiKeyPlainBox.Visibility = Visibility.Collapsed;
            ApiKeyBox.Visibility = Visibility.Visible;
            ToggleApiKeyVisibilityBtn.Content = "显示";
        }
    }

    private async void TestLlmButton_Click(object sender, RoutedEventArgs e)
    {
        var candidate = BuildSettingsFromForm();
        if (!candidate.HasUsableLlmConfig())
        {
            TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(251, 191, 36));
            TestStatusText.Text = "请先填写 Base URL、模型名与 API Key（本地 Ollama 无需 Key）。";
            return;
        }

        TestLlmButton.IsEnabled = false;
        TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(147, 197, 253));
        TestStatusText.Text = "正在测试连接...";
        var sw = Stopwatch.StartNew();

        try
        {
            string translated = await _llmProvider.TestConnectionAsync(candidate, CancellationToken.None);
            sw.Stop();
            TestStatusText.Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(52, 211, 153));
            TestStatusText.Text = $"连接成功 ({sw.ElapsedMilliseconds}ms)：\"Settings\" → \"{translated}\"";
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

    // ==================== OCR & Glossary ====================
    private void OpenWindowsLanguageSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
        }
        catch { }
    }

    private void SplitRatioSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SplitRatioValueText is not null)
            SplitRatioValueText.Text = $"{e.NewValue:0.00}x";
    }

    private void FillGlossarySample_Click(object sender, RoutedEventArgs e)
    {
        string sample = """
            # 示例术语表（每行 原文=译文）
            Viewport=视口
            Shader=着色器
            Commit=提交
            Branch=分支
            Workspace=工作区
            """;
        GlossaryBox.Text = string.IsNullOrWhiteSpace(GlossaryBox.Text)
            ? sample
            : GlossaryBox.Text.TrimEnd() + Environment.NewLine + sample;
    }

    // ==================== Live Appearance Preview ====================
    private void AppearanceControl_Changed(object sender, SelectionChangedEventArgs e) => UpdateLivePreview();
    private void AppearanceSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateLivePreview();

    private void UpdateLivePreview()
    {
        if (_isInitializing || OpacityValueText is null)
            return;

        double opacity = OpacitySlider.Value;
        double fontScale = FontScaleSlider.Value;
        double radius = CornerRadiusSlider.Value;

        OpacityValueText.Text = $"{(int)Math.Round(opacity * 100)}%";
        FontScaleValueText.Text = $"{(int)Math.Round(fontScale * 100)}%";
        CornerRadiusValueText.Text = $"{radius:0.0}px";

        OverlayThemeMode mode = OverlayThemeCombo.SelectedItem is ComboOption<OverlayThemeMode> opt
            ? opt.Value
            : OverlayThemeMode.Adaptive;

        byte alpha = (byte)Math.Round(opacity * 255);
        double previewFontSize = Math.Round(12.5 * fontScale, 1);
        var corner = new CornerRadius(radius);

        var (darkBg, darkFg, darkBd) = mode switch
        {
            OverlayThemeMode.LightCard => (WpfColor.FromArgb(alpha, 248, 250, 252), WpfColor.FromRgb(18, 22, 31), WpfColor.FromArgb(90, 100, 116, 139)),
            OverlayThemeMode.HighContrast => (WpfColor.FromArgb(alpha, 29, 43, 83), WpfColor.FromRgb(254, 240, 138), WpfColor.FromArgb(190, 96, 165, 250)),
            OverlayThemeMode.DarkGlass => (WpfColor.FromArgb(alpha, 22, 26, 35), WpfColor.FromRgb(243, 246, 252), WpfColor.FromArgb(95, 148, 163, 184)),
            _ => (WpfColor.FromArgb(alpha, 30, 32, 40), WpfColor.FromRgb(243, 245, 250), WpfColor.FromArgb(75, 255, 255, 255))
        };

        var (lightBg, lightFg, lightBd) = mode switch
        {
            OverlayThemeMode.DarkGlass => (WpfColor.FromArgb(alpha, 22, 26, 35), WpfColor.FromRgb(243, 246, 252), WpfColor.FromArgb(95, 148, 163, 184)),
            OverlayThemeMode.HighContrast => (WpfColor.FromArgb(alpha, 29, 43, 83), WpfColor.FromRgb(254, 240, 138), WpfColor.FromArgb(190, 96, 165, 250)),
            OverlayThemeMode.LightCard => (WpfColor.FromArgb(alpha, 248, 250, 252), WpfColor.FromRgb(18, 22, 31), WpfColor.FromArgb(90, 100, 116, 139)),
            _ => (WpfColor.FromArgb(alpha, 243, 244, 246), WpfColor.FromRgb(22, 24, 29), WpfColor.FromArgb(60, 0, 0, 0))
        };

        ApplyPreviewStyle(new[] { PreviewDarkBadge1, PreviewDarkBadge2, PreviewDarkBadge3 },
                          new[] { PreviewDarkText1, PreviewDarkText2, PreviewDarkText3 },
                          darkBg, darkFg, darkBd, corner, previewFontSize);

        ApplyPreviewStyle(new[] { PreviewLightBadge1, PreviewLightBadge2, PreviewLightBadge3 },
                          new[] { PreviewLightText1, PreviewLightText2, PreviewLightText3 },
                          lightBg, lightFg, lightBd, corner, previewFontSize);
    }

    private static void ApplyPreviewStyle(
        Border[] badges,
        TextBlock[] texts,
        WpfColor bg,
        WpfColor fg,
        WpfColor bd,
        CornerRadius corner,
        double fontSize)
    {
        var bgBrush = new WpfSolidColorBrush(bg);
        var fgBrush = new WpfSolidColorBrush(fg);
        var bdBrush = new WpfSolidColorBrush(bd);

        foreach (var b in badges)
        {
            b.Background = bgBrush;
            b.BorderBrush = bdBrush;
            b.CornerRadius = corner;
        }
        foreach (var t in texts)
        {
            t.Foreground = fgBrush;
            t.FontSize = fontSize;
        }
    }

    // ==================== Interactive Hotkey Recorder ====================
    private void RefreshHotkeyButtonLabels()
    {
        HotkeyTranslateBtn.Content = GlobalHotkeyService.FormatHotkey(_translateMod, _translateVk);
        HotkeyRegionBtn.Content = GlobalHotkeyService.FormatHotkey(_regionMod, _regionVk);
        HotkeyRefreshBtn.Content = GlobalHotkeyService.FormatHotkey(_refreshMod, _refreshVk);
    }

    private void HotkeyCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        _capturingButton = btn;
        btn.Content = "请按下组合键...";
        btn.Focus();
    }

    private void HotkeyCaptureBtn_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_capturingButton is not null)
        {
            _capturingButton = null;
            RefreshHotkeyButtonLabels();
        }
    }

    private void HotkeyCaptureBtn_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_capturingButton is null) return;
        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _capturingButton = null;
            RefreshHotkeyButtonLabels();
            return;
        }

        // Ignore pure modifier presses
        if (key is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        uint mods = 0;
        var km = Keyboard.Modifiers;
        if ((km & ModifierKeys.Alt) != 0) mods |= NativeMethods.MOD_ALT;
        if ((km & ModifierKeys.Control) != 0) mods |= NativeMethods.MOD_CONTROL;
        if ((km & ModifierKeys.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
        if ((km & ModifierKeys.Windows) != 0) mods |= NativeMethods.MOD_WIN;

        if (mods == 0)
        {
            _capturingButton.Content = "需含 Alt/Ctrl/Shift";
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;

        if (_capturingButton == HotkeyTranslateBtn)
        {
            _translateMod = mods;
            _translateVk = vk;
        }
        else if (_capturingButton == HotkeyRegionBtn)
        {
            _regionMod = mods;
            _regionVk = vk;
        }
        else if (_capturingButton == HotkeyRefreshBtn)
        {
            _refreshMod = mods;
            _refreshVk = vk;
        }

        _capturingButton = null;
        RefreshHotkeyButtonLabels();
    }

    private void ResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        _translateMod = NativeMethods.MOD_ALT; _translateVk = 0x54; // Alt+T
        _regionMod = NativeMethods.MOD_ALT; _regionVk = 0x53;       // Alt+S
        _refreshMod = NativeMethods.MOD_ALT; _refreshVk = 0x52;     // Alt+R
        _capturingButton = null;
        RefreshHotkeyButtonLabels();
    }

    // ==================== General & History ====================
    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        string? dir = Path.GetDirectoryName(_settingsService.SettingsFilePath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
    }

    private void ClearCacheBtn_Click(object sender, RoutedEventArgs e)
    {
        _cache.Clear();
        RefreshSidebarSummary();
        ClearCacheBtn.Content = "缓存已清空 ✓";
    }

    private void OnHistoryUpdated() => Dispatcher.BeginInvoke(RefreshHistoryList);

    private void RefreshHistoryList()
    {
        var entries = _historyService.GetAll();
        HistoryListBox.ItemsSource = entries;
        HistoryListBox.DisplayMemberPath = nameof(TranslationHistoryEntry.SummaryLine);
        if (entries.Count == 0)
        {
            HistoryDetailBox.Text = "暂无历史记录，使用 Alt+T 或 Alt+S 翻译后会显示在这里。";
        }
        else if (HistoryListBox.SelectedIndex < 0)
        {
            HistoryListBox.SelectedIndex = 0;
        }
    }

    private void HistoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is TranslationHistoryEntry entry)
        {
            HistoryDetailBox.Text = string.Join(
                Environment.NewLine,
                entry.Pairs.Select(p => $"{p.Source}  →  {p.Translated}"));
        }
    }

    private void CopySelectedHistory_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is TranslationHistoryEntry entry)
        {
            string text = string.Join(Environment.NewLine, entry.Pairs.Select(p => p.Translated));
            try { System.Windows.Clipboard.SetText(text); } catch { }
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _historyService.Clear();
    }

    // ==================== Save / Cancel ====================
    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var updated = BuildSettingsFromForm();

        var hotkeySet = new HashSet<(uint, uint)>
        {
            (updated.TranslateHotkeyModifiers, updated.TranslateHotkeyKey),
            (updated.RegionHotkeyModifiers, updated.RegionHotkeyKey),
            (updated.RefreshHotkeyModifiers, updated.RefreshHotkeyKey)
        };
        if (hotkeySet.Count < 3)
        {
            System.Windows.MessageBox.Show(
                "三个全局快捷键不能重复，请修改后再保存。",
                "快捷键冲突",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        StartupService.SetEnabled(updated.LaunchAtStartup);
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
