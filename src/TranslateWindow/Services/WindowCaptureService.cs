using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using TranslateWindow.Models;
using TranslateWindow.Native;
using WpfColor = System.Windows.Media.Color;

namespace TranslateWindow.Services;

public sealed record CapturedWindow(
    nint WindowHandle,
    string WindowTitle,
    PixelRect Bounds,
    Bitmap Bitmap) : IDisposable
{
    public void Dispose() => Bitmap.Dispose();
}

public sealed class WindowCaptureService
{
    public CapturedWindow? CaptureForegroundWindow(nint ignoreOwnProcessId)
    {
        nint hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == 0)
            return null;

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == ignoreOwnProcessId)
            return null;

        return CaptureWindow(hwnd);
    }

    public CapturedWindow? CaptureWindow(nint hwnd)
    {
        if (!NativeMethods.TryGetVisibleWindowBounds(hwnd, out var rawRect))
            return null;

        // Clamp to virtual desktop bounds to avoid copying out-of-bounds areas
        var virtualBounds = SystemInformation.VirtualScreen;
        int left = Math.Max(rawRect.Left, virtualBounds.Left);
        int top = Math.Max(rawRect.Top, virtualBounds.Top);
        int right = Math.Min(rawRect.Right, virtualBounds.Right);
        int bottom = Math.Min(rawRect.Bottom, virtualBounds.Bottom);

        int width = right - left;
        int height = bottom - top;
        if (width < 32 || height < 32)
            return null;

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            }

            string title = NativeMethods.GetWindowTitleText(hwnd);
            return new CapturedWindow(hwnd, title, new PixelRect(left, top, width, height), bitmap);
        }
        catch
        {
            bitmap.Dispose();
            return null;
        }
    }

    public (Bitmap Bitmap, PixelRect Bounds) CaptureVirtualDesktop()
    {
        var v = SystemInformation.VirtualScreen;
        var bmp = new Bitmap(v.Width, v.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(v.Left, v.Top, 0, 0, new Size(v.Width, v.Height), CopyPixelOperation.SourceCopy);
        }
        return (bmp, new PixelRect(v.Left, v.Top, v.Width, v.Height));
    }

    public static (WpfColor Background, WpfColor Foreground, WpfColor Border) ResolveOverlayColors(
        OverlayThemeMode theme,
        Bitmap bitmap,
        PixelRect box)
    {
        return theme switch
        {
            OverlayThemeMode.DarkGlass => (
                WpfColor.FromRgb(22, 26, 35),
                WpfColor.FromRgb(243, 246, 252),
                WpfColor.FromArgb(95, 148, 163, 184)),
            OverlayThemeMode.LightCard => (
                WpfColor.FromRgb(248, 250, 252),
                WpfColor.FromRgb(18, 22, 31),
                WpfColor.FromArgb(90, 100, 116, 139)),
            OverlayThemeMode.HighContrast => (
                WpfColor.FromRgb(29, 43, 83),
                WpfColor.FromRgb(254, 240, 138),
                WpfColor.FromArgb(190, 96, 165, 250)),
            _ => SampleAdaptiveColors(bitmap, box)
        };
    }

    /// <summary>
    /// Samples the outer border around an OCR bounding box to infer an adaptive badge background,
    /// high-contrast text color, and subtle border color.
    /// </summary>
    public static (WpfColor Background, WpfColor Foreground, WpfColor Border) SampleAdaptiveColors(
        Bitmap bitmap,
        PixelRect box)
    {
        var rSamples = new List<byte>(24);
        var gSamples = new List<byte>(24);
        var bSamples = new List<byte>(24);

        int maxX = bitmap.Width - 1;
        int maxY = bitmap.Height - 1;

        int pad = 3;
        int x0 = Math.Clamp(box.X - pad, 0, maxX);
        int x1 = Math.Clamp(box.Right + pad, 0, maxX);
        int y0 = Math.Clamp(box.Y - pad, 0, maxY);
        int y1 = Math.Clamp(box.Bottom + pad, 0, maxY);

        void SamplePoint(int px, int py)
        {
            var c = bitmap.GetPixel(px, py);
            rSamples.Add(c.R);
            gSamples.Add(c.G);
            bSamples.Add(c.B);
        }

        const int horizontalSamples = 8;
        for (int i = 0; i <= horizontalSamples; i++)
        {
            int px = x0 + (x1 - x0) * i / horizontalSamples;
            SamplePoint(px, y0);
            SamplePoint(px, y1);
        }

        int midY = (y0 + y1) / 2;
        SamplePoint(x0, midY);
        SamplePoint(x1, midY);

        byte r = Median(rSamples);
        byte g = Median(gSamples);
        byte b = Median(bSamples);

        double luminance = 0.299 * r + 0.587 * g + 0.114 * b;

        if (luminance < 140)
        {
            // Dark theme UI
            var bg = WpfColor.FromRgb(r, g, b);
            var fg = WpfColor.FromRgb(243, 245, 250);
            var border = WpfColor.FromArgb(75, 255, 255, 255);
            return (bg, fg, border);
        }
        else
        {
            // Light theme UI
            var bg = WpfColor.FromRgb(r, g, b);
            var fg = WpfColor.FromRgb(22, 24, 29);
            var border = WpfColor.FromArgb(55, 0, 0, 0);
            return (bg, fg, border);
        }
    }

    private static byte Median(List<byte> values)
    {
        if (values.Count == 0) return 32;
        values.Sort();
        return values[values.Count / 2];
    }
}
