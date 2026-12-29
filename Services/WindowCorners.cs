using System.Runtime.InteropServices;

namespace MysticLite.Services;

/// <summary>Asks Windows 11 to round the corners of our frameless window. A no-op (returns an error code) on older Windows.</summary>
public static class WindowCorners
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;
    private const uint DwmwaColorNone = 0xFFFFFFFE; // let our own 1px border be the only outline

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int DwmSetWindowAttributeUInt(IntPtr hwnd, int attribute, ref uint value, int size);

    public static void Round(IntPtr hwnd)
    {
        try
        {
            if (hwnd == IntPtr.Zero) return;
            int round = DwmwcpRound;
            int hr = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
            uint none = DwmwaColorNone;
            DwmSetWindowAttributeUInt(hwnd, DwmwaBorderColor, ref none, sizeof(uint));
            if (hr != 0) AppLog.Info("ui", $"rounded corners not available (DwmSetWindowAttribute 0x{hr:X8})");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Info("ui", "rounded corners not available: " + ex.Message);
        }
    }
}
