using MysticLite.Models;
using MysticLite.Smbus;
using Xunit;

namespace MysticLite.Tests;

public class EneAndConfigTests
{
    [Theory]
    [InlineData(LightingMode.Off, 0)]
    [InlineData(LightingMode.Steady, 1)]
    [InlineData(LightingMode.Breathing, 2)]
    [InlineData(LightingMode.Rainbow, 4)]
    public void Ene_mode_mapping(LightingMode mode, int expected) => Assert.Equal(expected, EneEncoding.Mode(mode));

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    [InlineData(9, 0)]
    [InlineData(-1, 2)]
    public void Ene_speed_mapping(int speed, int expected) => Assert.Equal(expected, EneEncoding.Speed(speed));

    [Fact]
    public void Ene_colour_is_ordered_R_B_G_and_scaled_by_brightness()
    {
        var (r, b, g) = EneEncoding.ScaledColor("#06B6D4", 100);
        Assert.Equal((0x06, 0xD4, 0xB6), (r, b, g));

        var half = EneEncoding.ScaledColor("#FF8000", 50);
        Assert.Equal((128, 0, 64), (half.R, half.B, half.G));

        var off = EneEncoding.ScaledColor("#FFFFFF", 0);
        Assert.Equal((0, 0, 0), (off.R, off.B, off.G));
    }

    [Theory]
    [InlineData("AUDA0-E6K5-0101", 0x8160)]
    [InlineData("DIMM_LED-0102", 0x8010)]
    [InlineData("DIMM_LED-0103", 0x8010)]
    public void Known_ene_devices_have_effect_register(string name, int reg) =>
        Assert.Equal((ushort)reg, EneEncoding.EffectRegister(name));

    [Fact]
    public void Unknown_ene_device_is_not_written() => Assert.Null(EneEncoding.EffectRegister("MICRON"));

    [Fact]
    public void Normalize_clamps_and_repairs_bad_values()
    {
        var cfg = new AppConfig();
        cfg.Zones.Remove(ZoneId.Ram);
        cfg.Zones[ZoneId.Onboard].Brightness = 500;
        cfg.Zones[ZoneId.Onboard].Speed = -3;
        cfg.Zones[ZoneId.Onboard].ColorHex = "zzz";
        cfg.Zones[ZoneId.Onboard].Mode = (LightingMode)99;
        cfg.Normalize();

        Assert.True(cfg.Zones.ContainsKey(ZoneId.Ram));
        var z = cfg.Zones[ZoneId.Onboard];
        Assert.Equal(100, z.Brightness);
        Assert.Equal(0, z.Speed);
        Assert.Equal("#6366F1", z.ColorHex);
        Assert.Equal(LightingMode.Steady, z.Mode);
    }

    [Fact]
    public void Old_json_without_ram_zone_still_loads_after_normalize()
    {
        var cfg = System.Text.Json.JsonSerializer.Deserialize<AppConfig>("""{"SyncAllZones":false,"Zones":{"Onboard":{"Mode":"Steady","ColorHex":"#FFFFFF","Brightness":50,"Speed":1}}}""")!;
        cfg.Normalize();
        foreach (ZoneId z in Enum.GetValues<ZoneId>()) Assert.True(cfg.Zones.ContainsKey(z));
    }
}
