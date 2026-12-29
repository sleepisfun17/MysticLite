using System.IO;

namespace MysticLite.Services;

/// <summary>Tiny best-effort log next to the exe (mysticlite.log). Never throws; trimmed when it grows large.</summary>
public static class AppLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();

    public static string LogPath => Path.Combine(AppPaths.DataDir, "mysticlite.log");

    public static void Info(string area, string message) => Write("INFO", area, message);

    public static void Warn(string area, string message) => Write("WARN", area, message);

    public static void Warn(string area, Exception ex) => Write("WARN", area, $"{ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string area, string message)
    {
        try
        {
            lock (Gate)
            {
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxBytes) File.Delete(LogPath);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {area}: {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never break lighting.
        }
    }
}
