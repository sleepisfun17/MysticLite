using System.Text.Json.Serialization;

namespace MysticLite.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LightingMode
{
    Off = 0x00,
    Steady = 0x01,
    Breathing = 0x02,
    Rainbow = 0x1A
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZoneId
{
    Onboard,
    JArgb1,
    JArgb2,
    JArgb3,
    Jrgb1,
    Ram,
    Gpu
}

public sealed class ZoneConfig
{
    public LightingMode Mode { get; set; } = LightingMode.Steady;
    public string ColorHex { get; set; } = "#6366F1";
    public int Brightness { get; set; } = 100; // 0-100%
    public int Speed { get; set; } = 1;        // 0=Slow, 1=Medium, 2=Fast

    public ZoneConfig Clone() => new()
    {
        Mode = Mode,
        ColorHex = ColorHex,
        Brightness = Brightness,
        Speed = Speed
    };
}

/// <summary>A named snapshot of the lighting state (not the persist-to-flash option).</summary>
public sealed class Profile
{
    public string Name { get; set; } = "";
    public bool SyncAllZones { get; set; } = true;
    public Dictionary<ZoneId, ZoneConfig> Zones { get; set; } = AppConfig.CreateDefaultZones();
}

public sealed class AppConfig
{
    public const int MaxSavedColors = 16;
    public const int MaxProfileNameLength = 40;

    public AppConfig Clone() => new()
    {
        SyncAllZones = SyncAllZones,
        ReapplyOnWake = ReapplyOnWake,
        OffOnLock = OffOnLock,
        CheckForUpdates = CheckForUpdates,
        LastUpdateCheckUtc = LastUpdateCheckUtc,
        TrayHintShown = TrayHintShown,
        CaseColor = CaseColor,
        PartsColor = PartsColor,
        PersistToFlash = PersistToFlash,
        ActiveProfile = ActiveProfile,
        Zones = CloneZones(Zones),
        SavedColors = new List<string>(SavedColors),
        Profiles = Profiles.Select(p => new Profile { Name = p.Name, SyncAllZones = p.SyncAllZones, Zones = CloneZones(p.Zones) }).ToList()
    };

    public bool SyncAllZones { get; set; } = true;
    public bool PersistToFlash { get; set; } = false;
    /// <summary>Re-apply colours after sleep/unlock. Needs the tray copy resident (the logon task then runs --tray).</summary>
    public bool ReapplyOnWake { get; set; } = true;
    /// <summary>Turn all lighting off while the session is locked, the display is off, or the session is remote (see PresenceState).</summary>
    public bool OffOnLock { get; set; } = true;
    /// <summary>Check GitHub Releases at most once every 24h on startup and notify when a newer version is available.</summary>
    public bool CheckForUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string? ActiveProfile { get; set; }
    /// <summary>Set once the "still running in the tray" balloon has been shown.</summary>
    public bool TrayHintShown { get; set; }
    /// <summary>"Black" or "White"; only drives the colour suggestions.</summary>
    public string CaseColor { get; set; } = "Black";
    public string PartsColor { get; set; } = "Black";
    public Dictionary<ZoneId, ZoneConfig> Zones { get; set; } = CreateDefaultZones();
    public List<Profile> Profiles { get; set; } = new();
    public List<string> SavedColors { get; set; } = new();

    private static Dictionary<ZoneId, ZoneConfig> CloneZones(Dictionary<ZoneId, ZoneConfig> zones) =>
        zones.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());

