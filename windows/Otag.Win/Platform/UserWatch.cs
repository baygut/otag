using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Otag.Win;

/// <summary>
/// Notices Escape, and that the user took over with a key, a click or the wheel. It looks only while Otag does
/// something on the screen; the rest of the time nothing is hooked. Which key it was, other than Escape, is not
/// looked at. Runs on a thread of its own, so that a busy window never slows the mouse down.
/// </summary>
internal sealed class UserWatch : IDisposable
{
    public Action OnEscape { get; set; } = () => { };
    /// <summary>True for a key, false for a click or the wheel.</summary>
    public Action<bool> OnTouch { get; set; } = _ => { };

    private readonly Dispatcher thread;
    // Kept here: Windows calls them, and the garbage collector does not know that.
    private readonly Native.Hook onKey, onMouse;
    private nint keys, mouse;
    private bool isOn;

    public UserWatch()
    {
        (onKey, onMouse) = (Key, Mouse);
        var ready = new TaskCompletionSource<Dispatcher>();
        var own = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "user watch", Priority = ThreadPriority.AboveNormal };
        own.Start();
        thread = ready.Task.Result;
    }

    public void Need(bool on)
    {
        if (on == isOn) return;
        isOn = on;
        thread.BeginInvoke(() => Guard.Run("watching for Escape", () =>
        {
            if (on && keys == 0)
            {
                keys = Native.SetWindowsHookExW(13, onKey, Native.GetModuleHandle(0), 0);
                mouse = Native.SetWindowsHookExW(14, onMouse, Native.GetModuleHandle(0), 0);
                if (keys == 0 || mouse == 0) Log.Write($"no hook: {Marshal.GetLastWin32Error()}");
            }
            else if (!on && keys != 0)
            {
                Native.UnhookWindowsHookEx(keys);
                Native.UnhookWindowsHookEx(mouse);
                keys = mouse = 0;
            }
        }));
    }

    private nint Key(int code, nint kind, nint data)
    {
        if (code >= 0 && kind is 0x100 or 0x104) // A key goes down, also with Alt.
        {
            var key = Marshal.PtrToStructure<Native.KeyHook>(data);
            if (key.Extra != Hands.Mark) { if (key.Key == 0x1B) OnEscape(); else OnTouch(true); }
        }
        return Native.CallNextHookEx(keys, code, kind, data);
    }

    private nint Mouse(int code, nint kind, nint data)
    {
        if (code >= 0 && kind is 0x201 or 0x204 or 0x20A) // Left, right, wheel.
            if (Marshal.PtrToStructure<Native.MouseHook>(data).Extra != Hands.Mark) OnTouch(false);
        return Native.CallNextHookEx(mouse, code, kind, data);
    }

    public void Dispose() { Need(false); thread.BeginInvokeShutdown(DispatcherPriority.Background); }
}
