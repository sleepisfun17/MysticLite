using MysticLite.Models;
using Xunit;

namespace MysticLite.Tests;

public class ColorMathTests
{
    [Theory]
    [InlineData("#FF8000", 255, 128, 0)]
    [InlineData("ff8000", 255, 128, 0)]
    [InlineData("#F80", 255, 136, 0)]
    [InlineData("abc", 170, 187, 204)]
    [InlineData("rgb(1, 2, 3)", 1, 2, 3)]
    [InlineData("RGB(255,0,255)", 255, 0, 255)]
    [InlineData("  #000000  ", 0, 0, 0)]
    public void Parses_accepted_formats(string input, int r, int g, int b)
    {
        Assert.True(ColorMath.TryParse(input, out byte rr, out byte gg, out byte bb));
        Assert.Equal((r, g, b), ((int)rr, (int)gg, (int)bb));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData("rgb(256,0,0)")]
    [InlineData("rgb(1,2)")]
    [InlineData("rgb(-1,0,0)")]
    [InlineData("rgb(1,2,3")]
    public void Rejects_invalid_input(string? input) => Assert.False(ColorMath.TryParse(input, out _, out _, out _));

    [Fact]
    public void ToHex_is_uppercase_with_hash() => Assert.Equal("#0A0B0C", ColorMath.ToHex(10, 11, 12));

    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(99, 102, 241)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(18, 200, 77)]
    public void Hsv_round_trips(int r, int g, int b)
    {
        var (h, s, v) = ColorMath.RgbToHsv((byte)r, (byte)g, (byte)b);
        var (rr, gg, bb) = ColorMath.HsvToRgb(h, s, v);
        Assert.Equal((r, g, b), ((int)rr, (int)gg, (int)bb));
    }

    [Fact]
    public void Primary_hues()
    {
        Assert.Equal(0, ColorMath.RgbToHsv(255, 0, 0).H);
        Assert.Equal(120, ColorMath.RgbToHsv(0, 255, 0).H);
        Assert.Equal(240, ColorMath.RgbToHsv(0, 0, 255).H);
        Assert.Equal((255, 0, 0), ((int)ColorMath.HsvToRgb(360, 1, 1).R, ColorMath.HsvToRgb(360, 1, 1).G, ColorMath.HsvToRgb(360, 1, 1).B));
    }
}

public class ProfileTests
{
    [Fact]
    public void Save_then_load_restores_state()
    {
        var cfg = new AppConfig();
        cfg.Zones[ZoneId.Onboard].ColorHex = "#112233";
        cfg.SaveProfile("Night");

        cfg.Zones[ZoneId.Onboard].ColorHex = "#FFFFFF";
        cfg.SyncAllZones = false;

        Assert.True(cfg.LoadProfile("night"));
        Assert.Equal("#112233", cfg.Zones[ZoneId.Onboard].ColorHex);
        Assert.True(cfg.SyncAllZones);
        Assert.Equal("Night", cfg.ActiveProfile);
    }

    [Fact]
    public void Profile_is_a_copy_not_a_reference()
    {
        var cfg = new AppConfig();
        cfg.SaveProfile("A");
        cfg.Zones[ZoneId.Ram].Brightness = 5;
        Assert.Equal(100, cfg.FindProfile("A")!.Zones[ZoneId.Ram].Brightness);
    }

    [Fact]
    public void Saving_same_name_replaces()
    {
        var cfg = new AppConfig();
        cfg.SaveProfile("A");
        cfg.Zones[ZoneId.Ram].Brightness = 40;
        cfg.SaveProfile("a");
        Assert.Single(cfg.Profiles);
        Assert.Equal(40, cfg.Profiles[0].Zones[ZoneId.Ram].Brightness);
    }

    [Fact]
    public void Load_does_not_touch_persist_flag()
    {
        var cfg = new AppConfig { PersistToFlash = true };
        cfg.SaveProfile("A");
        cfg.PersistToFlash = false;
        cfg.LoadProfile("A");
        Assert.False(cfg.PersistToFlash);
    }

    [Fact]
    public void Empty_name_throws_and_missing_profile_fails()
    {
        var cfg = new AppConfig();
        Assert.Throws<ArgumentException>(() => cfg.SaveProfile("  "));
        Assert.False(cfg.LoadProfile("nope"));
        Assert.False(cfg.DeleteProfile("nope"));
    }

