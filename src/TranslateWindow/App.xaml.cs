using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Forms;
using TranslateWindow.Models;
using TranslateWindow.Native;
using TranslateWindow.Services;
using TranslateWindow.UI;
using WpfApplication = System.Windows.Application;

namespace TranslateWindow;

public partial class App : WpfApplication
{
    private Mutex? _singleInstanceMutex;
    private HttpClient? _httpClient;
    private SettingsService? _settingsService;
    private WindowCaptureService? _captureService;
    private WinRtOcrService? _ocrService;
    private TranslationCache? _cache;
    private LlmTranslationProvider? _llmProvider;
    private FreeTranslationProvider? _freeProvider;
    private TranslationOrchestrator? _orchestrator;
    private GlobalHotkeyService? _hotkeyService;
    private WindowTrackerService? _windowTracker;
    private OverlayWindow? _overlayWindow;
    private TrayIconManager? _trayIcon;
    private SettingsWindow? _openSettingsWindow;

    private CancellationTokenSource? _activeTranslationCts;
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "TranslateWindow_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "TranslateWindow 已在后台运行，请查看系统托盘图标。",
                "TranslateWindow",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _httpClient = new HttpClient();
        _settingsService = new SettingsService();
        _captureService = new WindowCaptureService();
        _ocrService = new WinRtOcrService();
        _cache = new TranslationCache();
        _llmProvider = new LlmTranslationProvider(_httpClient);
        _freeProvider = new FreeTranslationProvider(_httpClient);
        _orchestrator = new TranslationOrchestrator(
            _captureService,
            _ocrService,
            _llmProvider,
            _freeProvider,
            _cache);

        _overlayWindow = new OverlayWindow();

        _hotkeyService = new GlobalHotkeyService();
        _hotkeyService.HotkeyPressed += OnHotkeyPressed;

        _windowTracker = new WindowTrackerService();
        _windowTracker.ForegroundWindowChanged += OnForegroundWindowChanged;
        _windowTracker.TrackedWindowMovedOrResized += OnTrackedWindowMovedOrResized;
        _windowTracker.TrackedWindowHiddenOrClosed += OnTrackedWindowHiddenOrClosed;

        _trayIcon = new TrayIconManager();
        _trayIcon.TranslateRequested += () => _ = HandleTranslateOrToggleAsync(forceRefresh: false);
        _trayIcon.RefreshRequested += () => _ = HandleTranslateOrToggleAsync(forceRefresh: true);
        _trayIcon.HideOverlayRequested += HideOverlay;
        _trayIcon.SettingsRequested += OpenSettings;
        _trayIcon.ClearCacheRequested += () =>
        {
            _cache.Clear();
            _trayIcon.ShowBalloon("TranslateWindow", "翻译缓存已清空。");
        };
        _trayIcon.ExitRequested += Shutdown;

        _settingsService.SettingsChanged += ApplySettings;
        ApplySettings(_settingsService.Current);

        string toggleKey = GlobalHotkeyService.FormatHotkey(
            _settingsService.Current.TranslateHotkeyModifiers,
            _settingsService.Current.TranslateHotkeyKey);

