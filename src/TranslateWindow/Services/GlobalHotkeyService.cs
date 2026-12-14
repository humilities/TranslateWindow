using System.Windows.Interop;
using TranslateWindow.Native;

namespace TranslateWindow.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    public const int TranslateHotkeyId = 9001;
    public const int RefreshHotkeyId = 9002;
    public const int RegionHotkeyId = 9003;

    private readonly HwndSource _hwndSource;
    private readonly HashSet<int> _registeredIds = new();

    public event Action<int>? HotkeyPressed;

    public GlobalHotkeyService()
    {
        var parameters = new HwndSourceParameters("TranslateWindowHotkeySink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public bool Register(int id, uint modifiers, uint virtualKey)
    {
        Unregister(id);
        uint flags = modifiers | NativeMethods.MOD_NOREPEAT;
        bool ok = NativeMethods.RegisterHotKey(_hwndSource.Handle, id, flags, virtualKey);
        if (ok)
        {
            _registeredIds.Add(id);
        }
        return ok;
    }

    public void Unregister(int id)
    {
        if (_registeredIds.Remove(id))
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, id);
        }
    }

    public void UnregisterAll()
    {
        foreach (int id in _registeredIds.ToArray())
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, id);
        }
        _registeredIds.Clear();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            HotkeyPressed?.Invoke(id);
            handled = true;
        }
        return nint.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    public static string FormatHotkey(uint modifiers, uint vk)
    {
        var parts = new List<string>(4);
        if ((modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & NativeMethods.MOD_WIN) != 0) parts.Add("Win");

        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)vk);
        parts.Add(key.ToString());
        return string.Join(" + ", parts);
    }
}
