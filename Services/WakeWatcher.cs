using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MysticLite.Services;

/// <summary>
/// Raises <see cref="Suspend"/> before sleep, <see cref="Dark"/> on lock / display off, and <see cref="Wake"/> after
/// resume, unlock, reconnect or display on. Events arrive on system threads. <see cref="Presence"/> holds the current state.
/// </summary>
public sealed class WakeWatcher : IDisposable
{
    public event Action? Suspend;
    public event Action<string>? Dark;
    public event Action<string>? Wake;

    public PresenceState Presence { get; } = new();

    private readonly PowerCallback _callback; // kept in a field: native code holds the pointer
    private IntPtr _registration;

    public WakeWatcher()
    {
        _callback = OnPowerSetting;
        Presence.SetRemote(IsRemoteSession());
    }

    /// <summary>Call after subscribing: Windows reports the current display state during registration.</summary>
    public void Start()
    {
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        var p = new SubscribeParameters { Callback = Marshal.GetFunctionPointerForDelegate(_callback) };
        Guid setting = ConsoleDisplayState;
        uint rc = PowerSettingRegisterNotification(ref setting, DeviceNotifyCallback, ref p, out _registration);
        if (rc != 0) AppLog.Warn("display", $"display on/off notifications unavailable (error {rc})");
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Suspend?.Invoke();
        else if (e.Mode == PowerModes.Resume) Wake?.Invoke("resume from sleep");
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                Presence.SetLocked();
                Dark?.Invoke("lock");
                break;
            case SessionSwitchReason.SessionUnlock:
                Presence.SetUnlocked(IsRemoteSession());
                Wake?.Invoke("session unlock");
                break;
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                Presence.SetRemote(IsRemoteSession());
                Wake?.Invoke(e.Reason == SessionSwitchReason.ConsoleConnect ? "console connect" : "remote connect");
                break;
        }
    }

    private uint OnPowerSetting(IntPtr context, uint type, IntPtr setting)
    {
        try
        {
            // POWERBROADCAST_SETTING: GUID (16 bytes), DWORD length, DWORD state (0 = off, 1 = on, 2 = dimmed).
            if (type != PbtPowerSettingChange || setting == IntPtr.Zero) return 0;
            if (Marshal.PtrToStructure<Guid>(setting) != ConsoleDisplayState) return 0;
            bool off = Marshal.ReadInt32(setting, 20) == 0;
            if (!Presence.SetDisplayOff(off)) return 0;
            // Do not hold up the power callback while the hardware is written.
            Task.Run(() => { if (off) Dark?.Invoke("display off"); else Wake?.Invoke("display on"); });
        }
        catch (Exception ex) { AppLog.Warn("display", ex); } // must not escape into native code
        return 0;
    }

    /// <summary>True while this session is shown on an RDP client. Changes over the session's life, so query it fresh.</summary>
    public static bool IsRemoteSession()
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, WtsCurrentSession, WtsClientProtocolType, out IntPtr buffer, out int bytes)) return false;
        try { return bytes >= 2 && Marshal.ReadInt16(buffer) == ProtocolRdp; }
        finally { WTSFreeMemory(buffer); }
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        if (_registration != IntPtr.Zero)
        {
            PowerSettingUnregisterNotification(_registration);
            _registration = IntPtr.Zero;
        }
    }

    private static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    private const uint DeviceNotifyCallback = 2;
    private const uint PbtPowerSettingChange = 0x8013;
    private const int WtsCurrentSession = -1;
    private const int WtsClientProtocolType = 16;
    private const short ProtocolRdp = 2;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint PowerCallback(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct SubscribeParameters
    {
        public IntPtr Callback;
        public IntPtr Context;
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags, ref SubscribeParameters recipient, out IntPtr handle);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingUnregisterNotification(IntPtr handle);

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
