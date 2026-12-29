using System.IO;
using System.Text.Json;
using MysticLite.Models;

namespace MysticLite.Services;

public static class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string ConfigPath => Path.Combine(AppPaths.DataDir, "config.json");

    /// <summary>One-time move of a config.json that older versions kept next to the exe.</summary>
    private static void MigrateLegacyConfig()
    {
        try
        {
            string legacy = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (!File.Exists(ConfigPath) && File.Exists(legacy) && !string.Equals(legacy, ConfigPath, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(legacy, ConfigPath);
                AppLog.Info("config", "migrated config.json from the program folder to " + ConfigPath);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("config", ex);
        }
    }

    /// <summary>Lenient: never throws. Old/partial/corrupt files fall back to defaults (corrupt ones are kept as .bad).</summary>
    public static AppConfig Load()
    {
        MigrateLegacyConfig();
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                try
                {
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                    if (loaded is not null)
                    {
                        loaded.Normalize();
                        return loaded;
                    }
                }
                catch (JsonException ex)
                {
                    AppLog.Warn("config", ex);
                    try { File.Copy(ConfigPath, ConfigPath + ".bad", overwrite: true); } catch { /* best effort */ }
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("config", ex);
        }

        var config = new AppConfig();
        config.Normalize();
        return config;
    }

    /// <summary>Atomic write (temp file + replace) so a crash never leaves a half-written config.json.</summary>
    public static void Save(AppConfig config)
    {
        config.Normalize();
        string json = JsonSerializer.Serialize(config, JsonOptions);
        string tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, ConfigPath, overwrite: true);
    }
}
