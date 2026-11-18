using System.Diagnostics;
using Lens.App.Native;
using Lens.Core.Imaging;
using Lens.Core.Pipeline;

namespace Lens.App.Input;

/// <summary>Name of the process that owns the foreground window. Cached per PID; polled every tick.</summary>
internal sealed class ForegroundProcess
{
    private readonly Lock _gate = new();
    private uint _lastPid;
    private string? _lastName;

    public string? GetName()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == 0)
        {
            return null;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null;
        }

        lock (_gate)
        {
            if (pid == _lastPid)
            {
                return _lastName;
            }

            _lastPid = pid;
            _lastName = TryGetProcessName((int)pid);
            return _lastName;
        }
    }

    /// <summary>
    /// Screen bounds (physical pixels) of the foreground window's client area — the game image without
    /// title bar or borders. Null when there is no usable foreground window.
    /// </summary>
    public static PixelRect? GetClientBounds()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == 0 || !NativeMethods.GetClientRect(hwnd, out var client))
        {
            return null;
        }

        var origin = new NativeMethods.Point { X = client.Left, Y = client.Top };
        if (!NativeMethods.ClientToScreen(hwnd, ref origin))
        {
            return null;
        }

        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        return width > 0 && height > 0 ? new PixelRect(origin.X, origin.Y, width, height) : null;
    }

    private static string? TryGetProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            // The process exited between the two calls.
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>Active while the given game's process owns the foreground window.</summary>
internal sealed class ProcessGate(ForegroundProcess foreground, string processName) : IForegroundGate
{
    public bool IsTargetActive() =>
        string.Equals(foreground.GetName(), processName, StringComparison.OrdinalIgnoreCase);
}
