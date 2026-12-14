using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TranslateWindow.Models;
using TranslateWindow.Native;
using WpfColor = System.Windows.Media.Color;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace TranslateWindow.UI;

public partial class RegionResultWindow : Window
{
    private RegionTranslationResult? _result;
    public event Action<RegionTranslationResult>? StickToOverlayRequested;

    public RegionResultWindow(PixelRect anchorScreenRect)
    {
        InitializeComponent();
        Loaded += (_, _) => PositionNearRect(anchorScreenRect);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    public void SetResult(RegionTranslationResult result)
    {
        _result = result;
        if (result.Items.Count == 0 && string.IsNullOrWhiteSpace(result.SourceText))
        {
            HeaderDot.Fill = new WpfSolidColorBrush(WpfColor.FromRgb(251, 191, 36));
            HeaderTitle.Text = "未识别到文本";
            TranslatedTextBox.Text = result.WarningMessage ?? "框选区域内没有可识别的文字。";
            MetaText.Text = $"{result.ElapsedMs}ms";
            return;
        }

        HeaderDot.Fill = new WpfSolidColorBrush(
            result.WarningMessage is null
                ? WpfColor.FromRgb(52, 211, 153)
                : WpfColor.FromRgb(251, 191, 36));
        HeaderTitle.Text = "框选翻译完成";
        TranslatedTextBox.Text = result.TranslatedText;
        SourceTextBox.Text = result.SourceText;
        MetaText.Text = $"{result.EngineUsed} · {result.ElapsedMs}ms";

        CopyButton.IsEnabled = !string.IsNullOrWhiteSpace(result.TranslatedText);
        StickOverlayButton.IsEnabled = result.Items.Count > 0;
    }

    public void SetError(string message)
    {
        HeaderDot.Fill = new WpfSolidColorBrush(WpfColor.FromRgb(248, 113, 113));
        HeaderTitle.Text = "翻译出错";
        TranslatedTextBox.Text = message;
        MetaText.Text = "请检查网络或设置";
    }

    private void PositionNearRect(PixelRect anchorPixelRect)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double targetLeft = anchorPixelRect.X / sx;
        double targetTop = anchorPixelRect.Bottom / sy + 8;

        double workRight = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        double workBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

        if (targetLeft + ActualWidth > workRight - 12)
            targetLeft = Math.Max(SystemParameters.VirtualScreenLeft + 12, workRight - ActualWidth - 12);

        if (targetTop + ActualHeight > workBottom - 12)
            targetTop = Math.Max(SystemParameters.VirtualScreenTop + 12, anchorPixelRect.Y / sy - ActualHeight - 8);

        Left = targetLeft;
        Top = targetTop;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinButton.Content = Topmost ? "已置顶" : "未置顶";
        PinButton.Opacity = Topmost ? 1.0 : 0.65;
    }

    private void ToggleSourceButton_Click(object sender, RoutedEventArgs e)
    {
        bool show = SourceSection.Visibility != Visibility.Visible;
        SourceSection.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToggleSourceButton.Content = show ? "隐藏原文" : "查看原文";
    }

    private void StickOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (_result is not null)
        {
            StickToOverlayRequested?.Invoke(_result);
            Close();
        }
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(TranslatedTextBox.Text))
            return;

        try
        {
            System.Windows.Clipboard.SetText(TranslatedTextBox.Text);
            CopyButton.Content = "已复制 ✓";
            await Task.Delay(1400);
            CopyButton.Content = "复制译文";
        }
        catch
        {
            // Ignore transient clipboard lock
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }
}
