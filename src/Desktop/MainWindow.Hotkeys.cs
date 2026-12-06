using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private const int StopHotkeyId = 0x5353;
    private HwndSource? hotkeySource;
    private bool stopHotkeyRegistered;

    [DllImport("user32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    private void RegisterSessionHotkey()
    {
        if (StopHotkeyEnabled.IsChecked != true || stopHotkeyRegistered) return;
        hotkeySource = PresentationSource.FromVisual(this) as HwndSource;
        // Ctrl+Alt+Shift+F12; no hook, injection, game process access or polling.
        if (hotkeySource is null || !RegisterHotKey(hotkeySource.Handle, StopHotkeyId, 0x4007, 0x7B))
        {
            hotkeySource = null;
            Log("Emergency stop shortcut unavailable; use the Stop button.");
            return;
        }
        stopHotkeyRegistered = true;
        hotkeySource.AddHook(HandleSessionHotkey);
        Log("Emergency stop shortcut enabled for this session: Ctrl+Alt+Shift+F12.");
    }
    private void ReleaseSessionHotkey()
    {
        if (hotkeySource is not null)
        {
            if (stopHotkeyRegistered) UnregisterHotKey(hotkeySource.Handle, StopHotkeyId);
            hotkeySource.RemoveHook(HandleSessionHotkey);
        }
        hotkeySource = null;
        stopHotkeyRegistered = false;
    }
    private IntPtr HandleSessionHotkey(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt64() == StopHotkeyId && stopHotkeyRegistered)
        {
            handled = true;
            SessionStatus.Text = "Stopping…";
            session?.Stop();
        }
        return IntPtr.Zero;
    }
}
