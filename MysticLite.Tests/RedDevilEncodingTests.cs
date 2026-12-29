using MysticLite.Gpu;
using MysticLite.Models;
using Xunit;

namespace MysticLite.Tests;

public class RedDevilEncodingTests
{
    [Fact]
    public void Only_rgb_registers_are_writable()
    {
        foreach (byte reg in new byte[] { 0x01, 0x04, 0x30, 0x31 }) Assert.True(RedDevilEncoding.IsWritableRegister(reg));
        foreach (byte reg in new byte[] { 0x00, 0x02, 0x10, 0x81, 0x82, 0xFF }) Assert.False(RedDevilEncoding.IsWritableRegister(reg));
    }

    [Fact]
    public void Magic_accepts_v1_and_v2_only()
    {
        Assert.True(RedDevilEncoding.IsMagic(new byte[] { 1, 0x32, 0 }));
        Assert.True(RedDevilEncoding.IsMagic(new byte[] { 1, 0x05, 0 }));
        Assert.False(RedDevilEncoding.IsMagic(new byte[] { 0, 0, 0 }));
    }

    [Fact]
    public void Brightness_and_modes()
    {
        Assert.Equal(0, RedDevilEncoding.Brightness(0));
        Assert.Equal((byte)3, RedDevilEncoding.Brightness(1));
        Assert.Equal(255, RedDevilEncoding.Brightness(100));
        var steady = new ZoneConfig { Mode = LightingMode.Steady, Brightness = 100 };
        Assert.Equal((byte)0x01, RedDevilEncoding.ModeBytes(steady).mode);
        Assert.Equal((byte)0x06, RedDevilEncoding.ModeBytes(new ZoneConfig { Mode = LightingMode.Rainbow }).mode);
        Assert.Equal((byte)0x00, RedDevilEncoding.ModeBytes(new ZoneConfig { Mode = LightingMode.Off }).mode);
        Assert.False(RedDevilEncoding.UsesColor(new ZoneConfig { Mode = LightingMode.Rainbow }));
        Assert.True(RedDevilEncoding.UsesColor(steady));
    }
}