    /// <summary>Makes any loaded config safe to apply: all zones present, values in range, valid mode and colour.</summary>
    public void Normalize()
    {
        Zones = NormalizeZones(Zones);
        CaseColor = string.Equals(CaseColor, "White", StringComparison.OrdinalIgnoreCase) ? "White" : "Black";
        PartsColor = string.Equals(PartsColor, "White", StringComparison.OrdinalIgnoreCase) ? "White" : "Black";

        Profiles ??= new List<Profile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Profiles = Profiles
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name))
            .Select(p =>
            {
                p.Name = p.Name.Trim();
                if (p.Name.Length > MaxProfileNameLength) p.Name = p.Name[..MaxProfileNameLength];
                p.Zones = NormalizeZones(p.Zones);
                return p;
            })
            .Where(p => seen.Add(p.Name))
            .ToList();
        if (ActiveProfile is not null && FindProfile(ActiveProfile) is null) ActiveProfile = null;

        SavedColors ??= new List<string>();
        var colors = new List<string>();
        foreach (string c in SavedColors)
        {
            if (ColorMath.TryParse(c, out byte r, out byte g, out byte b))
            {
                string hex = ColorMath.ToHex(r, g, b);
                if (!colors.Contains(hex)) colors.Add(hex);
            }
        }
        SavedColors = colors.Count > MaxSavedColors ? colors.GetRange(colors.Count - MaxSavedColors, MaxSavedColors) : colors;
    }

    private static Dictionary<ZoneId, ZoneConfig> NormalizeZones(Dictionary<ZoneId, ZoneConfig>? zones)
    {
        zones ??= new Dictionary<ZoneId, ZoneConfig>();
        foreach (ZoneId zone in Enum.GetValues<ZoneId>())
        {
            if (!zones.TryGetValue(zone, out ZoneConfig? zc) || zc is null) zones[zone] = zc = new ZoneConfig();
            zc.Brightness = Math.Clamp(zc.Brightness, 0, 100);
            zc.Speed = Math.Clamp(zc.Speed, 0, 2);
            if (!Enum.IsDefined(zc.Mode)) zc.Mode = LightingMode.Steady;
            if (!IsValidHex(zc.ColorHex)) zc.ColorHex = "#6366F1";
        }
        return zones;
    }

    public Profile? FindProfile(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Profiles.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Snapshots the current lighting state under a name (replacing a profile of the same name).</summary>
    public Profile SaveProfile(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new ArgumentException("Profile name is empty.", nameof(name));
        if (name.Length > MaxProfileNameLength) name = name[..MaxProfileNameLength];

        Profile? existing = FindProfile(name);
        var snapshot = new Profile { Name = existing?.Name ?? name, SyncAllZones = SyncAllZones, Zones = CloneZones(Zones) };
        if (existing is null) Profiles.Add(snapshot);
        else Profiles[Profiles.IndexOf(existing)] = snapshot;
        ActiveProfile = snapshot.Name;
        return snapshot;
    }

    /// <summary>Replaces the current lighting state with a stored profile. The persist option is left alone.</summary>
    public bool LoadProfile(string name)
    {
        Profile? p = FindProfile(name);
        if (p is null) return false;
        SyncAllZones = p.SyncAllZones;
        Zones = NormalizeZones(CloneZones(p.Zones));
        ActiveProfile = p.Name;
        return true;
    }

    public bool DeleteProfile(string name)
    {
        Profile? p = FindProfile(name);
        if (p is null) return false;
        Profiles.Remove(p);
        if (string.Equals(ActiveProfile, p.Name, StringComparison.OrdinalIgnoreCase)) ActiveProfile = null;
        return true;
    }

    /// <summary>Adds a favourite colour (normalised to #RRGGBB). Returns false if invalid or already saved.</summary>
    public bool AddSavedColor(string input)
    {
        if (!ColorMath.TryParse(input, out byte r, out byte g, out byte b)) return false;
        string hex = ColorMath.ToHex(r, g, b);
        if (SavedColors.Contains(hex)) return false;
        SavedColors.Add(hex);
        if (SavedColors.Count > MaxSavedColors) SavedColors.RemoveAt(0);
        return true;
    }

    public bool RemoveSavedColor(string hex) => SavedColors.Remove(hex);

    public static bool IsValidHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string clean = hex.Trim().TrimStart('#');
        return clean.Length == 6 && clean.All(Uri.IsHexDigit);
    }

    public static Dictionary<ZoneId, ZoneConfig> CreateDefaultZones() => new()
    {
        [ZoneId.Onboard] = new ZoneConfig(),
        [ZoneId.JArgb1] = new ZoneConfig(),
        [ZoneId.JArgb2] = new ZoneConfig(),
        [ZoneId.JArgb3] = new ZoneConfig(),
        [ZoneId.Jrgb1] = new ZoneConfig(),
        [ZoneId.Ram] = new ZoneConfig()
    };
}
