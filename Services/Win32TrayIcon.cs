using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MysticLite.Services;

/// <summary>
/// Minimal Win32 notification-area (system tray) icon via Shell_NotifyIconW.
/// Replaces System.Windows.Forms.NotifyIcon so the app does not load WinForms or GDI+.
/// </summary>
public sealed class Win32TrayIcon : IDisposable
{
    private const int WmCallback = 0x8000 + 1; // WM_APP + 1
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;
    private const uint NiifInfo = 0x00000001;

    private readonly HwndSource _hwndSource;
    private readonly uint _taskbarCreatedMsg;
    private IntPtr _currentIcon;
    private string _tooltip = "MysticLite";
    private bool _added;
    private bool _disposed;

    public event Action? DoubleClick;
    public event Action? RightClick;

    public Win32TrayIcon(IntPtr initialIcon, string tooltip = "MysticLite")
    {
        _currentIcon = initialIcon;
        _tooltip = Truncate(tooltip, 127);
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

        var parameters = new HwndSourceParameters("MysticLiteTrayHost")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = unchecked((int)0x80000000) // WS_POPUP (hidden top-level so TaskbarCreated is received)
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        AddToTray();
    }

    private void AddToTray()
    {
        var data = CreateData(NifMessage | NifIcon | NifTip);
        _added = Shell_NotifyIconW(NimAdd, ref data);
    }

    public void SetIcon(IntPtr newIcon)
    {
        if (_disposed) { TrayIconFactory.Destroy(newIcon); return; }
        IntPtr previous = _currentIcon;
        _currentIcon = newIcon;
        if (_added)
        {
            var data = CreateData(NifIcon);
            Shell_NotifyIconW(NimModify, ref data);
        }
        TrayIconFactory.Destroy(previous);
    }

    public void SetTooltip(string tooltip)
    {
        if (_disposed) return;
        string trimmed = Truncate(tooltip, 127);
        if (_tooltip == trimmed) return;
        _tooltip = trimmed;
        if (_added)
        {
            var data = CreateData(NifTip);
            Shell_NotifyIconW(NimModify, ref data);
        }
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed || !_added) return;
        var data = CreateData(NifInfo);
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = NiifInfo;
        Shell_NotifyIconW(NimModify, ref data);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmCallback)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonDblClk)
            {
                DoubleClick?.Invoke();
                handled = true;
            }
            else if (mouseMsg == WmRButtonUp)
            {
                RightClick?.Invoke();
                handled = true;
            }
        }
        else if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            // Explorer restarted: re-register the tray icon.
            AddToTray();
        }
        return IntPtr.Zero;
    }

    private NOTIFYICONDATAW CreateData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwndSource.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WmCallback,
        hIcon = _currentIcon,
        szTip = _tooltip,
        szInfo = "",
        szInfoTitle = ""
    };

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_added)
        {
            var data = CreateData(0);
            Shell_NotifyIconW(NimDelete, ref data);
            _added = false;
        }
        TrayIconFactory.Destroy(_currentIcon);
        _currentIcon = IntPtr.Zero;
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);
}