    [Fact]
    public void Delete_clears_active()
    {
        var cfg = new AppConfig();
        cfg.SaveProfile("A");
        Assert.True(cfg.DeleteProfile("A"));
        Assert.Null(cfg.ActiveProfile);
        Assert.Empty(cfg.Profiles);
    }

    [Fact]
    public void Clone_is_deep_for_profiles_and_colors()
    {
        var cfg = new AppConfig();
        cfg.SaveProfile("A");
        cfg.AddSavedColor("#123456");
        AppConfig copy = cfg.Clone();
        copy.Profiles[0].Zones[ZoneId.Ram].Brightness = 1;
        copy.SavedColors.Add("#000000");
        Assert.Equal(100, cfg.Profiles[0].Zones[ZoneId.Ram].Brightness);
        Assert.Single(cfg.SavedColors);
    }

    [Fact]
    public void Saved_colors_normalise_dedupe_and_cap()
    {
        var cfg = new AppConfig();
        Assert.True(cfg.AddSavedColor("f80"));
        Assert.False(cfg.AddSavedColor("#FF8800"));
        Assert.False(cfg.AddSavedColor("nonsense"));
        Assert.Equal("#FF8800", cfg.SavedColors[0]);

        for (int i = 0; i < 30; i++) cfg.AddSavedColor(ColorMath.ToHex((byte)i, 0, 0));
        Assert.Equal(AppConfig.MaxSavedColors, cfg.SavedColors.Count);
        Assert.DoesNotContain("#FF8800", cfg.SavedColors);
        Assert.True(cfg.RemoveSavedColor(cfg.SavedColors[0]));
    }

    [Fact]
    public void Normalize_repairs_loaded_profiles_and_colors()
    {
        var cfg = new AppConfig
        {
            ActiveProfile = "ghost",
            SavedColors = new List<string> { "#abc", "zzz", "#AABBCC", "#112233" },
            Profiles = new List<Profile>
            {
                new() { Name = " Work ", Zones = new() { [ZoneId.Onboard] = new ZoneConfig { Brightness = 500, ColorHex = "bad" } } },
                new() { Name = "work" },
                new() { Name = "   " }
            }
        };
        cfg.Normalize();

        Assert.Null(cfg.ActiveProfile);
        Assert.Equal(new[] { "#AABBCC", "#112233" }, cfg.SavedColors);
        Assert.Single(cfg.Profiles);
        Assert.Equal("Work", cfg.Profiles[0].Name);
        Assert.Equal(100, cfg.Profiles[0].Zones[ZoneId.Onboard].Brightness);
        Assert.Equal("#6366F1", cfg.Profiles[0].Zones[ZoneId.Onboard].ColorHex);
        Assert.Equal(Enum.GetValues<ZoneId>().Length, cfg.Profiles[0].Zones.Count);
    }
}

public class TaskXmlTests
{
    [Fact]
    public void Has_no_time_limit_or_battery_stop_and_runs_elevated()
    {
        string xml = MysticLite.Services.TaskXml.Build(@"C:\Apps\Mystic Lite\MysticLite.exe", "--tray", @"PC\me");
        Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", xml);
        Assert.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", xml);
        Assert.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", xml);
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
        Assert.Contains("<Arguments>--tray</Arguments>", xml);
        Assert.Contains(@"<Command>C:\Apps\Mystic Lite\MysticLite.exe</Command>", xml);
    }

    [Fact]
    public void Escapes_xml_special_characters_and_parses()
    {
        string xml = MysticLite.Services.TaskXml.Build(@"C:\R&D\a.exe", "--x \"y\"", @"DOM\o'brien");
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(@"C:\R&D\a.exe", doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal("--x \"y\"", doc.Descendants(ns + "Arguments").Single().Value);
        Assert.DoesNotContain("<Command>C:\\R&D", xml);
    }
}

public class WakeConfigTests
{
    [Fact]
    public void ReapplyOnWake_defaults_on_and_clones() => Assert.True(new AppConfig().Clone().ReapplyOnWake);

    [Fact]
    public void ReapplyOnWake_false_survives_clone()
    {
        var c = new AppConfig { ReapplyOnWake = false };
        Assert.False(c.Clone().ReapplyOnWake);
    }
}

public class ReportAnalyzerTests
{
    private static byte[] Blank() => new byte[761];

