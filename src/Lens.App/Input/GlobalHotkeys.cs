using System.Windows.Input;
using System.Windows.Interop;
using Lens.App.Native;
using Lens.Core.Input;

namespace Lens.App.Input;

/// <summary>System-wide shortcuts via RegisterHotKey on a hidden message-only window (UI thread).</summary>
internal sealed class GlobalHotkeys : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _handlers = [];
    private int _nextId = 1;

    public GlobalHotkeys()
    {
        var parameters = new HwndSourceParameters("LensHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = NativeMethods.HwndMessage,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    /// <summary>Returns false when the gesture is invalid or another app already owns it.</summary>
    public bool TryRegister(string gestureText, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        if (!HotkeyGesture.TryParse(gestureText, out var gesture)
            || !Enum.TryParse<Key>(gesture.Key, ignoreCase: true, out var key))
        {
            return false;
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        var id = _nextId++;
        if (!NativeMethods.RegisterHotKey(_source.Handle, id, (uint)gesture.Modifiers | NativeMethods.ModNoRepeat, virtualKey))
        {
            return false;
        }

        _handlers[id] = handler;
        return true;
    }

    public void Dispose()
    {
        foreach (var id in _handlers.Keys)
        {
            NativeMethods.UnregisterHotKey(_source.Handle, id);
        }

        _handlers.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmHotkey && _handlers.TryGetValue((int)wParam, out var handler))
        {
            handled = true;
            handler();
        }

        return 0;
    }
}
