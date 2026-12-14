using System.Drawing;
using TranslateWindow.Models;
using TranslateWindow.Services;
using Xunit;

namespace TranslateWindow.Tests;

public sealed class CoreLogicTests
{
    [Fact]
    public void SplitLineWords_SplitsMenuBarAcrossWideGaps()
    {
        var words = new[]
        {
            new WordBox("File", 10, 8, 28, 16),
            new WordBox("Edit", 80, 8, 28, 16),
            new WordBox("Open", 150, 8, 36, 16),
            new WordBox("Folder", 192, 8, 42, 16),
        };

        var segments = TextSegmentProcessor.SplitLineWords(words);

        Assert.Equal(3, segments.Count);
        Assert.Equal("File", segments[0].Text);
        Assert.Equal("Edit", segments[1].Text);
        Assert.Equal("Open Folder", segments[2].Text);
        Assert.Equal(150, segments[2].Bounds.X);
        Assert.Equal(84, segments[2].Bounds.Width);
    }

    [Fact]
    public void JoinWordsSmart_RemovesSpuriousSpacesBetweenCjkCharacters()
    {
        var words = new[]
        {
            new WordBox("设", 0, 0, 12, 14),
            new WordBox("置", 13, 0, 12, 14),
            new WordBox("Settings", 30, 0, 48, 14)
        };

        string joined = TextSegmentProcessor.JoinWordsSmart(words);
        Assert.Equal("设置 Settings", joined);
    }

    [Theory]
    [InlineData("Open Folder", "zh-CN", true, true)]
    [InlineData("Save As...", "zh-CN", true, true)]
    [InlineData("12:34", "zh-CN", true, false)]
    [InlineData("v1.2.3", "zh-CN", true, false)]
    [InlineData("100%", "zh-CN", true, false)]
    [InlineData("设置", "zh-CN", true, false)]
    [InlineData("文件管理", "zh-CN", true, false)]
    [InlineData("文件管理", "zh-CN", false, true)]
    public void ShouldTranslate_FiltersNoiseAndTargetLanguage(
        string text, string targetLang, bool skipTarget, bool expected)
    {
        Assert.Equal(expected, TextSegmentProcessor.ShouldTranslate(text, targetLang, skipTarget));
    }

    [Fact]
    public void LlmParser_ParsesMarkdownFencedJson()
    {
        string raw = """
            Here is your translation:
            ```json
            {
              "0": "文件",
              "1": "打开文件夹"
            }
            ```
            """;

        var map = LlmTranslationProvider.ParseTranslatedJsonMap(raw);
        Assert.Equal(2, map.Count);
        Assert.Equal("文件", map[0]);
        Assert.Equal("打开文件夹", map[1]);
    }

    [Theory]
    [InlineData("https://api.deepseek.com/v1", "https://api.deepseek.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/chat/completions", "https://api.openai.com/v1/chat/completions")]
    public void LlmProvider_NormalizesEndpointUrl(string input, string expected)
    {
        Assert.Equal(expected, LlmTranslationProvider.NormalizeChatCompletionsUrl(input));
    }

    [Fact]
    public void FreeProvider_ParsesGoogleGtxResponse()
    {
        string json = """[[["设置\n","Settings\n",null,null,1],["打开文件夹","Open Folder",null,null,1]],null,"en"]""";
        string parsed = FreeTranslationProvider.ParseGoogleGtxResponse(json);
        Assert.Equal("设置\n打开文件夹", parsed);
    }

    [Fact]
    public void SampleAdaptiveColors_PicksHighContrastForeground()
    {
        using var darkBmp = new Bitmap(80, 40);
        using (var g = Graphics.FromImage(darkBmp))
        {
            g.Clear(Color.FromArgb(24, 26, 32));
        }

        var (darkBg, darkFg, _) = WindowCaptureService.SampleAdaptiveColors(darkBmp, new PixelRect(10, 10, 40, 16));
        Assert.True(darkBg.R < 40);
        Assert.True(darkFg.R > 200);

        using var lightBmp = new Bitmap(80, 40);
        using (var g = Graphics.FromImage(lightBmp))
        {
            g.Clear(Color.FromArgb(245, 246, 248));
        }

        var (lightBg, lightFg, _) = WindowCaptureService.SampleAdaptiveColors(lightBmp, new PixelRect(10, 10, 40, 16));
        Assert.True(lightBg.R > 230);
        Assert.True(lightFg.R < 50);
    }

