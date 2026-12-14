using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TranslateWindow.UI;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _generatedIcon;
    private readonly ToolStripMenuItem _translateItem;
    private readonly ToolStripMenuItem _regionItem;
    private readonly ToolStripMenuItem _refreshItem;

    public event Action? TranslateRequested;
    public event Action? RegionRequested;
    public event Action? RefreshRequested;
    public event Action? HideOverlayRequested;
    public event Action? SettingsRequested;
    public event Action? ClearCacheRequested;
    public event Action? ExitRequested;

    public TrayIconManager()
    {
        _generatedIcon = CreateTrayIcon();

        _translateItem = new ToolStripMenuItem("翻译 / 隐藏当前窗口");
        _translateItem.Click += (_, _) => TranslateRequested?.Invoke();

        _regionItem = new ToolStripMenuItem("框选局部区域翻译");
        _regionItem.Click += (_, _) => RegionRequested?.Invoke();

        _refreshItem = new ToolStripMenuItem("强制刷新当前窗口译文");
        _refreshItem.Click += (_, _) => RefreshRequested?.Invoke();

        var hideItem = new ToolStripMenuItem("隐藏覆盖层");
        hideItem.Click += (_, _) => HideOverlayRequested?.Invoke();

        var settingsItem = new ToolStripMenuItem("设置...");
        settingsItem.Click += (_, _) => SettingsRequested?.Invoke();

        var clearCacheItem = new ToolStripMenuItem("清空翻译缓存");
        clearCacheItem.Click += (_, _) => ClearCacheRequested?.Invoke();

        var exitItem = new ToolStripMenuItem("退出 TranslateWindow");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        var menu = new ContextMenuStrip();
        menu.Items.Add(_translateItem);
        menu.Items.Add(_regionItem);
        menu.Items.Add(_refreshItem);
        menu.Items.Add(hideItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(settingsItem);
        menu.Items.Add(clearCacheItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "TranslateWindow — 桌面 UI 原位翻译",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
    }

    public void UpdateHotkeyLabels(string translateHotkey, string regionHotkey, string refreshHotkey)
    {
        _translateItem.Text = $"翻译 / 隐藏当前窗口 ({translateHotkey})";
        _regionItem.Text = $"框选局部区域翻译 ({regionHotkey})";
        _refreshItem.Text = $"强制刷新当前窗口译文 ({refreshHotkey})";
        string tooltip = $"TranslateWindow ({translateHotkey} 整窗 · {regionHotkey} 框选)";
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _notifyIcon.ShowBalloonTip(2500, title, message, icon);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using var path = RoundedRect(new Rectangle(1, 1, 30, 30), 7);
            using var bgBrush = new LinearGradientBrush(
                new Point(0, 0),
                new Point(32, 32),
                Color.FromArgb(255, 59, 130, 246),
                Color.FromArgb(255, 99, 102, 241));
            g.FillPath(bgBrush, path);

            using var font = new Font("Microsoft YaHei UI", 14.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("译", font, textBrush, new RectangleF(0, 1, 32, 31), sf);
        }

        nint hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _generatedIcon.Dispose();
    }
}
