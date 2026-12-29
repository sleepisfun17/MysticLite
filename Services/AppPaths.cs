using System.IO;

namespace MysticLite.Services;

/// <summary>
/// Mutable data (config, log) lives in %AppData%\MysticLite so the program folder can be admin-only
/// (e.g. C:\Program Files\MysticLite). The elevated copy runs as the same user, so it sees the same folder.
/// </summary>
public static class AppPaths
{
    public static string DataDir { get; } = Resolve();

    private static string Resolve()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MysticLite");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            return AppContext.BaseDirectory; // last resort: behave like before
        }
    }
}
