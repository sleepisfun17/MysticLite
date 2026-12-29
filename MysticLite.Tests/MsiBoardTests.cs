using MysticLite.Hid;
using MysticLite.Models;
using Xunit;

namespace MysticLite.Tests;

public class MsiBoardTests
{
    // Real 0x52 readback (0x00..0xB7) of an MS-7D98, 2026-12-23; the rest of the report is zero.
    private const string B760Readback =
        "5219FF00002800FF0080001AFF000028" + "00FF0080001AFF00002800FF0080001A" +
        "FF00002800FF008000141AFF00002800" + "FF008000141AFF00002800FF00800014" +
        "01FF00002800FF0080001AFF0000A800" + "FF00870401FF00002800FF00800001FF" +
        "00002800FF00800001FF00002800FF00" + "800001FF00002800FF00800001FF0000" +
        "2800FF00800019FF00002800FF008000" + "01FF00002800FF00800501FF00002800" +
        "FF00800501FF00002800FF00800501FF" + "00002800FF008005";

    private static byte[] Readback()
    {
        var b = new byte[ReportEncoder.ReportLength];
        Convert.FromHexString(B760Readback).CopyTo(b, 0);
        return b;
    }

    private static AppConfig Config(bool sync)
    {
        var c = new AppConfig { SyncAllZones = sync };
        c.Normalize();
        foreach (ZoneConfig z in c.Zones.Values) z.ColorHex = "#06B6D4";
        return c;
    }

    [Fact]
    public void Boards_are_found_by_product_id_and_unknown_ids_are_rejected()
    {
        Assert.Same(MsiBoard.Z790Edge, MsiBoard.Find(0x7D91));
        Assert.Same(MsiBoard.B760GamingPlus, MsiBoard.Find(0x7D98));
        Assert.Null(MsiBoard.Find(0x7D99));
    }

    [Fact]
    public void B760_has_two_argb_headers_and_no_ram()
    {
        var ids = MsiBoard.B760GamingPlus.Zones.Select(z => z.Id).ToArray();
        Assert.Equal(new[] { ZoneId.Onboard, ZoneId.JArgb1, ZoneId.JArgb2, ZoneId.Jrgb1 }, ids);
        Assert.False(MsiBoard.B760GamingPlus.HasRamLighting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void B760_keeps_led_counts_and_flag_bytes(bool sync)
    {
        byte[] before = Readback(), after = Readback();
        ReportEncoder.ApplyZones(after, Config(sync), MsiBoard.B760GamingPlus);

        foreach (var rec in ReportAnalyzer.Records)
        {
            if (rec.HasLedCountPrefix) Assert.Equal(0x14, after[rec.Offset]);
            Assert.Equal(before[(rec.End - 2)..rec.End], after[(rec.End - 2)..rec.End]);
        }
        Assert.Equal(before[0xB8..], after[0xB8..]);
        Assert.Equal(0x52, after[0]);
        Assert.Equal(0x80, after[0x4A + 4] & 0x80);
        Assert.Equal(new byte[] { 0x01, 0x06, 0xB6, 0xD4 }, after[0x2A..0x2E]); // JARGB 1 did change
    }

    [Fact]
    public void B760_per_zone_apply_leaves_the_absent_third_argb_record_alone()
    {
        byte[] before = Readback(), after = Readback();
        ReportEncoder.ApplyZones(after, Config(sync: false), MsiBoard.B760GamingPlus);
        Assert.Equal(before[0x3F..0x4A], after[0x3F..0x4A]);
    }
}
