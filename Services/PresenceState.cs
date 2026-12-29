namespace MysticLite.Services;

/// <summary>
/// Pure "is anyone looking at this PC?" state. The lights are dark while the session is locked, the display is off,
/// or the session is shown on a remote desktop client instead of the local screen.
/// </summary>
public sealed class PresenceState
{
    private readonly object _gate = new();
    private bool _locked, _displayOff, _remote;

    public void SetLocked() { lock (_gate) _locked = true; }

    /// <summary>
    /// Unlocking on the local screen proves the display is on, so a missed "display on" event cannot leave the lights
    /// dark. Windows also reports an RDP sign-in as an unlock; that says nothing about the local display.
    /// </summary>
    public void SetUnlocked(bool remote)
    {
        lock (_gate)
        {
            _locked = false;
            _remote = remote;
            if (!remote) _displayOff = false;
        }
    }

    public void SetRemote(bool remote) { lock (_gate) _remote = remote; }

    /// <returns>True if this changed the state (Windows sends the current state once on registration).</returns>
    public bool SetDisplayOff(bool off)
    {
        lock (_gate)
        {
            if (_displayOff == off) return false;
            _displayOff = off;
            return true;
        }
    }

    /// <summary>Why the lights should be dark now, or null when they should be lit.</summary>
    public string? DarkReason
    {
        get { lock (_gate) return _locked ? "locked" : _displayOff ? "display off" : _remote ? "remote session" : null; }
    }
}
