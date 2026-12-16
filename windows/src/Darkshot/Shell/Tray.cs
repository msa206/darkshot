using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace Darkshot;

/// <summary>The icon next to the clock. Click takes a screenshot, right-click opens the menu.</summary>
public sealed class Tray : IDisposable
{
    private const int CallbackMessage = Native.WM_APP + 1;

    private readonly HwndSource _window;
    private readonly Func<ContextMenu> _menu;
    private readonly Action _click;
    private readonly uint _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly IntPtr _icon;

    public Tray(HwndSource window, Action click, Func<ContextMenu> menu)
    {
        (_window, _click, _menu) = (window, click, menu);
        var small = new IntPtr[1];
        _ = Native.ExtractIconEx(Environment.ProcessPath!, 0, null, small, 1);
        _icon = small[0];
        _window.AddHook(WndProc);
        Add();
    }

    private Native.NOTIFYICONDATA Data => new()
    {
        cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = "Darkshot",
        szInfo = "",
        szInfoTitle = "",
        uVersion = 4,
    };

    private void Add()
    {
        var data = Data;
        Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
        Native.Shell_NotifyIcon(Native.NIM_SETVERSION, ref data);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == _taskbarCreated) Add(); // Explorer restarted and forgot every icon
        if (msg != CallbackMessage) return 0;
        handled = true;
        switch ((int)(l & 0xFFFF))
        {
            case Native.WM_LBUTTONUP: _click(); break;
            case Native.WM_CONTEXTMENU: OpenMenu(); break;
        }
        return 0;
    }

    private void OpenMenu()
    {
        var menu = _menu();
        // Only with our window in front does a click anywhere else close the menu.
        Native.SetForegroundWindow(_window.Handle);
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    /// <summary>The popup with the hidden icons stays open after a click, and would end up in the screenshot.</summary>
    public static void CloseHiddenIcons()
    {
        IntPtr popup = Native.FindWindow("TopLevelWindowForOverflowXamlIsland", null);
        if (popup == 0 || !Native.IsWindowVisible(popup)) return;
        Native.SetForegroundWindow(popup);
        Native.keybd_event(Native.VK_ESCAPE, 0, 0, 0);
        Native.keybd_event(Native.VK_ESCAPE, 0, Native.KEYEVENTF_KEYUP, 0);
    }

    public void Dispose()
    {
        var data = Data;
        Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
        _window.RemoveHook(WndProc);
        if (_icon != 0) Native.DestroyIcon(_icon);
    }
}
