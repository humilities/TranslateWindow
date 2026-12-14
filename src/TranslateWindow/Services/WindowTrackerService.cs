using TranslateWindow.Models;
using TranslateWindow.Native;

namespace TranslateWindow.Services;

public sealed class WindowTrackerService : IDisposable
{
    private readonly NativeMethods.WinEventDelegate _callback;
    private readonly List<nint> _hooks = new();
    private nint _trackedHwnd;
    private bool _disposed;

    public event Action<nint>? ForegroundWindowChanged;
    public event Action<PixelRect>? TrackedWindowMovedOrResized;
    public event Action? TrackedWindowHiddenOrClosed;

    public WindowTrackerService()
    {
        _callback = OnWinEvent;
        InstallHooks();
    }

    public void Track(nint hwnd)
    {
        _trackedHwnd = hwnd;
    }

    public void StopTracking()
    {
        _trackedHwnd = 0;
    }

    private void InstallHooks()
    {
        uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
        AddHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, flags);
        AddHook(NativeMethods.EVENT_SYSTEM_MOVESIZEEND, NativeMethods.EVENT_SYSTEM_MOVESIZEEND, flags);
        AddHook(NativeMethods.EVENT_SYSTEM_MINIMIZESTART, NativeMethods.EVENT_SYSTEM_MINIMIZESTART, flags);
        AddHook(NativeMethods.EVENT_OBJECT_DESTROY, NativeMethods.EVENT_OBJECT_DESTROY, flags);
        AddHook(NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, flags);
    }

    private void AddHook(uint minEvent, uint maxEvent, uint flags)
    {
        nint hook = NativeMethods.SetWinEventHook(minEvent, maxEvent, 0, _callback, 0, 0, flags);
        if (hook != 0)
        {
            _hooks.Add(hook);
        }
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || _trackedHwnd == 0)
            return;

        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
        {
            ForegroundWindowChanged?.Invoke(hwnd);
            return;
        }

        if (hwnd != _trackedHwnd)
            return;

        if (eventType == NativeMethods.EVENT_OBJECT_DESTROY && idObject == NativeMethods.OBJID_WINDOW)
        {
            TrackedWindowHiddenOrClosed?.Invoke();
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_MINIMIZESTART)
        {
            TrackedWindowHiddenOrClosed?.Invoke();
            return;
        }

        if ((eventType == NativeMethods.EVENT_SYSTEM_MOVESIZEEND ||
             eventType == NativeMethods.EVENT_OBJECT_LOCATIONCHANGE) &&
            idObject == NativeMethods.OBJID_WINDOW)
        {
            if (NativeMethods.TryGetVisibleWindowBounds(_trackedHwnd, out var rect))
            {
                TrackedWindowMovedOrResized?.Invoke(
                    new PixelRect(rect.Left, rect.Top, rect.Width, rect.Height));
            }
            else
            {
                TrackedWindowHiddenOrClosed?.Invoke();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (nint hook in _hooks)
        {
            NativeMethods.UnhookWinEvent(hook);
        }
        _hooks.Clear();
    }
}