    [Fact]
    public void Records_are_packed_without_gaps_or_overlap()
    {
        var recs = MysticLite.Hid.ReportAnalyzer.Records;
        Assert.Equal(1, recs[0].Offset);
        for (int i = 1; i < recs.Length; i++) Assert.Equal(recs[i - 1].End, recs[i].Offset);
        Assert.Equal(0xB8, recs[^1].End); // last record 0xAE + 10
    }

    [Fact]
    public void Record_offsets_match_the_encoder()
    {
        // The encoder writes these at known offsets; the analyzer must decode what the encoder wrote.
        var cfg = new MysticLite.Models.AppConfig { SyncAllZones = false };
        cfg.Zones[MysticLite.Models.ZoneId.JArgb2].ColorHex = "#102030";
        cfg.Zones[MysticLite.Models.ZoneId.JArgb2].Mode = MysticLite.Models.LightingMode.Breathing;
        var buf = Blank();
        MysticLite.Hid.ReportEncoder.ApplyZones(buf, cfg);

        var rec = MysticLite.Hid.ReportAnalyzer.Records.Single(r => r.Name == "JARGB_V2_2");
        Assert.Equal(0x02, MysticLite.Hid.ReportAnalyzer.ModeOf(buf, rec));
        Assert.Contains("rgb=#102030", MysticLite.Hid.ReportAnalyzer.Describe(buf, rec));
        Assert.Contains("leds=0x1E", MysticLite.Hid.ReportAnalyzer.Describe(buf, rec));
    }

    [Fact]
    public void Diff_finds_changed_bytes_and_names_fields()
    {
        var a = Blank();
        var b = Blank();
        b[0x29] = 0x1E;      // JARGB_V2_1 led count
        b[0x2A] = 0x0B;      // mode
        b[760] = 1;          // commit, outside the table

        var diff = MysticLite.Hid.ReportAnalyzer.Diff(a, b);
        Assert.Equal(3, diff.Count);

        var lines = MysticLite.Hid.ReportAnalyzer.FormatChanges(a, b);
        Assert.Contains(lines, l => l.Contains("JARGB_V2_1") && l.Contains("ledcount 00->1E") && l.Contains("mode 00->0B"));
        Assert.Contains(lines, l => l.Contains("outside the record table") && l.Contains("[760/0x2F8] 00->01"));
    }

    [Theory]
    [InlineData(0x00, true)]
    [InlineData(0x01, true)]
    [InlineData(0x02, true)]
    [InlineData(0x1A, true)]
    [InlineData(0x0B, false)]
    public void Known_mode_detection(int mode, bool known) =>
        Assert.Equal(known, MysticLite.Hid.ReportAnalyzer.IsKnownMode((byte)mode));

    [Fact]
    public void Level_decoding_splits_step_speed_and_dragon_bit()
    {
        var buf = Blank();
        var rec = MysticLite.Hid.ReportAnalyzer.Records.Single(r => r.Name == "Onboard Dragon");
        buf[rec.Offset + 4] = (byte)(0x80 | (7 << 2) | 2);
        Assert.Contains("step=7,speed=2,hi", MysticLite.Hid.ReportAnalyzer.Describe(buf, rec));
    }
}

public class PaletteTests
{
    [Fact]
    public void Every_preset_and_suggestion_is_a_valid_colour()
    {
        var all = ColorPalettes.Presets.SelectMany(g => g.Colors).ToList();
        foreach (string c in ColorPalettes.BuildColors)
            foreach (string p in ColorPalettes.BuildColors)
                all.AddRange(ColorPalettes.Suggestions(c, p));
        Assert.All(all, s => Assert.True(AppConfig.IsValidHex(s.Hex), s.Name));
        Assert.Equal(32, ColorPalettes.Presets.Sum(g => g.Colors.Length));
    }

    [Fact]
    public void Each_build_combination_differs()
    {
        var sets = from c in ColorPalettes.BuildColors
                   from p in ColorPalettes.BuildColors
                   select string.Join(",", ColorPalettes.Suggestions(c, p).Select(s => s.Hex));
        Assert.Equal(4, sets.Distinct().Count());
    }

    [Fact]
    public void Build_colors_are_normalised_and_cloned()
    {
        var cfg = new AppConfig { CaseColor = "white", PartsColor = "purple" };
        cfg.Normalize();
        Assert.Equal("White", cfg.Clone().CaseColor);
        Assert.Equal("Black", cfg.Clone().PartsColor);
    }
}
