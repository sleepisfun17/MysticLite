using MysticLite.Hid;
using MysticLite.Models;
using MysticLite.Smbus;
using Xunit;

namespace MysticLite.Tests;

public sealed class AsrockAndHyperXTests
{
    [Fact]
    public void AsrockEncoder_SteadyFullBrightness_EncodesExpectedBytes()
    {
        var cfg = new ZoneConfig { Mode = LightingMode.Steady, ColorHex = "#FF8000", Brightness = 100, Speed = 1 };
        byte[] pkt = AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelAll, cfg);

        Assert.Equal(AsrockPolychromeEncoder.ReportLength, pkt.Length);
        Assert.Equal(0x00, pkt[0]); // report id
        Assert.Equal(0x10, pkt[1]); // cmd set mode
        Assert.Equal(0xFF, pkt[3]); // all channels
        Assert.Equal(0x01, pkt[4]); // steady
        Assert.Equal(0xFF, pkt[5]); // R
        Assert.Equal(0x80, pkt[6]); // G
        Assert.Equal(0x00, pkt[7]); // B
        Assert.Equal(0x80, pkt[8]); // medium speed
        Assert.Equal(0xFF, pkt[9]); // brightness byte
    }

    [Fact]
    public void AsrockEncoder_HalfBrightness_ScalesRgb()
    {
        var (r, g, b) = AsrockPolychromeEncoder.ScaledColor("#FF0000", 50);
        Assert.Equal(128, r);
        Assert.Equal(0, g);
        Assert.Equal(0, b);
    }

    [Fact]
    public void AsrockEncoder_SavePacket_HasSaveCommand()
    {
        byte[] pkt = AsrockPolychromeEncoder.BuildSavePacket();
        Assert.Equal(65, pkt.Length);
        Assert.Equal(0x13, pkt[1]);
    }

    [Fact]
    public void HyperXEncoding_MapsModesTimerAndColor()
    {
        Assert.Equal((HyperXEncoding.RegModeCustom, HyperXEncoding.Mode2Static), HyperXEncoding.ModeCommand(LightingMode.Steady));
        Assert.Equal((HyperXEncoding.RegModeCustom, HyperXEncoding.Mode2Static), HyperXEncoding.ModeCommand(LightingMode.Off));
        Assert.Equal((HyperXEncoding.RegModeCustom, HyperXEncoding.Mode2Breathing), HyperXEncoding.ModeCommand(LightingMode.Breathing));
        Assert.Equal((HyperXEncoding.RegModeRandom, HyperXEncoding.Mode1Rainbow), HyperXEncoding.ModeCommand(LightingMode.Rainbow));

        Assert.Equal((ushort)0x07D0, HyperXEncoding.SpeedTimer(0));
        Assert.Equal((ushort)0x03E8, HyperXEncoding.SpeedTimer(1));
        Assert.Equal((ushort)0x0064, HyperXEncoding.SpeedTimer(2));

        var off = HyperXEncoding.EffectColor(new ZoneConfig { Mode = LightingMode.Off, ColorHex = "#00FF00", Brightness = 100 });
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)0), off);

        var steady = HyperXEncoding.EffectColor(new ZoneConfig { Mode = LightingMode.Steady, ColorHex = "#00FF00", Brightness = 50 });
        Assert.Equal(((byte)0, (byte)128, (byte)0, (byte)100), steady); // colour dimmed, effect brightness stays 100
    }
}
