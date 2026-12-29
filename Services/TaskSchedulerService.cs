using System.Diagnostics;
using System.IO;

namespace MysticLite.Services;

public static class TaskSchedulerService
{
    public const string TaskName = "MysticLite_ApplyOnLogon";

    public static bool IsRegistered()
    {
        var (exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
        return exitCode == 0;
    }

    /// <param name="resident">true: start the tray copy (--tray) so it can re-apply after sleep/unlock; false: apply once and exit.</param>
    public static bool Register(bool resident, out string? error)
    {
        string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
        if (string.IsNullOrWhiteSpace(exePath))
        {
            error = "Could not determine executable path.";
            return false;
        }

        string xml = TaskXml.Build(exePath, resident ? "--tray" : "--apply-and-exit", System.Security.Principal.WindowsIdentity.GetCurrent().Name);
        string xmlPath = Path.Combine(Path.GetTempPath(), "MysticLite_task_" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(xmlPath, xml, System.Text.Encoding.Unicode);
            var (exitCode, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F");
            if (exitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(output) ? $"schtasks exited with code {exitCode}." : output.Trim();
                return false;
            }
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { /* temp file, best effort */ }
        }

        error = null;
        return true;
    }

    public static bool Unregister(out string? error)
    {
        var (exitCode, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
        if (exitCode != 0)
        {
            error = string.IsNullOrWhiteSpace(output) ? $"schtasks exited with code {exitCode}." : output.Trim();
            return false;
        }

        error = null;
        return true;
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        proc.Start();
        // Read both streams concurrently so a full stderr pipe can never block the child.
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return (proc.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
    }
}
