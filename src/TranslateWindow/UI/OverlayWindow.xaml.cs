using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TranslateWindow.Models;
using TranslateWindow.Native;
using WpfColor = System.Windows.Media.Color;
using WpfBrush = System.Windows.Media.Brush;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfFontFamily = System.Windows.Media.FontFamily;

namespace TranslateWindow.UI;

public partial class OverlayWindow : Window
{
    private static readonly WpfFontFamily UiFont = new("Microsoft YaHei UI, Segoe UI");
    private readonly DispatcherTimer _statusHideTimer;
    private nint _hwnd;
    private PixelRect _currentWindowRect;

    public bool HasActiveOverlay { get; private set; }
    public nint TargetWindowHandle { get; private set; }

    public OverlayWindow()
    {
        InitializeComponent();

        _statusHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3.2)
        };
        _statusHideTimer.Tick += (_, _) =>
        {
            _statusHideTimer.Stop();
            FadeOutStatusBanner();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        int exStyle = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TRANSPARENT
                 | NativeMethods.WS_EX_TOOLWINDOW
                 | NativeMethods.WS_EX_NOACTIVATE
                 | NativeMethods.WS_EX_TOPMOST;
        NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

        // Critical: exclude this overlay from screen captures so refreshing never re-OCRs translated text!
        NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    public void ShowLoading(nint targetHwnd, PixelRect targetRect, string message)
    {
        TargetWindowHandle = targetHwnd;
        _currentWindowRect = targetRect;
        OverlayCanvas.Children.Clear();
        HasActiveOverlay = true;

        EnsureVisibleAtPhysicalBounds(targetRect);
        ShowStatusBanner(message, WpfColor.FromRgb(96, 165, 250), autoHide: false);
    }

    public void ShowResult(OverlayTranslationResult result, double overlayOpacity, string toggleHotkeyLabel)
    {
        TargetWindowHandle = result.TargetWindowHandle;
        _currentWindowRect = result.TargetWindowRect;
        HasActiveOverlay = true;

        EnsureVisibleAtPhysicalBounds(result.TargetWindowRect);
        OverlayCanvas.Children.Clear();

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double clampedOpacity = Math.Clamp(overlayOpacity, 0.55, 1.0);

        foreach (var item in result.Items)
        {
            double x = item.PixelBounds.X / scaleX;
            double y = item.PixelBounds.Y / scaleY;
            double w = item.PixelBounds.Width / scaleX;
            double h = item.PixelBounds.Height / scaleY;

            double padX = 3.0;
            double padY = 1.5;

            double badgeLeft = Math.Max(0, x - padX);
            double badgeTop = Math.Max(0, y - padY);
            double minWidth = Math.Max(w + padX * 2, 18);
            double maxWidth = Math.Max(w * 1.45 + 16, w + 36);
            double badgeHeight = Math.Max(h + padY * 2, 17);

            double fontSize = Math.Clamp(h * 0.78, 9.5, 28.0);

            var bgColor = WpfColor.FromArgb(
                (byte)Math.Round(clampedOpacity * 255),
                item.BackgroundColor.R,
                item.BackgroundColor.G,
                item.BackgroundColor.B);

            var textBlock = new TextBlock
            {
                Text = item.TranslatedText,
                FontFamily = UiFont,
                FontSize = fontSize,
                Foreground = new WpfSolidColorBrush(item.ForegroundColor),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                TextWrapping = TextWrapping.NoWrap,
                SnapsToDevicePixels = true
            };

            var viewbox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = textBlock
            };

            var badge = new Border
            {
                Background = new WpfSolidColorBrush(bgColor),
                BorderBrush = new WpfSolidColorBrush(item.BorderColor),
                BorderThickness = new Thickness(0.75),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 0.5, 3, 0.5),
                MinWidth = minWidth,
                MaxWidth = maxWidth,
                Height = badgeHeight,
                Child = viewbox,
                IsHitTestVisible = false
            };

            Canvas.SetLeft(badge, badgeLeft);
            Canvas.SetTop(badge, badgeTop);
            OverlayCanvas.Children.Add(badge);
        }

        if (result.Items.Count == 0)
        {
            string msg = result.WarningMessage ?? "未检测到需要翻译的界面文本";
            ShowStatusBanner(msg, WpfColor.FromRgb(251, 191, 36), autoHide: true);
        }
        else
        {
            string banner = $"{result.Items.Count} 处已译 · {result.EngineUsed} · {result.ElapsedMs}ms · {toggleHotkeyLabel} 隐藏";
            WpfColor dotColor = result.WarningMessage is null
                ? WpfColor.FromRgb(52, 211, 153)
                : WpfColor.FromRgb(251, 191, 36);
            ShowStatusBanner(banner, dotColor, autoHide: true);
        }
    }

    public void ShowTransientNotice(nint targetHwnd, PixelRect targetRect, string message, bool isError = false)
    {
        TargetWindowHandle = targetHwnd;
        _currentWindowRect = targetRect;
        OverlayCanvas.Children.Clear();
        HasActiveOverlay = false;

        EnsureVisibleAtPhysicalBounds(targetRect);
        ShowStatusBanner(
            message,
            isError ? WpfColor.FromRgb(248, 113, 113) : WpfColor.FromRgb(251, 191, 36),
            autoHide: true);
    }

    public void Reposition(PixelRect newRect)
    {
        if (!HasActiveOverlay || !IsVisible)
            return;

        // If window resized significantly, clear stale positions to avoid misaligned badges
        if (Math.Abs(newRect.Width - _currentWindowRect.Width) > 12 ||
            Math.Abs(newRect.Height - _currentWindowRect.Height) > 12)
        {
            HideOverlay();
            return;
        }

        _currentWindowRect = newRect;
        EnsureVisibleAtPhysicalBounds(newRect);
    }

    public void HideOverlay()
    {
        _statusHideTimer.Stop();
        HasActiveOverlay = false;
        TargetWindowHandle = 0;
        OverlayCanvas.Children.Clear();
        StatusBanner.Visibility = Visibility.Collapsed;
        if (IsVisible)
        {
            Hide();
        }
    }

    private void EnsureVisibleAtPhysicalBounds(PixelRect rect)
    {
        if (!IsVisible)
        {
            Show();
        }

        if (_hwnd == 0)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
        }

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            rect.X,
            rect.Y,
            rect.Width,
            rect.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void ShowStatusBanner(string message, WpfColor dotColor, bool autoHide)
    {
        _statusHideTimer.Stop();
        StatusBanner.BeginAnimation(OpacityProperty, null);
        StatusBanner.Opacity = 1.0;
        StatusDot.Fill = new WpfSolidColorBrush(dotColor);
        StatusText.Text = message;
        StatusBanner.Visibility = Visibility.Visible;

        if (autoHide)
        {
            _statusHideTimer.Start();
        }
    }

    private void FadeOutStatusBanner()
    {
        var anim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(350));
        anim.Completed += (_, _) =>
        {
            StatusBanner.Visibility = Visibility.Collapsed;
            if (!HasActiveOverlay)
            {
                Hide();
            }
        };
        StatusBanner.BeginAnimation(OpacityProperty, anim);
    }
}