    [Fact]
    public void TranslationCache_StoresAndRetrievesByLanguage()
    {
        var cache = new TranslationCache();
        cache.Set("zh-CN", "Settings", "设置");

        Assert.True(cache.TryGet("zh-CN", "Settings", out string translated));
        Assert.Equal("设置", translated);
        Assert.False(cache.TryGet("ja", "Settings", out _));
    }

    [Fact]
    public async Task WinRtOcrService_RecognizesRenderedEnglishUiBitmap()
    {
        var ocr = new WinRtOcrService();
        var languages = ocr.GetInstalledLanguages();
        Assert.NotEmpty(languages);

        using var bmp = new Bitmap(520, 120);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            using var font = new Font("Segoe UI", 26f, FontStyle.Regular, GraphicsUnit.Pixel);
            g.DrawString("Settings", font, Brushes.Black, new PointF(24, 36));
            g.DrawString("Open Folder", font, Brushes.Black, new PointF(240, 36));
        }

        var (segments, usedLang) = await ocr.RecognizeAsync(
            bmp,
            preferredLanguageTag: "auto",
            targetLanguage: "zh-CN",
            skipAlreadyTarget: true,
            CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(usedLang));
        Assert.Equal(2, segments.Count);
        Assert.Contains(segments, s => s.Text.Contains("Settings", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(segments, s => s.Text.Contains("Open", StringComparison.OrdinalIgnoreCase));
        Assert.True(segments[1].Bounds.X > segments[0].Bounds.Right);
    }

    [Fact]
    public void ParseGlossary_ParsesEqualsArrowsAndIgnoresComments()
    {
        var settings = new AppSettings
        {
            GlossaryText = """
                # comment line
                Viewport = 视口
                Pull Request -> 拉取请求
                invalid line without separator
                Shader=着色器
                """
        };

        var map = settings.ParseGlossary();
        Assert.Equal(3, map.Count);
        Assert.Equal("视口", map["viewport"]);
        Assert.Equal("拉取请求", map["Pull Request"]);
        Assert.Equal("着色器", map["Shader"]);
    }

    [Fact]
    public void ResolveOverlayColors_RespectsFixedThemes()
    {
        using var bmp = new Bitmap(40, 40);
        var box = new PixelRect(5, 5, 20, 14);

        var (darkBg, darkFg, _) = WindowCaptureService.ResolveOverlayColors(OverlayThemeMode.DarkGlass, bmp, box);
        Assert.True(darkBg.R < 40 && darkFg.R > 220);

        var (lightBg, lightFg, _) = WindowCaptureService.ResolveOverlayColors(OverlayThemeMode.LightCard, bmp, box);
        Assert.True(lightBg.R > 230 && lightFg.R < 40);

        var (hcBg, hcFg, _) = WindowCaptureService.ResolveOverlayColors(OverlayThemeMode.HighContrast, bmp, box);
        Assert.True(hcBg.B > hcBg.R && hcFg.R > 230 && hcFg.G > 220);
    }

    [Fact]
    public void TranslationHistory_KeepsNewestFirstAndCapsSize()
    {
        var history = new TranslationHistoryService();
        for (int i = 0; i < 35; i++)
        {
            history.Add(new TranslationHistoryEntry
            {
                Timestamp = DateTime.Now,
                ModeLabel = "窗口原位",
                ContextTitle = $"Win-{i}",
                EngineUsed = "LLM",
                ElapsedMs = 100,
                Pairs = new[] { ("Settings", "设置") }
            });
        }

        var all = history.GetAll();
        Assert.Equal(30, all.Count);
        Assert.Equal("Win-34", all[0].ContextTitle);
        Assert.Equal("Win-5", all[^1].ContextTitle);
    }
}
