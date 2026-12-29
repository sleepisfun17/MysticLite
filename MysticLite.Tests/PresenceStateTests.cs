using MysticLite.Services;
using Xunit;

namespace MysticLite.Tests;

public class PresenceStateTests
{
    [Fact]
    public void Lit_by_default() => Assert.Null(new PresenceState().DarkReason);

    [Fact]
    public void Display_off_then_on_without_locking()
    {
        var s = new PresenceState();
        Assert.False(s.SetDisplayOff(false)); // initial report from Windows is not a change
        Assert.True(s.SetDisplayOff(true));
        Assert.Equal("display off", s.DarkReason);
        Assert.True(s.SetDisplayOff(false));
        Assert.Null(s.DarkReason);
    }

    [Fact]
    public void Display_on_at_the_lock_screen_stays_dark()
    {
        var s = new PresenceState();
        s.SetLocked();
        s.SetDisplayOff(true);
        s.SetDisplayOff(false);
        Assert.Equal("locked", s.DarkReason);
        s.SetUnlocked(remote: false);
        Assert.Null(s.DarkReason);
    }

    [Fact]
    public void Rdp_into_a_locked_pc_stays_dark_until_local_unlock()
    {
        var s = new PresenceState();
        s.SetLocked();
        s.SetDisplayOff(true);
        s.SetUnlocked(remote: true);
        Assert.NotNull(s.DarkReason);
        s.SetDisplayOff(false);
        Assert.Equal("remote session", s.DarkReason);
        s.SetLocked();                 // RDP disconnect locks the session
        s.SetRemote(false);            // back on the console, still at the lock screen
        Assert.Equal("locked", s.DarkReason);
        s.SetUnlocked(remote: false);
        Assert.Null(s.DarkReason);
    }

    [Fact]
    public void Local_unlock_recovers_from_a_missed_display_on()
    {
        var s = new PresenceState();
        s.SetDisplayOff(true);
        s.SetUnlocked(remote: false);
        Assert.Null(s.DarkReason);
    }
}
