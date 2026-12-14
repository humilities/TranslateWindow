using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using TranslateWindow.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace TranslateWindow.Services;

public sealed record OcrLanguageOption(string Tag, string DisplayName);

public sealed class WinRtOcrService
{
    public IReadOnlyList<OcrLanguageOption> GetInstalledLanguages()
    {
        return OcrEngine.AvailableRecognizerLanguages
            .Select(l => new OcrLanguageOption(l.LanguageTag, l.DisplayName))
            .ToList();
    }

    public bool HasEnglishLanguagePack()
    {
        return OcrEngine.AvailableRecognizerLanguages
            .Any(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<(List<OcrSegment> Segments, string UsedLanguageTag)> RecognizeAsync(
        Bitmap sourceBitmap,
        string preferredLanguageTag,
        string targetLanguage,
        bool skipAlreadyTarget,
        CancellationToken ct,
        double horizontalSplitRatio = 1.65)
    {
        var (engine, usedTag) = CreateEngine(preferredLanguageTag);
        if (engine is null)
        {
            throw new InvalidOperationException(
                "未检测到可用的 Windows 内置 OCR 语言包，请在 Windows 设置 -> 时间和语言 -> 语言 中安装中文或英文语言包。");
        }

        // Respect OcrEngine.MaxImageDimension (scale down if oversized, then scale coordinates back up)
        uint maxDim = OcrEngine.MaxImageDimension;
        Bitmap? resized = null;
        double scaleBack = 1.0;

        try
        {
            Bitmap workingBitmap = sourceBitmap;
            int largestSide = Math.Max(sourceBitmap.Width, sourceBitmap.Height);
            if (largestSide > maxDim && maxDim > 0)
            {
                double ratio = (double)maxDim / largestSide;
                int newW = Math.Max(1, (int)(sourceBitmap.Width * ratio));
                int newH = Math.Max(1, (int)(sourceBitmap.Height * ratio));
                resized = ResizeBitmap(sourceBitmap, newW, newH);
                workingBitmap = resized;
                scaleBack = 1.0 / ratio;
            }

            ct.ThrowIfCancellationRequested();

            using SoftwareBitmap softwareBitmap = ConvertToSoftwareBitmap(workingBitmap);
            OcrResult ocrResult = await engine.RecognizeAsync(softwareBitmap).AsTask(ct);

            var allSegments = new List<OcrSegment>();
            foreach (OcrLine line in ocrResult.Lines)
            {
                var words = line.Words
                    .Select(w => new WordBox(
                        w.Text,
                        w.BoundingRect.X,
                        w.BoundingRect.Y,
                        w.BoundingRect.Width,
                        w.BoundingRect.Height))
                    .ToList();

                var segments = TextSegmentProcessor.SplitLineWords(words, scaleBack, horizontalSplitRatio);
                foreach (var seg in segments)
                {
                    if (TextSegmentProcessor.ShouldTranslate(seg.Text, targetLanguage, skipAlreadyTarget))
                    {
                        allSegments.Add(seg);
                    }
                }
            }

            return (allSegments, usedTag);
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private static (OcrEngine? Engine, string LanguageTag) CreateEngine(string preferredLanguageTag)
    {
        var installed = OcrEngine.AvailableRecognizerLanguages;
        if (installed.Count == 0)
            return (null, string.Empty);

        // 1. Explicit user preference
        if (!string.IsNullOrWhiteSpace(preferredLanguageTag) &&
            !preferredLanguageTag.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var exact = installed.FirstOrDefault(l =>
                l.LanguageTag.Equals(preferredLanguageTag, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                var eng = OcrEngine.TryCreateFromLanguage(exact);
                if (eng is not null)
                    return (eng, exact.LanguageTag);
            }
        }

        // 2. Auto mode: prefer en-US / any en-* (best for English software UIs), otherwise first installed
        Language? english = installed.FirstOrDefault(l =>
            l.LanguageTag.Equals("en-US", StringComparison.OrdinalIgnoreCase))
            ?? installed.FirstOrDefault(l =>
                l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        if (english is not null)
        {
            var eng = OcrEngine.TryCreateFromLanguage(english);
            if (eng is not null)
                return (eng, english.LanguageTag);
        }

        var profileEngine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (profileEngine is not null)
            return (profileEngine, profileEngine.RecognizerLanguage.LanguageTag);

        var fallback = installed[0];
        return (OcrEngine.TryCreateFromLanguage(fallback), fallback.LanguageTag);
    }

    private static SoftwareBitmap ConvertToSoftwareBitmap(Bitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        var rect = new Rectangle(0, 0, width, height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

        try
        {
            int rowBytes = width * 4;
            byte[] pixels = new byte[rowBytes * height];

            if (data.Stride == rowBytes)
            {
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    nint srcRow = nint.Add(data.Scan0, y * data.Stride);
                    Marshal.Copy(srcRow, pixels, y * rowBytes, rowBytes);
                }
            }

            using var writer = new DataWriter();
            writer.WriteBytes(pixels);
            IBuffer buffer = writer.DetachBuffer();

            return SoftwareBitmap.CreateCopyFromBuffer(
                buffer,
                BitmapPixelFormat.Bgra8,
                width,
                height,
                BitmapAlphaMode.Ignore);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static Bitmap ResizeBitmap(Bitmap source, int width, int height)
    {
        var dest = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dest);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(source, 0, 0, width, height);
        return dest;
    }
}
