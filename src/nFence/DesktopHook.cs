using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;

namespace NFence;

/// <summary>
/// Detects a double-click on an empty area of the desktop (not on an icon) using a
/// low-level mouse hook. The hook itself does no work; checks run after it returns.
/// </summary>
public sealed class DesktopHook : IDisposable
{
    public event Action? DesktopDoubleClick;

    private readonly Native.LowLevelProc proc; // keep the delegate alive
    private readonly IntPtr hook;
    private readonly Dispatcher dispatcher;
    private uint lastTime;
    private Native.POINT lastPt;

    public DesktopHook()
    {
        dispatcher = Dispatcher.CurrentDispatcher;
        proc = Callback;
        hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && wParam == (IntPtr)Native.WM_LBUTTONDOWN)
        {
            var s = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
            int cx = Native.GetSystemMetrics(36), cy = Native.GetSystemMetrics(37); // SM_CXDOUBLECLK / SM_CYDOUBLECLK
            if (lastTime != 0 && s.time - lastTime <= Native.GetDoubleClickTime() &&
                Math.Abs(s.pt.X - lastPt.X) <= cx && Math.Abs(s.pt.Y - lastPt.Y) <= cy)
            {
                lastTime = 0;
                var pt = s.pt;
                dispatcher.BeginInvoke(() => Check(pt));
            }
            else
            {
                lastTime = s.time;
                lastPt = s.pt;
            }
        }
        return Native.CallNextHookEx(hook, code, wParam, lParam);
    }

    private static bool IsDesktopWindow(IntPtr h)
    {
        for (int depth = 0; h != IntPtr.Zero && depth < 4; depth++, h = Native.GetParent(h))
        {
            var cls = Native.ClassOf(h);
            if (cls is "Progman" or "WorkerW") return true;
            if (cls is not ("SysListView32" or "SHELLDLL_DefView")) return false;
        }
        return false;
    }

    private async void Check(Native.POINT pt)
    {
        if (!IsDesktopWindow(Native.WindowFromPoint(pt))) return;
        bool onIcon = await Task.Run(() =>
        {
            try
            {
                var el = AutomationElement.FromPoint(new System.Windows.Point(pt.X, pt.Y));
                return el != null && el.Current.ControlType == ControlType.ListItem;
            }
            catch { return false; }
        });
        if (!onIcon) DesktopDoubleClick?.Invoke();
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
    }
}
