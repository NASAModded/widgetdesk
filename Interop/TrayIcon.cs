using System.Runtime.InteropServices;
using static WidgetDesk.Interop.Native;

namespace WidgetDesk.Interop;

/// <summary>
/// Minimal Shell_NotifyIcon wrapper. Subclasses the widget HWND so icon clicks
/// arrive on the same UI thread as everything else.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint NIM_ADD = 0;
    private const uint NIM_DELETE = 2;

    private const uint NIF_MESSAGE = 0x01;
    private const uint NIF_ICON = 0x02;
    private const uint NIF_TIP = 0x04;

    private const int Id = 1;

    private readonly IntPtr _hwnd;
    private readonly WndProcDelegate _wndProc;
    private readonly IntPtr _previousProc;
    private IntPtr _icon;
    private bool _added;

    public TrayIcon(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _wndProc = OnMessage;
        _previousProc = SetWindowLongPtr(hwnd, GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_wndProc));

        _icon = LoadImage(IntPtr.Zero, IconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE);
        if (_icon == IntPtr.Zero)
        {
            _icon = LoadIcon(IntPtr.Zero, (IntPtr)32512 /* IDI_APPLICATION */);
        }

        var data = CreateData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = WM_TRAYICON;
        data.hIcon = _icon;
        data.szTip = "WidgetDesk";
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
    }

    public event Action<int>? Command;

    public bool ShowClock { get; set; } = true;
    public bool ShowWeather { get; set; } = true;
    public bool ShowMusic { get; set; } = true;
    public bool ShowMouse { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowStreamDeck { get; set; } = true;
    public bool ShowAi { get; set; } = true;
    public bool ShowAudio { get; set; } = true;
    public bool StartWithWindows { get; set; }

    private static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");

    private NOTIFYICONDATA CreateData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = Id,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private IntPtr OnMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_TRAYICON)
        {
            var mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMessage is WM_RBUTTONUP or WM_LBUTTONUP)
            {
                ShowMenu();
                return IntPtr.Zero;
            }

            if (mouseMessage == WM_LBUTTONDBLCLK)
            {
                Command?.Invoke(CommandIds.Settings);
                return IntPtr.Zero;
            }
        }

        return CallWindowProc(_previousProc, hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        GetCursorPos(out var pt);

        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        AppendMenu(menu, MF_STRING, (IntPtr)CommandIds.Settings, "WidgetDesk settings\u2026");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, string.Empty);
        AppendMenu(menu, MF_STRING | (ShowClock ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleClock, "Clock widget");
        AppendMenu(menu, MF_STRING | (ShowWeather ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleWeather, "Weather widget");
        AppendMenu(menu, MF_STRING | (ShowMusic ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleMusic, "Music widget");
        AppendMenu(menu, MF_STRING | (ShowMouse ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleMouse, "Mouse macros");
        AppendMenu(menu, MF_STRING | (ShowVolume ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleVolume, "Volume");
        AppendMenu(menu, MF_STRING | (ShowStreamDeck ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleStreamDeck, "Stream deck");
        AppendMenu(menu, MF_STRING | (ShowAi ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleAi, "AI chat");
        AppendMenu(menu, MF_STRING | (ShowAudio ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleAudio, "Audio devices");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, string.Empty);
        AppendMenu(menu, MF_STRING, (IntPtr)CommandIds.RefreshWeather, "Refresh weather");
        AppendMenu(menu, MF_STRING, (IntPtr)CommandIds.ResetLayout, "Reset layout");
        AppendMenu(menu, MF_STRING, (IntPtr)CommandIds.CheckForUpdates, "Check for updates\u2026");
        AppendMenu(menu, MF_STRING | (StartWithWindows ? MF_CHECKED : 0), (IntPtr)CommandIds.ToggleAutostart, "Start with Windows");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, string.Empty);
        AppendMenu(menu, MF_STRING, (IntPtr)CommandIds.Exit, "Exit");

        SetForegroundWindow(_hwnd);
        var command = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY,
            pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

        if (command > 0)
        {
            Command?.Invoke(command);
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = CreateData();
            Shell_NotifyIcon(NIM_DELETE, ref data);
            _added = false;
        }

        if (_previousProc != IntPtr.Zero)
        {
            SetWindowLongPtr(_hwnd, GWLP_WNDPROC, _previousProc);
        }

        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }

        GC.KeepAlive(_wndProc);
    }
}

internal static class CommandIds
{
    public const int Settings = 1;
    public const int ToggleClock = 2;
    public const int ToggleWeather = 3;
    public const int ToggleMusic = 4;
    public const int RefreshWeather = 5;
    public const int ResetLayout = 6;
    public const int ToggleAutostart = 7;
    public const int Exit = 8;
    public const int ToggleMouse = 9;
    public const int ToggleVolume = 10;
    public const int ToggleStreamDeck = 11;
    public const int ToggleAi = 12;
    public const int ToggleAudio = 13;
    public const int CheckForUpdates = 14;
}