        _trayIcon.ShowBalloon(
            "TranslateWindow 已就绪",
            $"切换到任意英文软件窗口，按 {toggleKey} 即可立即原位翻译。");
    }

    private void ApplySettings(AppSettings settings)
    {
        if (_hotkeyService is null || _trayIcon is null) return;

        bool ok1 = _hotkeyService.Register(
            GlobalHotkeyService.TranslateHotkeyId,
            settings.TranslateHotkeyModifiers,
            settings.TranslateHotkeyKey);

        bool ok2 = _hotkeyService.Register(
            GlobalHotkeyService.RefreshHotkeyId,
            settings.RefreshHotkeyModifiers,
            settings.RefreshHotkeyKey);

        string tLabel = GlobalHotkeyService.FormatHotkey(settings.TranslateHotkeyModifiers, settings.TranslateHotkeyKey);
        string rLabel = GlobalHotkeyService.FormatHotkey(settings.RefreshHotkeyModifiers, settings.RefreshHotkeyKey);
        _trayIcon.UpdateHotkeyLabels(tLabel, rLabel);

        if (!ok1 || !ok2)
        {
            _trayIcon.ShowBalloon(
                "快捷键注册提示",
                "部分全局快捷键可能与其他软件冲突，请在设置中更换。",
                ToolTipIcon.Warning);
        }
    }

    private void OnHotkeyPressed(int hotkeyId)
    {
        if (hotkeyId == GlobalHotkeyService.TranslateHotkeyId)
        {
            _ = HandleTranslateOrToggleAsync(forceRefresh: false);
        }
        else if (hotkeyId == GlobalHotkeyService.RefreshHotkeyId)
        {
            _ = HandleTranslateOrToggleAsync(forceRefresh: true);
        }
    }

    private async Task HandleTranslateOrToggleAsync(bool forceRefresh)
    {
        if (_overlayWindow is null || _settingsService is null || _orchestrator is null || _windowTracker is null)
            return;

        nint foregroundHwnd = NativeMethods.GetForegroundWindow();
        if (foregroundHwnd == 0)
            return;

        // Ignore our own settings/overlay windows
        NativeMethods.GetWindowThreadProcessId(foregroundHwnd, out uint pid);
        if (pid == _ownProcessId)
            return;

        // Toggle off if already showing overlay for this same window (unless forceRefresh)
        if (!forceRefresh && _overlayWindow.HasActiveOverlay && _overlayWindow.TargetWindowHandle == foregroundHwnd)
        {
            HideOverlay();
            return;
        }

        if (!NativeMethods.TryGetVisibleWindowBounds(foregroundHwnd, out var winRect))
            return;

        var pixelRect = new PixelRect(winRect.Left, winRect.Top, winRect.Width, winRect.Height);

        _activeTranslationCts?.Cancel();
        _activeTranslationCts?.Dispose();
        _activeTranslationCts = new CancellationTokenSource();
        var ct = _activeTranslationCts.Token;

        var settings = _settingsService.Current.Clone();
        string toggleLabel = GlobalHotkeyService.FormatHotkey(
            settings.TranslateHotkeyModifiers,
            settings.TranslateHotkeyKey);

        _windowTracker.Track(foregroundHwnd);
        _overlayWindow.ShowLoading(foregroundHwnd, pixelRect, "正在识别并翻译界面…");

        try
        {
            OverlayTranslationResult? result = await Task.Run(
                () => _orchestrator.TranslateWindowAsync(foregroundHwnd, settings, ct),
                ct);

            if (ct.IsCancellationRequested)
                return;

            if (result is null)
            {
                _overlayWindow.ShowTransientNotice(foregroundHwnd, pixelRect, "无法截取目标窗口画面", isError: true);
                return;
            }

            // Ensure target window is still foreground before showing
            if (settings.HideWhenWindowLosFocus && NativeMethods.GetForegroundWindow() != foregroundHwnd)
            {
                HideOverlay();
                return;
            }

            _overlayWindow.ShowResult(result, settings.OverlayOpacity, toggleLabel);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer request or cancelled by hide
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                _overlayWindow.ShowTransientNotice(
                    foregroundHwnd,
                    pixelRect,
                    $"翻译失败: {ex.Message}",
                    isError: true);
            }
        }
    }

    private void OnForegroundWindowChanged(nint newForegroundHwnd)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_overlayWindow is null || _settingsService is null) return;
            if (!_overlayWindow.HasActiveOverlay) return;
            if (!_settingsService.Current.HideWhenWindowLosFocus) return;

            if (newForegroundHwnd != _overlayWindow.TargetWindowHandle)
            {
                HideOverlay();
            }
        });
    }

    private void OnTrackedWindowMovedOrResized(PixelRect newRect)
    {
        Dispatcher.BeginInvoke(() => _overlayWindow?.Reposition(newRect));
    }

    private void OnTrackedWindowHiddenOrClosed()
    {
        Dispatcher.BeginInvoke(HideOverlay);
    }

    private void HideOverlay()
    {
        _activeTranslationCts?.Cancel();
        _windowTracker?.StopTracking();
        _overlayWindow?.HideOverlay();
    }

    private void OpenSettings()
    {
        if (_settingsService is null || _ocrService is null || _llmProvider is null)
            return;

        if (_openSettingsWindow is not null && _openSettingsWindow.IsVisible)
        {
            _openSettingsWindow.Activate();
            return;
        }

        _openSettingsWindow = new SettingsWindow(_settingsService, _ocrService, _llmProvider);
        _openSettingsWindow.Closed += (_, _) => _openSettingsWindow = null;
        _openSettingsWindow.Show();
        _openSettingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activeTranslationCts?.Cancel();
        _activeTranslationCts?.Dispose();
        _windowTracker?.Dispose();
        _hotkeyService?.Dispose();
        _trayIcon?.Dispose();
        _overlayWindow?.Close();
        _httpClient?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
