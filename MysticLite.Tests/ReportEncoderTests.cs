using MysticLite.Hid;
using MysticLite.Models;
using Xunit;

namespace MysticLite.Tests;

public class ReportEncoderTests
{
    private static byte[] NewBuffer()
    {
        var b = new byte[ReportEncoder.ReportLength];
        b[0] = 0x52;
        return b;
    }

    private static AppConfig Config(Action<AppConfig>? tweak = null)
    {
        var c = new AppConfig { SyncAllZones = false };
        c.Normalize();
        tweak?.Invoke(c);
        return c;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5, 1)]   // regression: 5% used to round to step 0 (= off)
    [InlineData(14, 1)]
    [InlineData(15, 2)]
    [InlineData(50, 5)]
    [InlineData(100, 10)]
    [InlineData(150, 10)]
    [InlineData(-5, 0)]
    public void BrightnessStep_keeps_nonzero_percent_lit(int percent, int expected) =>
        Assert.Equal(expected, ReportEncoder.BrightnessStep(percent));

    [Fact]
    public void Fan_zone_at_five_percent_is_not_off()
    {
        var cfg = Config(c => { c.Zones[ZoneId.JArgb1].Brightness = 5; c.Zones[ZoneId.JArgb1].Speed = 0; });
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, cfg);
        Assert.Equal(0x01 << 2, buf[0x29 + 1 + 4]); // level byte = step 1 << 2
    }

    [Fact]
    public void JargbV2_record_matches_verified_layout()
    {
        var cfg = Config(c =>
        {
            var z = c.Zones[ZoneId.JArgb2];
            z.Mode = LightingMode.Steady; z.ColorHex = "#06B6D4"; z.Brightness = 100; z.Speed = 0;
        });
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, cfg);

        int o = 0x34;
        Assert.Equal(0x1E, buf[o]);                           // LED count preserved at +0
        Assert.Equal(new byte[] { 0x01, 0x06, 0xB6, 0xD4 }, buf[(o + 1)..(o + 5)]);
        Assert.Equal(0x28, buf[o + 5]);                       // 100% speed 0, no 0x80 flag on fans
        Assert.Equal(new byte[] { 0x06, 0xB6, 0xD4 }, buf[(o + 6)..(o + 9)]);
        Assert.Equal(new byte[] { 0x80, 0x00 }, buf[(o + 9)..(o + 11)]);
    }

    [Fact]
    public void Dragon_keeps_0x80_level_flag_and_0x91_flags()
    {
        var cfg = Config(c => { c.Zones[ZoneId.Onboard].ColorHex = "#06B6D4"; c.Zones[ZoneId.Onboard].Speed = 0; });
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, cfg);

        Assert.Equal(0xA8, buf[0x4A + 4]);
        Assert.Equal(0x91, buf[0x4A + 8]);
        Assert.Equal(0x00, buf[0x4A + 9]);
    }

    [Fact]
    public void Standard_zone_preserves_existing_flag_bytes_and_header()
    {
        var buf = NewBuffer();
        buf[0x15 + 8] = 0x80;
        buf[0x15 + 9] = 0x07; // unknown byte must survive
        ReportEncoder.ApplyZones(buf, Config());
        Assert.Equal(0x52, buf[0]);
        Assert.Equal(0x80, buf[0x15 + 8]);
        Assert.Equal(0x07, buf[0x15 + 9]);
    }

    [Fact]
    public void Off_mode_writes_zero_mode_byte()
    {
        var cfg = Config(c => c.Zones[ZoneId.Jrgb1].Mode = LightingMode.Off);
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, cfg);
        Assert.Equal(0x00, buf[0x01]);
    }

    [Fact]
    public void Rainbow_mode_byte_is_0x1A()
    {
        var cfg = Config(c => c.Zones[ZoneId.Jrgb1].Mode = LightingMode.Rainbow);
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, cfg);
        Assert.Equal(0x1A, buf[0x01]);
    }

    [Fact]
    public void Sync_all_writes_every_packed_slot_from_onboard()
    {
        var cfg = Config(c => { c.SyncAllZones = true; c.Zones[ZoneId.Onboard].ColorHex = "#FF0000"; });
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, cfg);
        foreach (int off in new[] { 0x01, 0x0B, 0x15, 0x1F, 0x54, 0x5E, 0x68, 0x72, 0x7C, 0x86, 0x90, 0x9A, 0xA4, 0xAE })
            Assert.Equal(new byte[] { 0xFF, 0x00, 0x00 }, buf[(off + 1)..(off + 4)]);
        foreach (int off in new[] { 0x29, 0x34, 0x3F })
            Assert.Equal(0x1E, buf[off]);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Commit_byte_follows_PersistToFlash(bool persist, int expected)
    {
        var buf = NewBuffer();
        ReportEncoder.ApplyZones(buf, Config(c => c.PersistToFlash = persist));
        Assert.Equal(expected, buf[ReportEncoder.CommitByteIndex]);
    }

    [Fact]
    public void Short_buffer_is_rejected() =>
        Assert.Throws<ArgumentException>(() => ReportEncoder.ApplyZones(new byte[290], Config()));

    [Theory]
    [InlineData("#06B6D4", 0x06, 0xB6, 0xD4)]
    [InlineData("06b6d4", 0x06, 0xB6, 0xD4)]
    [InlineData("  #ff0000 ", 0xFF, 0x00, 0x00)]
    [InlineData("nonsense", 0x63, 0x66, 0xF1)]
    [InlineData("#12345", 0x63, 0x66, 0xF1)]
    [InlineData(null, 0x63, 0x66, 0xF1)]
    public void ParseHexColor_is_tolerant(string? hex, byte r, byte g, byte b) =>
        Assert.Equal((r, g, b), ReportEncoder.ParseHexColor(hex));
}
