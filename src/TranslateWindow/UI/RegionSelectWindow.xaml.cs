using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TranslateWindow.Models;
using TranslateWindow.Native;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace TranslateWindow.UI;

public sealed record RegionSelectionOutput(Bitmap CroppedBitmap, PixelRect ScreenPixelRect);

public partial class RegionSelectWindow : Window
{
    private readonly Bitmap _desktopBitmap;
    private readonly PixelRect _desktopBounds;
    private bool _isDragging;
    private WpfPoint _startDip;
    private WpfRect _currentDipRect;

    public RegionSelectionOutput? SelectionResult { get; private set; }

    public RegionSelectWindow(Bitmap desktopBitmap, PixelRect desktopBounds)
    {
        InitializeComponent();
        _desktopBitmap = desktopBitmap;
        _desktopBounds = desktopBounds;

        BackdropImage.Source = ToBitmapSource(desktopBitmap);
        Loaded += (_, _) =>
        {
            UpdateScrim(WpfRect.Empty);
            Activate();
            Focus();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            _desktopBounds.X,
            _desktopBounds.Y,
            _desktopBounds.Width,
            _desktopBounds.Height,
            NativeMethods.SWP_SHOWWINDOW);
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SelectionResult = null;
            DialogResult = false;
            Close();
        }
    }

    private void RootGrid_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        SelectionResult = null;
        DialogResult = false;
        Close();
    }

    private void RootGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        _startDip = e.GetPosition(RootGrid);
        _currentDipRect = new WpfRect(_startDip, new System.Windows.Size(0, 0));
        RootGrid.CaptureMouse();
        SelectionRectBorder.Visibility = Visibility.Visible;
        DimensionBadge.Visibility = Visibility.Visible;
        UpdateSelectionVisual();
    }

    private void RootGrid_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        WpfPoint current = e.GetPosition(RootGrid);
        double x = Math.Min(_startDip.X, current.X);
        double y = Math.Min(_startDip.Y, current.Y);
        double w = Math.Abs(current.X - _startDip.X);
        double h = Math.Abs(current.Y - _startDip.Y);
        _currentDipRect = new WpfRect(x, y, w, h);
        UpdateSelectionVisual();
    }

    private void RootGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        RootGrid.ReleaseMouseCapture();

        double scaleX = _desktopBitmap.Width / Math.Max(1.0, RootGrid.ActualWidth);
        double scaleY = _desktopBitmap.Height / Math.Max(1.0, RootGrid.ActualHeight);

        int px = Math.Clamp((int)Math.Round(_currentDipRect.X * scaleX), 0, _desktopBitmap.Width - 1);
        int py = Math.Clamp((int)Math.Round(_currentDipRect.Y * scaleY), 0, _desktopBitmap.Height - 1);
        int pw = Math.Clamp((int)Math.Round(_currentDipRect.Width * scaleX), 0, _desktopBitmap.Width - px);
        int ph = Math.Clamp((int)Math.Round(_currentDipRect.Height * scaleY), 0, _desktopBitmap.Height - py);

        if (pw < 14 || ph < 14)
        {
            SelectionResult = null;
            DialogResult = false;
            Close();
            return;
        }

        var cropRect = new Rectangle(px, py, pw, ph);
        Bitmap cropped = _desktopBitmap.Clone(cropRect, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var screenRect = new PixelRect(_desktopBounds.X + px, _desktopBounds.Y + py, pw, ph);

        SelectionResult = new RegionSelectionOutput(cropped, screenRect);
        DialogResult = true;
        Close();
    }

    private void UpdateSelectionVisual()
    {
        Canvas.SetLeft(SelectionRectBorder, _currentDipRect.X);
        Canvas.SetTop(SelectionRectBorder, _currentDipRect.Y);
        SelectionRectBorder.Width = _currentDipRect.Width;
        SelectionRectBorder.Height = _currentDipRect.Height;

        double scaleX = _desktopBitmap.Width / Math.Max(1.0, RootGrid.ActualWidth);
        double scaleY = _desktopBitmap.Height / Math.Max(1.0, RootGrid.ActualHeight);
        int pw = (int)Math.Round(_currentDipRect.Width * scaleX);
        int ph = (int)Math.Round(_currentDipRect.Height * scaleY);
        DimensionText.Text = $"{pw} × {ph} px";

        double badgeX = _currentDipRect.X;
        double badgeY = _currentDipRect.Y >= 30 ? _currentDipRect.Y - 28 : _currentDipRect.Bottom + 6;
        Canvas.SetLeft(DimensionBadge, badgeX);
        Canvas.SetTop(DimensionBadge, badgeY);

        UpdateScrim(_currentDipRect);
    }

    private void UpdateScrim(WpfRect hole)
    {
        double w = RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : ActualWidth;
        double h = RootGrid.ActualHeight > 0 ? RootGrid.ActualHeight : ActualHeight;

        var full = new RectangleGeometry(new WpfRect(0, 0, w, h));
        if (hole.Width < 1 || hole.Height < 1)
        {
            ScrimPath.Data = full;
            return;
        }

        var cutout = new RectangleGeometry(hole);
        ScrimPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, cutout);
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Bmp);
        ms.Position = 0;

        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }
}
