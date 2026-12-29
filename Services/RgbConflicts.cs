using System.Diagnostics;

namespace MysticLite.Services;

/// <summary>Logs a warning when other RGB tools are running: they re-send their own colours and fight our writes.</summary>
public static class RgbConflicts
{
    // Process names (no .exe). Matched case-insensitively as substrings.
    private static readonly string[] Known =
    [
        "ASRRGBLED", "Polychrome", "ASRockRGB", "ASRock", "Keystone", "PowerColor",
        "FURYCTRL", "KingstonFURY", "HyperX", "NGENUITY",
        "MSI Center", "MSI.CentralServer", "MysticLight", "Dragon Center",
        "OpenRGB", "SignalRgb", "iCUE"
    ];

    public static List<string> Find()
    {
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (Process p in Process.GetProcesses())
            {
                using (p)
                {
                    string name = p.ProcessName;
                    if (name.Equals("MysticLite", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Known.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))) found.Add(name);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("conflicts", ex);
        }
        return found.ToList();
    }

    public static void LogAtStartup()
    {
        List<string> others = Find();
        if (others.Count > 0)
            AppLog.Warn("conflicts", "other RGB software is running and may overwrite our colours: " + string.Join(", ", others));
    }
}
